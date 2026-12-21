using System.ClientModel.Primitives;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using OpenAI;

namespace AskTokenization;

// Exercise the actual adapter, including its raw representations, with no socket or identity.
internal sealed class OfflineProvider : HttpMessageHandler
{
    // The supported pipeline constructor adds no authentication policy, so no API key, even a dummy one, is needed.
    private sealed class OfflineChatClient(ClientPipeline pipeline, OpenAIClientOptions options)
        : OpenAI.Chat.ChatClient(pipeline, LookupContract.Model, options);

    private readonly HttpClient http;
    public IChatClient Client { get; }
    public List<string> Bodies { get; } = [];
    public string CityToken { get; private set; } = "";
    public Func<string, string> Arguments { get; init; } = token => JsonSerializer.Serialize(LookupContract.Arguments(token));
    public bool EchoQuestion { get; init; }

    public OfflineProvider()
    {
        http = new HttpClient(this, disposeHandler: false);
        var options = new OpenAIClientOptions
        {
            Endpoint = new Uri("https://offline.invalid"),
            Transport = new HttpClientPipelineTransport(http)
        };
        Client = new OfflineChatClient(ClientPipeline.Create(options), options).AsIChatClient();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        Bodies.Add(body);
        var first = Bodies.Count == 1;
        var callText = "";
        if (first)
        {
            using var document = JsonDocument.Parse(body);
            var text = document.RootElement.GetProperty("messages").EnumerateArray()
                .Last(m => m.GetProperty("role").GetString() == "user").GetProperty("content").GetString()!;
            CityToken = Regex.Match(text, @"I live in (\[\[ANON_[^\]]+\]\])").Groups[1].Value;
            callText = EchoQuestion ? text : CityToken;
        }

        object message = first
            ? new
            {
                role = "assistant", content = callText,
                tool_calls = new[] { new { id = LookupContract.CallId, type = "function",
                    function = new { name = LookupContract.Name, arguments = Arguments(CityToken) } } }
            }
            : new { role = "assistant", content = "```json\n" +
                JsonSerializer.Serialize(new { answer = CityToken, question = "Check", citations = Array.Empty<object>() }) + "\n```" };
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                id = "synthetic", created = 1, model = LookupContract.Model, @object = "chat.completion",
                choices = new[] { new { index = 0, finish_reason = first ? "tool_calls" : "stop", message } }
            })
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) http.Dispose();
        base.Dispose(disposing);
    }
}
