using System.ComponentModel;
using FluentAssertions;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace RajFinancial.Manual.Tests.Ai;

/// <summary>
/// Spike (#680): proves that <see cref="OllamaSharp"/> + <see cref="Microsoft.Extensions.AI"/>
/// can complete a tool-calling round-trip with a local Ollama model.
///
/// Decides the <c>StructuredOutputMode</c> capability for the future
/// <c>OllamaChatClientProvider</c>:
/// - tool invoked + final text contains the tool result → JsonModeWithValidationRetry
/// - model loops, ignores tool, or returns nonsense → UnavailableForToolCalling
/// </summary>
/// <remarks>
/// Pre-reqs (one-time):
///   brew install ollama
///   brew services start ollama
///   ollama pull llama3.1:8b
/// Then:
///   RAJFIN_RUN_MANUAL_TESTS=1 dotnet test tests/Manual.Tests
/// </remarks>
public sealed class OllamaToolCallingSpike
{
    private const string Model = "llama3.1:8b";
    private static readonly Uri OllamaEndpoint = new("http://localhost:11434");

    private static int _weatherToolCalls;

    [Description("Get the current weather for the given city. Returns a short text description.")]
    private static string GetWeather(
        [Description("City name, e.g. 'Boston' or 'Seattle'.")] string city)
    {
        Interlocked.Increment(ref _weatherToolCalls);
        return $"It's 72°F and sunny in {city}.";
    }

    [ManualFact]
    public async Task LocalOllama_invokes_registered_tool_and_returns_final_text()
    {
        Interlocked.Exchange(ref _weatherToolCalls, 0);

        IChatClient ollamaClient = new OllamaApiClient(OllamaEndpoint, Model);
        IChatClient chatClient = ollamaClient
            .AsBuilder()
            .UseFunctionInvocation()
            .Build();

        var weatherTool = AIFunctionFactory.Create((Func<string, string>)GetWeather);

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System,
                "You are a helpful assistant. When the user asks about weather, you MUST call the get_weather tool. Never invent weather data."),
            new(ChatRole.User, "What's the weather in Boston right now?"),
        };

        var response = await chatClient.GetResponseAsync(
            messages,
            new ChatOptions { Tools = [weatherTool] });

        var finalText = response.Text ?? string.Empty;
        var observed = Volatile.Read(ref _weatherToolCalls);

        await Console.Out.WriteLineAsync($"[spike] tool calls={observed}");
        await Console.Out.WriteLineAsync($"[spike] final text=<<{finalText}>>");

        observed.Should().BeGreaterThan(0,
            "the model must invoke the get_weather tool, not fabricate the answer");
        finalText.Should().Contain("72",
            "the final assistant turn must surface the temperature returned by the tool");
        finalText.Should().Contain("Boston",
            "the final assistant turn must reference the requested city");
    }
}
