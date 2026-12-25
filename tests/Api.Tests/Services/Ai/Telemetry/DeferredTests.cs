using AwesomeAssertions;
using RajFinancial.Api.Services.Ai.Telemetry;

namespace RajFinancial.Api.Tests.Services.Ai.Telemetry;

/// <summary>AB#1233: a deferred source or instrument is created once, whoever asks first.</summary>
public sealed class DeferredTests
{
    [Fact]
    public async Task Simultaneous_first_uses_share_one_value()
    {
        var created = 0;
        using var secondCreation = new ManualResetEventSlim();
        using var firstCreation = new ManualResetEventSlim();
        var deferred = new Deferred<object>("synthetic", () =>
        {
            if (Interlocked.Increment(ref created) > 1)
            {
                secondCreation.Set();
                throw new InvalidOperationException("synthetic listener failure");
            }

            // Held open long enough for a second creation to begin, if one can.
            firstCreation.Set();
            secondCreation.Wait(TimeSpan.FromMilliseconds(500));
            return new object();
        });

        var first = Task.Run(() => deferred.Value);
        firstCreation.Wait();
        var second = Task.Run(() => deferred.Value);
        var values = await Task.WhenAll(first, second);

        created.Should().Be(1);
        values[0].Should().NotBeNull();
        values[1].Should().BeSameAs(values[0]);
        deferred.Value.Should().BeSameAs(values[0]);
    }

    [Theory]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(OutOfMemoryException))]
    public void An_escaping_error_leaves_the_value_to_be_created_later(Type thrown)
    {
        var error = (Exception)Activator.CreateInstance(thrown)!;
        var value = new object();
        var attempts = 0;
        var deferred = new Deferred<object>("synthetic", () => ++attempts == 1 ? throw error : value);

        var first = () => deferred.Value;

        first.Should().Throw<Exception>().Which.Should().BeSameAs(error);
        deferred.Value.Should().BeSameAs(value);
        deferred.Value.Should().BeSameAs(value);
        attempts.Should().Be(2);
    }
}
