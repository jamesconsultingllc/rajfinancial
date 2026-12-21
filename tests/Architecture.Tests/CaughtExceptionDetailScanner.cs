using System.Collections.Frozen;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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
/// Finds code that reads a caught exception's detail (<c>Message</c>, <c>StackTrace</c>,
/// <c>Data</c>, <c>Source</c>, <c>ToString()</c>) or turns the exception into text, inside the
/// catch clause that caught it. It works on the Roslyn syntax tree, so comments, string literals,
/// line breaks and the spelling of the caught type do not matter.
/// </summary>
/// <remarks>
/// <para>
/// <b>Tracked:</b> the catch variable; locals and outer variables assigned from it in the catch
/// block; pattern variables declared on it (<c>ex is SqlException sql</c>, <c>case X x:</c>,
/// switch-expression arms); <c>foreach</c> variables over its <c>InnerExceptions</c>; and any
/// chain of <c>InnerException</c>, <c>InnerExceptions[i]</c>, <c>GetBaseException()</c>,
/// <c>Flatten()</c>, <c>!</c>, <c>?.</c>, parentheses, casts and <c>as</c> from those.
/// </para>
/// <para>
/// <b>Flagged:</b> a read of a detail member at the end of such a chain; the exception itself
/// interpolated (<c>$"{ex}"</c>), concatenated (<c>"x" + ex</c>) or passed to a formatting call
/// (<c>string.Format</c>, <c>Concat</c>, <c>Join</c>, <c>Append*</c>, <c>Write*</c>,
/// <c>WriteStringAsync</c>, <c>Convert.ToString</c>).
/// </para>
/// <para>
/// <b>Blind spots (syntax only, no data flow):</b> the exception passed to another method or
/// stored in a field and read there (for example <c>ExceptionMiddleware.DescribeAndLog</c>'s
/// <c>ex</c> parameter); reads after the catch block of a variable assigned inside it; lambda
/// parameters over <c>InnerExceptions</c> (<c>ex.InnerExceptions.Select(e =&gt; e.Message)</c>);
/// reflection; tuple deconstruction; other formatting sinks; and exception filters
/// (<c>when (...)</c>), which decide whether to catch and send nothing anywhere. Conditional
/// compilation is rejected rather than scanned partially.
/// </para>
/// </remarks>
internal static class CaughtExceptionDetailScanner
{
    /// <summary>Members that expose an exception's text or internals.</summary>
    private static readonly FrozenSet<string> DetailMembers = new[]
    {
        "Message", "StackTrace", "Data", "Source", "HelpLink", "TargetSite", "ToString",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Members that lead from one exception to another.</summary>
    private static readonly FrozenSet<string> TraversalMembers = new[]
    {
        "InnerException", "InnerExceptions", "GetBaseException", "Flatten",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Calls that format their arguments as text.</summary>
    private static readonly FrozenSet<string> FormattingCalls = new[]
    {
        "Format", "Concat", "Join", "Append", "AppendLine", "AppendFormat", "Write", "WriteLine",
        "WriteAsync", "WriteLineAsync", "WriteStringAsync", "ToString",
    }.ToFrozenSet(StringComparer.Ordinal);

    private const string LOGGING_CALL_PREFIX = "Log";

    /// <summary>Scans <paramref name="source"/>.</summary>
    /// <param name="source">The C# source.</param>
    /// <param name="sourceName">The name findings report.</param>
    /// <param name="allowLoggingCalls">When true, a read inside the arguments of a call whose name
    /// starts with <c>Log</c> is allowed (source-generated <c>[LoggerMessage]</c> methods).</param>
    /// <exception cref="InvalidOperationException">The source has syntax errors or
    /// conditional compilation, so it cannot be scanned reliably.</exception>
    public static CaughtExceptionScan Scan(string source, string sourceName, bool allowLoggingCalls = false)
    {
        var tree = CSharpSyntaxTree.ParseText(source, path: sourceName);
        var root = tree.GetRoot();
        RejectUnscannable(tree, root, sourceName);

        var clauses = root.DescendantNodes().OfType<CatchClauseSyntax>().ToList();
        var findings = clauses
            .SelectMany(clause => ScanCatchClause(clause, sourceName, allowLoggingCalls))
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

    private static IEnumerable<CaughtExceptionFinding> ScanCatchClause(
        CatchClauseSyntax clause, string sourceName, bool allowLoggingCalls)
    {
        var variable = clause.Declaration?.Identifier.ValueText;
        if (string.IsNullOrEmpty(variable))
            return [];

        var tracked = CollectTrackedNames(clause.Block, variable);
        return clause.Block.DescendantNodes()
            .OfType<IdentifierNameSyntax>()
            .Where(identifier => tracked.Contains(identifier.Identifier.ValueText) && IsVariableReference(identifier))
            .Select(identifier => Classify(identifier, tracked))
            .Where(hit => hit.HasValue)
            .Select(hit => hit!.Value)
            .Where(hit => !(allowLoggingCalls && IsInsideLoggingCall(hit.Node)))
            .Select(hit => new CaughtExceptionFinding(sourceName, LineOf(hit.Node), hit.Reason, hit.Node.ToString()));
    }

    // ---- Tracking aliases -------------------------------------------------

    /// <summary>The catch variable and every name that holds it, or an exception reached from it.</summary>
    private static HashSet<string> CollectTrackedNames(BlockSyntax block, string variable)
    {
        var tracked = new HashSet<string>(StringComparer.Ordinal) { variable };
        int before;
        do
        {
            before = tracked.Count;
            foreach (var name in FindAliases(block, tracked).ToList())
                tracked.Add(name);
        }
        while (tracked.Count != before);

        return tracked;
    }

    private static IEnumerable<string> FindAliases(BlockSyntax block, HashSet<string> tracked)
    {
        foreach (var node in block.DescendantNodes())
        {
            var alias = node switch
            {
                VariableDeclaratorSyntax { Initializer.Value: var value } declarator
                    when IsExceptionValue(value, tracked) => declarator.Identifier.ValueText,
                AssignmentExpressionSyntax { Left: IdentifierNameSyntax left, Right: var right }
                    when IsExceptionValue(right, tracked) => left.Identifier.ValueText,
                ForEachStatementSyntax loop
                    when IsExceptionValue(loop.Expression, tracked) => loop.Identifier.ValueText,
                SingleVariableDesignationSyntax designation
                    when IsPatternOnException(designation, tracked) => designation.Identifier.ValueText,
                _ => null,
            };
            if (alias is not null)
                yield return alias;
        }
    }

    /// <summary>
    /// True when <paramref name="expression"/> evaluates to a tracked exception (or a collection
    /// of its inner exceptions): a tracked name followed only by traversal members.
    /// </summary>
    private static bool IsExceptionValue(ExpressionSyntax expression, HashSet<string> tracked)
    {
        var stripped = Unwrap(expression);
        if (stripped is BinaryExpressionSyntax coalesce && coalesce.IsKind(SyntaxKind.CoalesceExpression))
            return IsExceptionValue(coalesce.Left, tracked) || IsExceptionValue(coalesce.Right, tracked);

        var leftmost = LeftmostIdentifier(stripped);
        if (leftmost is null || !tracked.Contains(leftmost.Identifier.ValueText))
            return false;

        var (top, members) = ChainFrom(leftmost);
        return Unwrap(top) == stripped && members.All(TraversalMembers.Contains);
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
                case SubpatternSyntax subpattern
                    when !TraversalMembers.Contains(subpattern.ExpressionColon?.Expression.ToString() ?? string.Empty):
                    return false;
                case IsPatternExpressionSyntax isPattern:
                    return IsExceptionValue(isPattern.Expression, tracked);
                case SwitchStatementSyntax switchStatement:
                    return IsExceptionValue(switchStatement.Expression, tracked);
                case SwitchExpressionSyntax switchExpression:
                    return IsExceptionValue(switchExpression.GoverningExpression, tracked);
                case StatementSyntax:
                    return false;
            }
        }

        return false;
    }

    // ---- Classifying a use ------------------------------------------------

    /// <summary>What a use of a tracked name does, or null when it exposes nothing.</summary>
    private static (SyntaxNode Node, string Reason)? Classify(IdentifierNameSyntax identifier, HashSet<string> tracked)
    {
        if (IsInsideNameof(identifier))
            return null;

        var (top, members) = ChainFrom(identifier);
        var firstOther = members.FirstOrDefault(member => !TraversalMembers.Contains(member));
        if (firstOther is not null)
        {
            return DetailMembers.Contains(firstOther)
                ? (top, $"reads {firstOther} of a caught exception")
                : null;
        }

        return ClassifyExceptionAsText(top, tracked);
    }

    /// <summary>Flags the exception itself being turned into text.</summary>
    private static (SyntaxNode Node, string Reason)? ClassifyExceptionAsText(ExpressionSyntax exception, HashSet<string> tracked)
    {
        var context = exception.Parent;
        while (context is ParenthesizedExpressionSyntax or CastExpressionSyntax)
            context = context.Parent;

        return context switch
        {
            InterpolationSyntax => (exception, "interpolates a caught exception (calls its ToString)"),
            BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression)
                && !(IsExceptionValue(binary.Left, tracked) && IsExceptionValue(binary.Right, tracked))
                => (exception, "concatenates a caught exception (calls its ToString)"),
            ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax call }
                when FormattingCalls.Contains(InvokedName(call) ?? string.Empty)
                => (exception, "formats a caught exception as text"),
            _ => null,
        };
    }

    // ---- Syntax helpers ---------------------------------------------------

    /// <summary>
    /// Walks up from <paramref name="identifier"/> through member accesses, calls, element
    /// accesses, <c>!</c>, <c>?.</c>, parentheses, casts and <c>as</c> where it is the leftmost
    /// operand, and returns the whole chain and the member names along it, in order. Arguments
    /// of calls along the chain are not part of it.
    /// </summary>
    private static (ExpressionSyntax Top, IReadOnlyList<string> Members) ChainFrom(IdentifierNameSyntax identifier)
    {
        ExpressionSyntax current = identifier;
        while (current.Parent is ExpressionSyntax parent && ContinuesChain(parent, current))
            current = parent;

        var members = current.DescendantNodesAndSelf(node => node is not (ArgumentListSyntax or BracketedArgumentListSyntax))
            .OfType<SimpleNameSyntax>()
            .Where(name => name.Parent is MemberAccessExpressionSyntax access && access.Name == name
                           || name.Parent is MemberBindingExpressionSyntax binding && binding.Name == name)
            .OrderBy(name => name.SpanStart)
            .Select(name => name.Identifier.ValueText)
            .ToList();
        return (current, members);
    }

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

    private static IdentifierNameSyntax? LeftmostIdentifier(ExpressionSyntax expression) => expression switch
    {
        IdentifierNameSyntax identifier => identifier,
        MemberAccessExpressionSyntax access => LeftmostIdentifier(access.Expression),
        InvocationExpressionSyntax call => LeftmostIdentifier(call.Expression),
        ElementAccessExpressionSyntax element => LeftmostIdentifier(element.Expression),
        ConditionalAccessExpressionSyntax conditional => LeftmostIdentifier(conditional.Expression),
        _ => null,
    };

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

    private static bool IsInsideLoggingCall(SyntaxNode node) =>
        node.Ancestors().OfType<ArgumentListSyntax>()
            .Any(arguments => arguments.Parent is InvocationExpressionSyntax call
                              && (InvokedName(call)?.StartsWith(LOGGING_CALL_PREFIX, StringComparison.Ordinal) ?? false));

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
