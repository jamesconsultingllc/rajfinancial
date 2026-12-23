using System.IO.Pipelines;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>
/// An ASP.NET Core response that behaves as Kestrel's does where the error handling depends on it.
/// <see cref="DefaultHttpContext"/>'s own response never starts and buffers its body in a
/// seekable stream, so a test over it can clear a body that, under Kestrel, is already on the wire.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The first body write starts the response: the <c>OnStarting</c> callbacks run, then
/// <see cref="HasStarted"/> turns true and the headers are sent.</item>
/// <item>Once started, the status, reason phrase and headers are read-only, and
/// <c>HttpResponse.Clear()</c> throws.</item>
/// <item>The body is not seekable: what was written stays written (<see cref="Written"/>).</item>
/// </list>
/// </remarks>
internal sealed class KestrelLikeResponse : IHttpResponseFeature, IHttpResponseBodyFeature
{
    /// <summary>How the first body write fails, if at all.</summary>
    public enum WriteFailure
    {
        /// <summary>Every write succeeds.</summary>
        None,

        /// <summary>
        /// The first write fails before the headers go out (an <c>OnStarting</c> callback throws),
        /// so the response has not started and can still be cleared.
        /// </summary>
        BeforeStart,

        /// <summary>
        /// The first write sends the headers and half of the bytes, then the connection drops.
        /// </summary>
        MidBody
    }

    private readonly List<(Func<object, Task> Callback, object State)> onStarting = [];
    private IHeaderDictionary headers = new HeaderDictionary();
    private readonly WriteFailure failure;
    private readonly BodyStream body;
    private PipeWriter? writer;
    private int statusCode = StatusCodes.Status200OK;
    private string? reasonPhrase;

    private KestrelLikeResponse(WriteFailure failure)
    {
        this.failure = failure;
        body = new BodyStream(this);
    }

    /// <summary>The bytes that reached the wire.</summary>
    public MemoryStream Written { get; } = new();

    /// <summary>How many body writes were attempted.</summary>
    public int Writes { get; private set; }

    /// <summary>Builds an <see cref="HttpContext"/> whose response is a <see cref="KestrelLikeResponse"/>.</summary>
    public static (DefaultHttpContext HttpContext, KestrelLikeResponse Response) CreateHttpContext(
        WriteFailure failure = WriteFailure.None)
    {
        var response = new KestrelLikeResponse(failure);
        var httpContext = new DefaultHttpContext();
        httpContext.Features.Set<IHttpResponseFeature>(response);
        httpContext.Features.Set<IHttpResponseBodyFeature>(response);
        return (httpContext, response);
    }

    public bool HasStarted { get; private set; }

    public int StatusCode
    {
        get => statusCode;
        set
        {
            ThrowIfStarted();
            statusCode = value;
        }
    }

    public string? ReasonPhrase
    {
        get => reasonPhrase;
        set
        {
            ThrowIfStarted();
            reasonPhrase = value;
        }
    }

    public IHeaderDictionary Headers
    {
        get => headers;
        set
        {
            ThrowIfStarted();
            headers = value;
        }
    }

    // IHttpResponseFeature.Body is obsolete; IHttpResponseBodyFeature.Stream is what HttpResponse uses.
    Stream IHttpResponseFeature.Body
    {
        get => body;
        set => throw new NotSupportedException();
    }

    public Stream Stream => body;

    public PipeWriter Writer => writer ??= PipeWriter.Create(body, new StreamPipeWriterOptions(leaveOpen: true));

    public void OnStarting(Func<object, Task> callback, object state)
    {
        ThrowIfStarted();
        onStarting.Insert(0, (callback, state)); // Kestrel runs them in reverse order of registration.
    }

    public void OnCompleted(Func<object, Task> callback, object state)
    {
        // Completion is not modelled.
    }

    public void DisableBuffering()
    {
        // Nothing is buffered.
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => EnsureStartedAsync();

    public Task SendFileAsync(string path, long offset, long? count, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task CompleteAsync() => EnsureStartedAsync();

    private async Task EnsureStartedAsync()
    {
        if (HasStarted)
        {
            return;
        }

        foreach (var (callback, state) in onStarting)
        {
            await callback(state);
        }

        onStarting.Clear();
        HasStarted = true;
        if (headers is HeaderDictionary dictionary)
        {
            dictionary.IsReadOnly = true;
        }
    }

    private void ThrowIfStarted()
    {
        if (HasStarted)
        {
            throw new InvalidOperationException("Headers are read-only, response has already started.");
        }
    }

    private async Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        Writes++;
        if (Writes == 1 && failure == WriteFailure.BeforeStart)
        {
            throw new IOException("an OnStarting callback failed before the headers were sent");
        }

        await EnsureStartedAsync();
        if (Writes == 1 && failure == WriteFailure.MidBody)
        {
            await Written.WriteAsync(buffer[..(buffer.Length / 2)], cancellationToken);
            throw new IOException("connection reset while writing the body");
        }

        await Written.WriteAsync(buffer, cancellationToken);
    }

    /// <summary>The response body: write-only and not seekable, like Kestrel's.</summary>
    private sealed class BodyStream(KestrelLikeResponse owner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
            // Every write goes straight to the wire.
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => owner.EnsureStartedAsync();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            owner.WriteAsync(buffer.AsMemory(offset, count), CancellationToken.None).GetAwaiter().GetResult();

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            owner.WriteAsync(buffer.AsMemory(offset, count), cancellationToken);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(owner.WriteAsync(buffer, cancellationToken));
    }
}
