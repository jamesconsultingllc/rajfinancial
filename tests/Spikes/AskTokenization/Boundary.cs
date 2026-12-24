using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Anonymize.Engine;
using Anonymize.Engine.Core.Configuration;
using Anonymize.Engine.Core.Entities.Variants;
using Microsoft.Extensions.AI;
using RajFinancial.Api.Services.Ai.Citation;

namespace AskTokenization;

public sealed class RefusalException : Exception;
internal sealed record Fields(string Account, decimal Amount, DateOnly Date, string Label, string? Memo = null);
internal sealed record Scope(string Caller, string Household, string Entity);
internal sealed record Protection(string[] Literals, string[] Accounts);
internal sealed record Turn(Scope Scope, string Question, string Answer, Protection? Protected);

internal static class LookupContract
{
    public const string Name = "lookup";
    public const string City = "city";
    public const string CallId = "call_one";
    public const string Model = "offline";

    public static Dictionary<string, object?> Arguments(string city) => new() { [City] = city };
}

// One request, one static tool schema, at most one call. Not registered in the API.
internal sealed class Boundary : DelegatingChatClient
{
    internal static readonly PostalAddress Address = new(null, null, null, "New York", null, null, "US");
    internal static readonly PersonName Name = new("Zinnia", null, "Marlow", null);
    private readonly IAnonymizeTextEngine engine = AnonymizeEngine.CreateTextEngine();
    private readonly AnonymizationSession session;
    private readonly HashSet<string> issued = [];
    private readonly HashSet<string> allowed = [];
    private readonly HashSet<string> protectedValues = [];
    private readonly AIFunction lookup;
    private readonly bool jsonContract;
    private EntityProfile profile = EntityProfile.Empty with
    {
        People = [new("owner", Name, null, null, null, [Address], [], [], []),
            new("contact", new("Zoë", null, null, null), null, null, null, [], [], [], [])],
        Businesses = [new("company", "Business", null, [], [], [], [])],
        Accounts = [new("primary", "87651881", null), new("dated", "68192026", null)]
    };
    private sealed record Replay(string Id, string Text, string CityToken, string RestoredText,
        string RestoredArgument, string[] Tokens);
    private Replay? replay;
    public Fields? Context { get; set; }
    public IReadOnlySet<string> Emissions => issued;
    public string? ToolCity { get; private set; }
    public bool SawAdapterRawCall { get; private set; }
    public ChatOptions Options => new() { Tools = [lookup], Instructions = "Check Business" };

    public Boundary(IChatClient inner, bool jsonContract = true) : base(inner)
    {
        this.jsonContract = jsonContract;
        session = new(new EngineConfig([], profile), ReplacementStyle.Token);
        protectedValues.UnionWith(profile.Businesses.Select(b => b.Name));
        protectedValues.UnionWith(profile.People.SelectMany(p => NameVariants.Generate(p.Name))
            .Concat(profile.People.SelectMany(p => p.Addresses).SelectMany(AddressVariants.Generate))
            .Concat(profile.Accounts.SelectMany(a => AccountVariants.Generate(a.Number))).Select(v => v.Text));
        protectedValues.Add(Address.City!);
        lookup = AIFunctionFactory.Create((string city) =>
        {
            ToolCity = city;
            return new Fields("98765432", 10, new DateOnly(2025, 1, 1), "Zinnia Marlow");
        }, LookupContract.Name);
    }

    private static string Fold(string value) =>
        Regex.Replace(value.Normalize(NormalizationForm.FormKC).ToUpperInvariant(), @"\s+", " ");

    internal ChatMessage[] History(Scope verified, Turn turn, bool stillAuthorized)
    {
        if (!stillAuthorized || verified != turn.Scope || turn.Protected is null) return [];
        protectedValues.UnionWith(turn.Protected.Literals);
        foreach (var account in turn.Protected.Accounts) ProtectAccount(account);
        return [new(ChatRole.User, turn.Question), new(ChatRole.Assistant, turn.Answer)];
    }

    internal static bool ContainsProtected(string text, IEnumerable<string> values)
    {
        var folded = Fold(text);
        return values.Any(v => folded.Contains(Fold(v), StringComparison.Ordinal));
    }

    private void Scan(string text)
    {
        foreach (var token in issued)
        {
            text = text.Replace(token, "\0", StringComparison.Ordinal);
        }
        // Only the typed projections can contain documents. Never interpret a second encoding in a scalar.
        if (Fold(text).IndexOfAny(['\\', '{', '}', '[', ']']) >= 0 ||
            Regex.IsMatch(text, @"\p{Cf}") || ContainsProtected(text, protectedValues))
            throw new RefusalException();
    }

    private void ScanJson(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var field in value.EnumerateObject())
                {
                    Scan(field.Name);
                    ScanJson(field.Value);
                }
                break;
            case JsonValueKind.Array:
                foreach (var child in value.EnumerateArray()) ScanJson(child);
                break;
            default:
                Scan(value.ToString());
                break;
        }
    }

    private async Task<string> Tokenize(string text, CancellationToken ct)
    {
        if (Regex.IsMatch(text, @"\p{Cf}")) throw new RefusalException();
        foreach (var account in profile.Accounts)
        {
            var remainder = Fold(text.Replace(account.Number, "", StringComparison.Ordinal));
            if (remainder.Contains(account.Number[^4..], StringComparison.Ordinal))
                throw new RefusalException();
        }
        var result = await engine.AnonymizeTextAsync(session, text, ct);
        issued.UnionWith(result.TokensEmitted);
        allowed.UnionWith(result.TokensEmitted);
        foreach (var token in result.TokensEmitted)
            protectedValues.Add(engine.RehydrateText(session, token, issued).Text);
        return result.Text;
    }

    private void ProtectAccount(string number)
    {
        if (profile.Accounts.Any(a => a.Number == number)) return;
        if (!Regex.IsMatch(number, @"\A[0-9]{8}\z")) throw new RefusalException();
        profile = profile with { Accounts = [..profile.Accounts, new($"fixture-{profile.Accounts.Count}", number, null)] };
        protectedValues.UnionWith(AccountVariants.Generate(number).Select(v => v.Text));
        session.ApplyProfile(new EngineConfig([], profile));
    }

    private async Task<JsonElement> Project(Fields fields, CancellationToken ct)
    {
        // The fixture accepts plain memos only, not nested documents or escape sequences.
        if (fields.Memo is { } memo && !Regex.IsMatch(memo, @"\A[\p{L}\p{M}\p{N}\s.,:;!?'-]{0,256}\z"))
            throw new RefusalException();
        ProtectAccount(fields.Account);
        if (string.IsNullOrWhiteSpace(fields.Label)) throw new RefusalException();
        protectedValues.Add(fields.Label);
        var label = await Tokenize(fields.Label, ct);
        if (!allowed.Contains(label) || engine.RehydrateText(session, label, allowed).Text != fields.Label)
            throw new RefusalException();
        return JsonSerializer.SerializeToElement(new
        {
            account = await Tokenize(fields.Account, ct), fields.Amount, fields.Date,
            category = "Cash", label, fields.Memo
        });
    }

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (!jsonContract || options is { ConversationId: not null } or { RawRepresentationFactory: not null }
            or { AdditionalProperties.Count: > 0 } || options?.Tools is { } tools && !tools.SequenceEqual([lookup]))
            throw new RefusalException();

        allowed.Clear();
        var copy = new List<ChatMessage>();
        var sawCall = false;
        var sawResult = false;
        JsonElement? context = Context is null ? null : await Project(Context, cancellationToken);
        foreach (var message in messages)
        {
            if (sawResult) throw new RefusalException();
            if (!sawCall && message.Contents.All(c => c is TextContent))
            {
                if (message.Role == ChatRole.System) copy.Add(new(ChatRole.System, message.Text));
                else if (message.Role == ChatRole.User || message.Role == ChatRole.Assistant)
                    copy.Add(new(message.Role, await Tokenize(message.Text, cancellationToken)));
                else throw new RefusalException();
            }
            else if (sawCall && message.Role == ChatRole.Tool && message.Contents is [FunctionResultContent result] &&
                replay is { } prior && result.CallId == prior.Id
                && result.Result is JsonElement data && data.Deserialize<Fields>(JsonSerializerOptions.Web) is { } fields)
            {
                sawResult = true;
                copy.Add(new(ChatRole.Tool, [new FunctionResultContent(result.CallId, await Project(fields, cancellationToken))]));
            }
            else if (!sawCall && message.Role == ChatRole.Assistant && replay is { } saved &&
                message.Contents is [TextContent, FunctionCallContent call] && call.CallId == saved.Id &&
                message.Text == saved.RestoredText && Argument(call) == saved.RestoredArgument)
            {
                sawCall = true;
                allowed.UnionWith(saved.Tokens);
                copy.Add(Assistant(saved.Text, saved.Id, saved.CityToken));
            }
            else throw new RefusalException();
        }
        if (replay is not null && !sawResult) throw new RefusalException();
        var safe = new ChatOptions
        {
            Tools = options?.Tools, ModelId = LookupContract.Model,
            Instructions = options?.Instructions is null ? null : await Tokenize(options.Instructions, cancellationToken)
        };
        Scan(safe.Instructions ?? "");
        Scan(safe.ModelId);
        if (safe.Tools is not null)
        {
            Scan(lookup.Name);
            Scan(lookup.Description);
            ScanJson(lookup.JsonSchema);
        }
        foreach (var item in copy)
        {
            Scan(item.Role.Value);
            Scan(item.Text);
            foreach (var part in item.Contents)
            {
                if (part is FunctionCallContent call)
                {
                    Scan(call.CallId);
                    Scan(call.Name);
                    Scan(LookupContract.City);
                    Scan(Argument(call));
                }
                if (part is FunctionResultContent { Result: JsonElement projected }) ScanJson(projected);
            }
        }
        if (context.HasValue)
        {
            Scan(ChatRole.User.Value);
            ScanJson(context.Value);
            copy.Insert(0, new(ChatRole.User, context.Value.GetRawText()));
        }
        var response = await base.GetResponseAsync(copy, safe, cancellationToken);
        if (response.Messages is not [var reply] || reply.Role != ChatRole.Assistant) throw new RefusalException();
        if (reply.Contents.OfType<FunctionCallContent>().SingleOrDefault() is { } invocation)
        {
            SawAdapterRawCall = invocation.RawRepresentation is not null;
            var argument = Argument(invocation);
            var original = engine.RehydrateText(session, argument, allowed);
            if (original.UnrestoredOccurrences.Count != 0 || !allowed.Contains(argument) || replay is not null)
                throw new RefusalException();
            var text = engine.RehydrateText(session, reply.Text, allowed).Text;
            var tokens = allowed.Where(t => t == argument || reply.Text.Contains(t, StringComparison.Ordinal)).ToArray();
            replay = new(invocation.CallId, reply.Text, argument, text, original.Text, tokens);
            return new(Assistant(text, invocation.CallId, original.Text));
        }
        replay = null;
        return new(new ChatMessage(ChatRole.Assistant, RestoreFinal(reply)));
    }

    private static ChatMessage Assistant(string text, string id, string city) =>
        new(ChatRole.Assistant, [new TextContent(text),
            new FunctionCallContent(id, LookupContract.Name, LookupContract.Arguments(city))]);

    private static string Argument(FunctionCallContent call)
    {
        if (call.Exception is not null || call.Name != LookupContract.Name || call.Arguments is not { Count: 1 } args ||
            !args.TryGetValue(LookupContract.City, out var value)) throw new RefusalException();
        return value switch
        {
            string s => s,
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString()!,
            _ => throw new RefusalException()
        };
    }

    internal string RestoreFinal(ChatMessage reply)
    {
        if (reply.Role != ChatRole.Assistant || reply.Contents.Any(c => c is not TextContent))
            throw new RefusalException();
        return RestoreJson(reply.Text);
    }

    internal string RestoreJson(string text)
    {
        var payload = CitationResponseParser.StripCodeFence(text);
        if (!CitationResponseParser.ParseAndValidateShape(payload, out var parsed).IsValid || parsed is null)
            return text;
        if (parsed.Citations.Any(c => Missing(c) || Missing(c.SourceLabel) || Missing(c.SourceId)))
            throw new RefusalException();
        string Restore(string value) => engine.RehydrateText(session, value, allowed).Text;
        return JsonSerializer.Serialize(parsed with
        {
            Answer = Restore(parsed.Answer), Question = Restore(parsed.Question),
            Citations = parsed.Citations.Select(c => c with
            {
                SourceLabel = Restore(c.SourceLabel), SourceId = Restore(c.SourceId),
                CurrencyCode = c.CurrencyCode is null ? null : Restore(c.CurrencyCode),
                Unit = c.Unit is null ? null : Restore(c.Unit)
            }).ToArray()
        }, JsonSerializerOptions.Web);
    }

    // System.Text.Json does not enforce nullable annotations, so deserialized members can still be null.
    private static bool Missing(object? value) => value is null;

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new RefusalException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            session.Dispose();
            issued.Clear();
            allowed.Clear();
            protectedValues.Clear();
            replay = null;
            Context = null;
            ToolCity = null;
            profile = EntityProfile.Empty;
        }
        base.Dispose(disposing);
    }
}
