using System.Collections.Frozen;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace RajFinancial.Architecture.Tests;

/// <summary>One place where a caught exception's detail is read or turned into text.</summary>
/// <param name="Source">The file the finding is in.</param>
/// <param name="Line">The 1-based line of the finding.</param>
/// <param name="Reason">What the code does with the exception.</param>
/// <param name="Code">The offending expression.</param>
internal sealed record CaughtExceptionFinding(string Source, int Line, string Reason, string Code)
{
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Source}:{Line}: {Reason}: {Code}");
}

/// <summary>The result of scanning one source file.</summary>
/// <param name="CatchClauses">How many catch clauses the file has, with or without a variable.</param>
/// <param name="Findings">The reads of exception detail found in them.</param>
internal sealed record CaughtExceptionScan(int CatchClauses, IReadOnlyList<CaughtExceptionFinding> Findings);

/// <summary>
/// Finds code that reads a caught exception's detail, turns the exception into text, or hands it
/// to a sink, inside the catch clause that caught it. It works on the Roslyn syntax tree, so
/// comments, string literals, line breaks and the spelling of the caught type do not matter.
/// </summary>
/// <remarks>
/// <para>
/// <b>Tracked:</b> the catch variable; locals and outer variables assigned from it in the catch
/// clause (<c>var e = ex</c>, <c>c ? ex : null</c>, <c>a ?? ex</c>); pattern variables declared on
/// it (<c>ex is SqlException sql</c>, <c>case X x:</c>, switch-expression arms, in the filter or
/// the block); <c>foreach</c> variables over its inner exceptions; and any chain from those of
/// <see cref="TraversalMembers"/> (<c>InnerException</c>, <c>InnerExceptions</c>,
/// <c>GetBaseException()</c>, <c>Flatten()</c>, the LINQ element and filtering operators such as
/// <c>First()</c>, <c>OfType&lt;T&gt;()</c> and <c>ToList()</c>, indexers, <c>!</c>, <c>?.</c>,
/// parentheses, casts and <c>as</c>), including through
/// <c>ExceptionDispatchInfo.Capture(ex).SourceException</c>.
/// </para>
/// <para>
/// <b>Flagged in the catch block:</b>
/// <list type="bullet">
/// <item>any member read on such a chain that is not in <see cref="AllowedMembers"/> (an
/// allow-list: <c>Message</c>, <c>StackTrace</c>, <c>Data</c>, <c>ToString()</c>, but also
/// subtype detail such as <c>SqlException.Errors</c>, <c>ArgumentException.ParamName</c> or
/// <c>DbUpdateException.Entries</c>), in a member access or a property subpattern
/// (<c>ex is { Message: var m }</c>, <c>{ InnerException.Message: ... }</c>, switch forms);</item>
/// <item>the exception itself interpolated, concatenated (<c>+</c>, <c>+=</c>) or passed to a
/// formatting or serializing call (<see cref="SinkCalls"/>);</item>
/// <item>the exception stored in an anonymous object, an object or dictionary initializer, or
/// any field or property (<c>this.x = ex</c>, <c>holder.Error = ex</c>, a name not declared in
/// the enclosing member).</item>
/// </list>
/// </para>
/// <para>
/// <b>Flagged in the exception filter</b> (<c>when (...)</c>), where plain predicate reads such as
/// <c>ex.Message.Contains("x")</c> stay allowed: an assignment from the exception
/// (<c>(msg = ex.Message) is not null</c>); the exception passed to a call that has an
/// <c>out</c> or <c>ref</c> argument, to a constructor, or to a call not in
/// <see cref="FilterPredicateCalls"/>; and a pattern that binds a variable to a member outside
/// <see cref="AllowedMembers"/> (<c>ex is { Message: var m }</c>, <c>ex.Message is var m</c>).
/// </para>
/// <para>
/// <b>Blind spots (syntax only, no data flow):</b> the exception passed to another method or
/// returned, and read there (for example <c>ExceptionMiddleware.DescribeAndLog</c>'s <c>ex</c>
/// parameter); reads after the catch clause of a local assigned inside it; lambda parameters over
/// inner exceptions (<c>ex.InnerExceptions.Select(e =&gt; e.Message)</c>); members of a value
/// read through an allowed member; tuple deconstruction; collection initializers and arrays
/// holding the exception; positional patterns; reflection; and sinks not listed in
/// <see cref="SinkCalls"/>. Conditional compilation is rejected rather than scanned partially.
/// </para>
/// </remarks>
internal static class CaughtExceptionDetailScanner
{
    /// <summary>
    /// Members that lead from an exception to another exception, or to a collection of them.
    /// </summary>
    private static readonly FrozenSet<string> TraversalMembers = new[]
    {
        "InnerException", "InnerExceptions", "GetBaseException", "Flatten", "SourceException",
        "First", "FirstOrDefault", "Single", "SingleOrDefault", "Last", "LastOrDefault",
        "ElementAt", "ElementAtOrDefault", "ToList", "ToArray", "AsEnumerable", "OfType", "Cast",
        "Where", "Skip", "Take", "Reverse",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The only other members that may be read on a caught exception. Each was reviewed: it holds
    /// no free text from the exception, the request or the server.
    /// </summary>
    private static readonly FrozenSet<string> AllowedMembers = new[]
    {
        "GetType", "HResult",
        // ExceptionDispatchInfo.Capture(ex).Throw() rethrows; it exposes nothing.
        "Throw",
        // Sizes and predicates over InnerExceptions.
        "Count", "Length", "Any", "All",
        // Numeric or enumerated codes: RequestFailedException.Status and ErrorCode,
        // SqlException.Number, HttpRequestException.StatusCode, PostgresException.SqlState, and
        // the ErrorCode of the API's own domain exceptions.
        "Status", "ErrorCode", "Number", "StatusCode", "SqlState",
        // OperationCanceledException.CancellationToken: compared with the invocation's token.
        "CancellationToken",
        // AiSafetyInvariantViolationException.Failure: a ValidationFailure of enums and a fixed
        // reason code that the API built; CitationValidatingChatClient feeds it into the retry
        // prompt, never to a client.
        "Failure",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Calls that format, serialize or write their arguments.</summary>
    private static readonly FrozenSet<string> SinkCalls = new[]
    {
        "Format", "Concat", "Join", "Append", "AppendLine", "AppendFormat", "AppendJoin", "Insert",
        "Write", "WriteLine", "WriteAsync", "WriteLineAsync", "WriteStringAsync", "WriteAsJsonAsync",
        "ToString", "Serialize", "SerializeAsync", "SerializeToElement", "SerializeToDocument",
        "SerializeToNode", "SerializeToUtf8Bytes",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Calls an exception filter may pass the exception (or its detail) to: pure predicates of the
    /// BCL, and the API's own reviewed predicates, which only classify the exception.
    /// </summary>
    private static readonly FrozenSet<string> FilterPredicateCalls = new[]
    {
        "Contains", "StartsWith", "EndsWith", "Equals", "ReferenceEquals", "IsNullOrEmpty",
        "IsNullOrWhiteSpace", "IsMatch", "Any", "All", "HasFlag",
        // Reviewed predicates in src/Api.
        "IsCriticalException", "IsTransient", "IsConflict", "IsUniqueConstraintViolation", "IsKeyNotFound",
        // AiAskMultimodalTelemetry: checks only the types of the exception and its inner exceptions.
        "IsSinkWriteFailure",
    }.ToFrozenSet(StringComparer.Ordinal);

    private const string DISPATCH_INFO_TYPE = "ExceptionDispatchInfo";
    private const string DISPATCH_INFO_CAPTURE = "Capture";

    /// <summary>Scans <paramref name="source"/>.</summary>
    /// <param name="source">The C# source.</param>
    /// <param name="sourceName">The name findings report.</param>
    /// <exception cref="InvalidOperationException">The source has syntax errors or
    /// conditional compilation, so it cannot be scanned reliably.</exception>
    public static CaughtExceptionScan Scan(string source, string sourceName)
    {
        var tree = CSharpSyntaxTree.ParseText(source, path: sourceName);
        var root = tree.GetRoot();
        RejectUnscannable(tree, root, sourceName);

        var clauses = root.DescendantNodes().OfType<CatchClauseSyntax>().ToList();
        var findings = clauses
            .SelectMany(ScanCatchClause)
            .GroupBy(hit => hit.Node.Span)
            .Select(group => group.First())
            .OrderBy(hit => hit.Node.SpanStart)
            .Select(hit => new CaughtExceptionFinding(sourceName, LineOf(hit.Node), hit.Reason, hit.Node.ToString()))
            .ToList();
        return new CaughtExceptionScan(clauses.Count, findings);
    }

    private static void RejectUnscannable(SyntaxTree tree, SyntaxNode root, string sourceName)
    {
        var conditional = root.DescendantTrivia(descendIntoTrivia: true)
            .Select(trivia => trivia.GetStructure())
            .FirstOrDefault(node => node is IfDirectiveTriviaSyntax or ElifDirectiveTriviaSyntax);
        if (conditional is not null)
        {
            throw new InvalidOperationException(
                $"{sourceName}:{LineOf(conditional)}: conditional compilation hides code from the scan.");
        }

        var error = tree.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
        if (error is not null)
            throw new InvalidOperationException($"{sourceName}: syntax error: {error}");
    }

    private static IEnumerable<(SyntaxNode Node, string Reason)> ScanCatchClause(CatchClauseSyntax clause)
    {
        var variable = clause.Declaration?.Identifier.ValueText;
        if (string.IsNullOrEmpty(variable))
            return [];

        var scope = new List<SyntaxNode> { clause.Block };
        if (clause.Filter is not null)
            scope.Add(clause.Filter.FilterExpression);

        var tracked = CollectTrackedNames(scope, variable);
        var hits = new List<(SyntaxNode Node, string Reason)>();
        hits.AddRange(TrackedUses(clause.Block, tracked).Select(id => ClassifyInBlock(id, tracked)).OfType<(SyntaxNode, string)>());
        hits.AddRange(Subpatterns(clause.Block, tracked, requireDesignation: false));
        if (clause.Filter is not null)
        {
            var filter = clause.Filter.FilterExpression;
            hits.AddRange(TrackedUses(filter, tracked).SelectMany(id => ClassifyInFilter(id, filter)));
            hits.AddRange(Subpatterns(filter, tracked, requireDesignation: true));
        }

        return hits;
    }

    private static IEnumerable<IdentifierNameSyntax> TrackedUses(SyntaxNode scope, HashSet<string> tracked) =>
        scope.DescendantNodesAndSelf()
            .OfType<IdentifierNameSyntax>()
            .Where(identifier => tracked.Contains(identifier.Identifier.ValueText)
                                 && IsVariableReference(identifier)
                                 && !IsInsideNameof(identifier));

    // ---- Tracking aliases -------------------------------------------------

    /// <summary>The catch variable and every name that holds it, or an exception reached from it.</summary>
    private static HashSet<string> CollectTrackedNames(IReadOnlyList<SyntaxNode> scope, string variable)
    {
        var tracked = new HashSet<string>(StringComparer.Ordinal) { variable };
        int before;
        do
        {
            before = tracked.Count;
            foreach (var name in scope.SelectMany(node => FindAliases(node, tracked)).ToList())
                tracked.Add(name);
        }
        while (tracked.Count != before);

        return tracked;
    }

    private static IEnumerable<string> FindAliases(SyntaxNode scope, HashSet<string> tracked) =>
        scope.DescendantNodes().Select(node => AliasDeclaredBy(node, tracked)).OfType<string>();

    /// <summary>The name <paramref name="node"/> gives a tracked exception, or null.</summary>
    private static string? AliasDeclaredBy(SyntaxNode node, HashSet<string> tracked) => node switch
    {
        VariableDeclaratorSyntax { Initializer.Value: var value } declarator
            when IsExceptionValue(value, tracked) => declarator.Identifier.ValueText,
        AssignmentExpressionSyntax { Left: IdentifierNameSyntax left, Right: var right } assignment
            when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)
                 && IsExceptionValue(right, tracked) => left.Identifier.ValueText,
        ForEachStatementSyntax loop
            when IsExceptionValue(loop.Expression, tracked) => loop.Identifier.ValueText,
        SingleVariableDesignationSyntax designation
            when IsPatternOnException(designation, tracked) => designation.Identifier.ValueText,
        _ => null,
    };

    /// <summary>
    /// True when <paramref name="expression"/> evaluates to a tracked exception (or a collection
    /// of its inner exceptions): a tracked name followed only by traversal members.
    /// </summary>
    private static bool IsExceptionValue(ExpressionSyntax expression, HashSet<string> tracked)
    {
        var stripped = Unwrap(expression);
        switch (stripped)
        {
            case BinaryExpressionSyntax coalesce when coalesce.IsKind(SyntaxKind.CoalesceExpression):
                return IsExceptionValue(coalesce.Left, tracked) || IsExceptionValue(coalesce.Right, tracked);
            case ConditionalExpressionSyntax conditional:
                return IsExceptionValue(conditional.WhenTrue, tracked) || IsExceptionValue(conditional.WhenFalse, tracked);
        }

        return stripped.DescendantNodesAndSelf()
            .OfType<IdentifierNameSyntax>()
            .Where(identifier => tracked.Contains(identifier.Identifier.ValueText) && IsVariableReference(identifier))
            .Select(ChainFrom)
            .Any(chain => Unwrap(chain.Top) == stripped && chain.Members.All(TraversalMembers.Contains));
    }

    /// <summary>
    /// True when <paramref name="designation"/> names an exception matched by a pattern whose
    /// subject is a tracked exception, and not one of its other properties.
    /// </summary>
    private static bool IsPatternOnException(SingleVariableDesignationSyntax designation, HashSet<string> tracked)
    {
        for (SyntaxNode? node = designation.Parent; node is not null; node = node.Parent)
        {
            switch (node)
            {
                case SubpatternSyntax subpattern when !(MemberPath(subpattern)?.All(TraversalMembers.Contains) ?? false):
                    return false;
                case IsPatternExpressionSyntax isPattern:
                    return IsExceptionValue(isPattern.Expression, tracked);
                case SwitchExpressionSyntax switchExpression:
                    return IsExceptionValue(switchExpression.GoverningExpression, tracked);
                case SwitchStatementSyntax switchStatement:
                    return IsExceptionValue(switchStatement.Expression, tracked);
                case StatementSyntax or LambdaExpressionSyntax:
                    return false;
            }
        }

        return false;
    }

    // ---- Classifying a use ------------------------------------------------

    /// <summary>What a use of a tracked name in the catch block does, or null when it exposes nothing.</summary>
    private static (SyntaxNode Node, string Reason)? ClassifyInBlock(IdentifierNameSyntax identifier, HashSet<string> tracked)
    {
        var (top, members) = ChainFrom(identifier);
        var member = FirstNonTraversal(members);
        if (member is not null)
        {
            return AllowedMembers.Contains(member)
                ? null
                : (top, $"reads {member} of a caught exception");
        }

        return ClassifyExceptionValue(top, tracked);
    }

    /// <summary>Flags the exception itself being turned into text, serialized or stored.</summary>
    private static (SyntaxNode Node, string Reason)? ClassifyExceptionValue(ExpressionSyntax exception, HashSet<string> tracked)
    {
        var value = exception;
        while (value.Parent is ParenthesizedExpressionSyntax or CastExpressionSyntax)
            value = (ExpressionSyntax)value.Parent;
        var context = value.Parent;

        return context switch
        {
            InterpolationSyntax => (exception, "interpolates a caught exception (calls its ToString)"),
            BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression)
                && !(IsExceptionValue(binary.Left, tracked) && IsExceptionValue(binary.Right, tracked))
                => (exception, "concatenates a caught exception (calls its ToString)"),
            AssignmentExpressionSyntax add when add.IsKind(SyntaxKind.AddAssignmentExpression) && add.Right == value
                => (exception, "concatenates a caught exception (calls its ToString)"),
            ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax call }
                when SinkCalls.Contains(InvokedName(call) ?? string.Empty)
                => (exception, $"passes a caught exception to {InvokedName(call)}"),
            AnonymousObjectMemberDeclaratorSyntax
                => (exception, "stores a caught exception in an anonymous object"),
            // In an initializer the target is always a member, whatever its name.
            AssignmentExpressionSyntax stored when stored.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && stored.Right == value
                && (stored.Parent is InitializerExpressionSyntax || !IsLocal(stored.Left))
                => (exception, "stores a caught exception in a field or property"),
            _ => null,
        };
    }

    /// <summary>What a use of a tracked name in the exception filter does with it.</summary>
    private static IEnumerable<(SyntaxNode Node, string Reason)> ClassifyInFilter(
        IdentifierNameSyntax identifier, ExpressionSyntax filter)
    {
        var path = identifier.Ancestors().TakeWhile(node => node != filter.Parent).ToList();

        foreach (var assignment in path.OfType<AssignmentExpressionSyntax>().Where(a => a.Right.Span.Contains(identifier.Span)))
            yield return (assignment, "assigns from a caught exception in an exception filter");

        foreach (var arguments in path.OfType<ArgumentListSyntax>())
        {
            switch (arguments.Parent)
            {
                case InvocationExpressionSyntax call when arguments.Arguments.Any(a => !a.RefKindKeyword.IsKind(SyntaxKind.None)):
                    yield return (call, "passes a caught exception to a call with an out or ref argument in an exception filter");
                    break;
                case InvocationExpressionSyntax call when !FilterPredicateCalls.Contains(InvokedName(call) ?? string.Empty):
                    yield return (call, $"passes a caught exception to {InvokedName(call)} in an exception filter");
                    break;
                case BaseObjectCreationExpressionSyntax creation:
                    yield return (creation, "passes a caught exception to a constructor in an exception filter");
                    break;
            }
        }

        var (top, members) = ChainFrom(identifier);
        var member = FirstNonTraversal(members);
        if (member is not null && !AllowedMembers.Contains(member)
            && Unwrap(top).Parent is IsPatternExpressionSyntax isPattern
            && isPattern.Pattern.DescendantNodesAndSelf().OfType<SingleVariableDesignationSyntax>().Any())
        {
            yield return (isPattern, $"binds {member} of a caught exception in an exception filter");
        }
    }

    /// <summary>
    /// Property subpatterns that match a member outside <see cref="AllowedMembers"/> of a tracked
    /// exception. In a filter only those that bind a variable are flagged; a constant match is a
    /// predicate.
    /// </summary>
    private static IEnumerable<(SyntaxNode Node, string Reason)> Subpatterns(
        SyntaxNode scope, HashSet<string> tracked, bool requireDesignation)
    {
        foreach (var subpattern in scope.DescendantNodesAndSelf().OfType<SubpatternSyntax>())
        {
            var member = MemberPath(subpattern) is { } path ? FirstNonTraversal(path) : null;
            if (member is null || AllowedMembers.Contains(member) || !IsSubpatternOnException(subpattern, tracked))
                continue;
            if (requireDesignation && !subpattern.Pattern.DescendantNodesAndSelf().OfType<SingleVariableDesignationSyntax>().Any())
                continue;

            yield return (subpattern, $"matches {member} of a caught exception");
        }
    }

    /// <summary>True when the subject of <paramref name="subpattern"/> is a tracked exception.</summary>
    private static bool IsSubpatternOnException(SubpatternSyntax subpattern, HashSet<string> tracked)
    {
        for (var node = subpattern.Parent; node is not null; node = node.Parent)
        {
            switch (node)
            {
                case SubpatternSyntax outer when !(MemberPath(outer)?.All(TraversalMembers.Contains) ?? false):
                    return false;
                case IsPatternExpressionSyntax isPattern:
                    return IsExceptionValue(isPattern.Expression, tracked);
                case SwitchExpressionSyntax switchExpression:
                    return IsExceptionValue(switchExpression.GoverningExpression, tracked);
                case SwitchStatementSyntax switchStatement:
                    return IsExceptionValue(switchStatement.Expression, tracked);
                case StatementSyntax or LambdaExpressionSyntax:
                    return false;
            }
        }

        return false;
    }

    private static string? FirstNonTraversal(IEnumerable<string> members) =>
        members.FirstOrDefault(member => !TraversalMembers.Contains(member));

    /// <summary>The member names of a property subpattern (<c>InnerException.Message</c>), or
    /// null for a positional one.</summary>
    private static IReadOnlyList<string>? MemberPath(SubpatternSyntax subpattern)
    {
        static IEnumerable<string>? Names(ExpressionSyntax expression) => expression switch
        {
            IdentifierNameSyntax name => [name.Identifier.ValueText],
            MemberAccessExpressionSyntax access => Names(access.Expression)?.Append(access.Name.Identifier.ValueText),
            _ => null,
        };

        return subpattern.ExpressionColon?.Expression is { } expression ? Names(expression)?.ToList() : null;
    }

    // ---- Syntax helpers ---------------------------------------------------

    /// <summary>
    /// Walks up from <paramref name="identifier"/> through member accesses, calls, element
    /// accesses, <c>!</c>, <c>?.</c>, parentheses, casts, <c>as</c> and
    /// <c>ExceptionDispatchInfo.Capture(...)</c> where it is the leftmost operand, and returns the
    /// whole chain and the member names along it, in order. Arguments of calls along the chain
    /// are not part of it.
    /// </summary>
    private static (ExpressionSyntax Top, IReadOnlyList<string> Members) ChainFrom(IdentifierNameSyntax identifier)
    {
        ExpressionSyntax current = identifier;
        var skipped = new List<TextSpan>();
        while (true)
        {
            while (current.Parent is ExpressionSyntax parent && ContinuesChain(parent, current))
                current = parent;

            if (current.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Arguments.Count: 1, Parent: InvocationExpressionSyntax capture } }
                && IsDispatchInfoCapture(capture))
            {
                skipped.Add(capture.Expression.Span);
                current = capture;
                continue;
            }

            break;
        }

        var members = current
            .DescendantNodesAndSelf(node => node is not (ArgumentListSyntax or BracketedArgumentListSyntax)
                                            && !skipped.Contains(node.Span))
            .OfType<SimpleNameSyntax>()
            .Where(name => name.Parent is MemberAccessExpressionSyntax access && access.Name == name && !skipped.Contains(access.Span)
                           || name.Parent is MemberBindingExpressionSyntax binding && binding.Name == name)
            .OrderBy(name => name.SpanStart)
            .Select(name => name.Identifier.ValueText)
            .ToList();
        return (current, members);
    }

    private static bool IsDispatchInfoCapture(InvocationExpressionSyntax call) =>
        call.Expression is MemberAccessExpressionSyntax
        {
            Name.Identifier.ValueText: DISPATCH_INFO_CAPTURE,
            Expression: var type,
        }
        && type switch
        {
            IdentifierNameSyntax name => name.Identifier.ValueText == DISPATCH_INFO_TYPE,
            MemberAccessExpressionSyntax qualified => qualified.Name.Identifier.ValueText == DISPATCH_INFO_TYPE,
            _ => false,
        };

    private static bool ContinuesChain(ExpressionSyntax parent, ExpressionSyntax current) => parent switch
    {
        MemberAccessExpressionSyntax access => access.Expression == current,
        InvocationExpressionSyntax call => call.Expression == current,
        ElementAccessExpressionSyntax element => element.Expression == current,
        ConditionalAccessExpressionSyntax conditional => conditional.Expression == current || conditional.WhenNotNull == current,
        PostfixUnaryExpressionSyntax postfix => postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression),
        ParenthesizedExpressionSyntax => true,
        CastExpressionSyntax cast => cast.Expression == current,
        BinaryExpressionSyntax binary => binary.IsKind(SyntaxKind.AsExpression) && binary.Left == current,
        _ => false,
    };

    private static ExpressionSyntax Unwrap(ExpressionSyntax expression) => expression switch
    {
        ParenthesizedExpressionSyntax parenthesized => Unwrap(parenthesized.Expression),
        CastExpressionSyntax cast => Unwrap(cast.Expression),
        PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression)
            => Unwrap(postfix.Operand),
        BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AsExpression) => Unwrap(binary.Left),
        _ => expression,
    };

    /// <summary>
    /// True when <paramref name="target"/> is a name declared in the enclosing member (a local, a
    /// parameter, a pattern or loop variable), rather than a field or property.
    /// </summary>
    private static bool IsLocal(ExpressionSyntax target)
    {
        if (target is not IdentifierNameSyntax { Identifier.ValueText: var name })
            return false;

        var member = target.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault();
        return member is not null && member.DescendantNodes().Any(node => node switch
        {
            VariableDeclaratorSyntax declarator => declarator.Identifier.ValueText == name,
            ParameterSyntax parameter => parameter.Identifier.ValueText == name,
            SingleVariableDesignationSyntax designation => designation.Identifier.ValueText == name,
            ForEachStatementSyntax loop => loop.Identifier.ValueText == name,
            CatchDeclarationSyntax declaration => declaration.Identifier.ValueText == name,
            _ => false,
        });
    }

    /// <summary>False for an identifier that is a member name (<c>x.ex</c>) rather than a variable.</summary>
    private static bool IsVariableReference(IdentifierNameSyntax identifier) => identifier.Parent switch
    {
        MemberAccessExpressionSyntax access => access.Name != identifier,
        MemberBindingExpressionSyntax => false,
        NameColonSyntax => false,
        _ => true,
    };

    private static bool IsInsideNameof(SyntaxNode node) =>
        node.Ancestors().OfType<InvocationExpressionSyntax>()
            .Any(call => call.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" });

    private static string? InvokedName(InvocationExpressionSyntax call) => call.Expression switch
    {
        IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
        GenericNameSyntax generic => generic.Identifier.ValueText,
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
        _ => null,
    };

    private static int LineOf(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
}
