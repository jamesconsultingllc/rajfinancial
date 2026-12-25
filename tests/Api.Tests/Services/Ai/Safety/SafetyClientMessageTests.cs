using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using RajFinancial.Api.Services.Ai;
using RajFinancial.Api.Services.Ai.Safety;
using RajFinancial.Api.Services.Ai.Safety.ConfirmTokens;
using RajFinancial.Api.Services.Ai.Tools;
using RajFinancial.Shared.Contracts.Ai;

namespace RajFinancial.Api.Tests.Services.Ai.Safety;

/// <summary>
/// AB#1261: a safety rejection's message can reach the client (the function-invocation loop
/// rethrows it once it stops handing errors back to the model), so it names no internal tool.
/// The error code tells the cases apart, and the server log names the tool.
/// </summary>
public class SafetyClientMessageTests
{
    private const string TOOL_NAME = "internal.synthetic_tool";
    private const string PARTNER_NAME = "internal.synthetic_preview";
    private const string CALLER = "test-caller-hash-32-chars-1234567";
    private const string TOKEN = "raw-token-abcdef";

    public enum ConfirmCase
    {
        MissingArgument, NotFound, Expired, InFlight, ExecutionIncomplete, EntityNoLongerOwned,
    }

    [Theory]
    [InlineData(ConfirmCase.MissingArgument, AiSafetyErrorCodes.WriteRequiresPreview)]
    [InlineData(ConfirmCase.NotFound, AiSafetyErrorCodes.WriteRequiresPreview)]
    [InlineData(ConfirmCase.Expired, AiSafetyErrorCodes.ConfirmTokenExpired)]
    [InlineData(ConfirmCase.InFlight, AiSafetyErrorCodes.ConfirmInFlight)]
    [InlineData(ConfirmCase.ExecutionIncomplete, AiSafetyErrorCodes.ConfirmExecutionIncomplete)]
    [InlineData(ConfirmCase.EntityNoLongerOwned, AiSafetyErrorCodes.EntityScopeViolation)]
    public async Task Confirm_rejection_names_the_tool_only_in_the_log(ConfirmCase @case, string errorCode)
    {
        var inner = AIFunctionFactory.Create((string input) => input, name: TOOL_NAME);
        var descriptor = new AiToolDescriptor(AiToolScopes.Diagnostics, TOOL_NAME, _ => inner, AiToolKind.Confirm,
            EntityScopeRequirement.RequiresEntityClaim, ConfirmToolName: null, PreviewPayloadType: null);
        var args = Arguments(("input", "hi"), (AiConfirmArgumentNames.ConfirmationToken, TOKEN));
        var hash = ConfirmPayloadHashRecomputer.ComputeCanonicalHash(new AIFunctionArguments { ["input"] = "hi" });
        if (@case != ConfirmCase.MissingArgument)
            args[AiConfirmArgumentNames.PayloadHash] = hash;

        var store = new Mock<IConfirmationTokenStore>();
        store.Setup(s => s.ClaimAsync(TOKEN, CALLER, hash, It.IsAny<CancellationToken>()))
            .ReturnsAsync(@case switch
            {
                ConfirmCase.Expired => ConfirmTokenClaimResult.Expired(),
                ConfirmCase.InFlight => ConfirmTokenClaimResult.InFlightResult(),
                ConfirmCase.ExecutionIncomplete => ConfirmTokenClaimResult.ExecutionIncomplete(),
                ConfirmCase.EntityNoLongerOwned => ConfirmTokenClaimResult.AlreadyCompleted(Entry(hash)),
                _ => ConfirmTokenClaimResult.NotFound(),
            });
        var log = new CapturingLogger<AiConfirmFunction>();
        var function = new AiConfirmFunction(inner, descriptor, PARTNER_NAME, store.Object, log);

        var act = () => function.InvokeAsync(args, CancellationToken.None).AsTask();

        AssertClientText((await act.Should().ThrowAsync<AiSafetyInvariantViolationException>()).Which, errorCode);
        log.Lines.Should().Contain(line => line.Contains(TOOL_NAME));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(false, "ent-1")]
    [InlineData(true, null)]
    public async Task Entity_scope_rejection_names_the_tool_only_in_the_log(
        bool household, string? entityId)
    {
        var scope = household
            ? EntityScopeRequirement.RequiresHouseholdClaim
            : EntityScopeRequirement.RequiresEntityClaim;
        var inner = AIFunctionFactory.Create(() => "ok", name: TOOL_NAME);
        var log = new CapturingLogger<SafetyAIFunction>();
        var function = new SafetyAIFunction(inner,
            new AiToolDescriptor(AiToolScopes.Diagnostics, TOOL_NAME, _ => inner, AiToolKind.Read, scope), log);

        var act = () => function
            .InvokeAsync(Arguments((AiSafetyClaimTypes.EntityIdArgument, entityId)), CancellationToken.None)
            .AsTask();

        AssertClientText((await act.Should().ThrowAsync<AiSafetyInvariantViolationException>()).Which,
            AiSafetyErrorCodes.EntityScopeViolation);
        log.Lines.Should().Contain(line => line.Contains(TOOL_NAME));
    }

    private static void AssertClientText(AiSafetyInvariantViolationException error, string errorCode)
    {
        error.ErrorCode.Should().Be(errorCode);
        error.Message.Should().NotBeNullOrWhiteSpace()
            .And.NotContain(TOOL_NAME).And.NotContain(PARTNER_NAME)
            .And.NotContain("_", "no reason code or internal argument name belongs in client text");
    }

    private static AIFunctionArguments Arguments(params (string Key, object? Value)[] values)
    {
        var services = new ServiceCollection();
        var accessor = new AiRequestContextAccessor();
        services.AddSingleton<IAiRequestContextAccessor>(accessor);
        var provider = services.BuildServiceProvider();
        accessor.Current = new AiRequestContext(
            new ClaimsPrincipal(new ClaimsIdentity("Test")), CALLER, RequestActivity: null, RequestScope: provider);

        var args = new AIFunctionArguments { Services = provider };
        foreach (var (key, value) in values)
            args[key] = value;
        return args;
    }

    private static ConfirmationTokenEntry Entry(string hash) => new()
    {
        TokenSha256 = "sha-of-token",
        CallerSubjectHash = CALLER,
        ToolScope = AiToolScopes.Diagnostics,
        ToolName = PARTNER_NAME,
        PayloadHashSha256 = hash,
        EntityId = "ent-not-owned",
        State = ConfirmationTokenState.Issued,
        IssuedAt = DateTimeOffset.UtcNow.AddSeconds(-1),
        ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        ResultPayloadJson = "\"synthetic\"",
    };

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
    }
}
