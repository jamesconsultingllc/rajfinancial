using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace RajFinancial.Api.Tests.Serialization;

internal static partial class SerializedRouteScanner
{
    public static IReadOnlyList<(string Method, string Route)> FindSerializedRoutesInFiles(
        IEnumerable<string> paths,
        Func<string, string> readSource) =>
        paths.Where(path => !path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)
                .SkipLast(1)
                .Any(segment => segment.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                                segment.Equals("obj", StringComparison.OrdinalIgnoreCase)))
            .SelectMany(path => FindSerializedRoutes(readSource(path), path))
            .ToArray();

    public static IReadOnlyList<(string Method, string Route)> FindSerializedRoutes(
        string source,
        string sourceName)
    {
        var tree = CSharpSyntaxTree.ParseText(source, path: sourceName);
        var root = tree.GetRoot();
        var conditional = root.DescendantTrivia(descendIntoTrivia: true)
            .Select(trivia => trivia.GetStructure())
            .FirstOrDefault(node => node is IfDirectiveTriviaSyntax or ElifDirectiveTriviaSyntax);
        if (conditional is not null)
        {
            var line = (conditional.GetLocation().GetLineSpan().StartLinePosition.Line + 1)
                .ToString(CultureInfo.InvariantCulture);
            throw new InvalidOperationException(
                $"{sourceName}:{line}: the tripwire does not support conditional compilation in API source files, including Functions files.");
        }

        var error = tree.GetDiagnostics().FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        if (error is not null)
            throw new InvalidOperationException($"{sourceName}: syntax error: {error}");

        foreach (var name in root.DescendantNodes().OfType<SimpleNameSyntax>()
                     .Where(name => name.Identifier.ValueText == "CreateSerializedResponseAsync"))
        {
            SyntaxNode callee = name.Parent switch
            {
                MemberAccessExpressionSyntax member when member.Name == name => member,
                MemberBindingExpressionSyntax binding when binding.Name == name => binding,
                _ => name
            };
            if (callee.Parent is InvocationExpressionSyntax invocation && invocation.Expression == callee)
                continue;
            if (name.Ancestors().OfType<InvocationExpressionSyntax>().Any(invocation =>
                    invocation.Expression is IdentifierNameSyntax identifier &&
                    identifier.Identifier.ValueText == "nameof" &&
                    invocation.ArgumentList.Arguments.Any(argument => argument.Span.Contains(name.Span))))
                continue;

            var line = (name.GetLocation().GetLineSpan().StartLinePosition.Line + 1)
                .ToString(CultureInfo.InvariantCulture);
            throw new InvalidOperationException(
                $"{sourceName}:{line}: CreateSerializedResponseAsync is referenced without a direct invocation; "
                + "the tripwire cannot determine its route.");
        }

        var routes = new List<(string Method, string Route)>();
        foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                     .Where(invocation => GetInvokedName(invocation.Expression) == "CreateSerializedResponseAsync"))
        {
            var line = (invocation.GetLocation().GetLineSpan().StartLinePosition.Line + 1)
                .ToString(CultureInfo.InvariantCulture);
            var method = invocation.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
            var trigger = method?.ParameterList.Parameters
                .SelectMany(parameter => parameter.AttributeLists)
                .SelectMany(list => list.Attributes)
                .FirstOrDefault(attribute => GetAttributeName(attribute.Name) is "HttpTrigger" or "HttpTriggerAttribute");

            if (trigger is null)
                throw new InvalidOperationException(
                    $"{sourceName}:{line}: CreateSerializedResponseAsync in method "
                    + $"'{method?.Identifier.ValueText ?? "<none>"}' without an HttpTrigger attribute. "
                    + "This scanner does not infer routes for helper methods; move the call into a triggered method.");

            var arguments = trigger.ArgumentList?.Arguments ?? default;
            var routeArgument = arguments.FirstOrDefault(argument => argument.NameEquals?.Name.Identifier.ValueText == "Route");
            if (routeArgument?.Expression is not LiteralExpressionSyntax routeLiteral ||
                !routeLiteral.IsKind(SyntaxKind.StringLiteralExpression))
                throw new InvalidOperationException(
                    $"{sourceName}:{line}: HttpTrigger Route for method '{method!.Identifier.ValueText}' must be a single string literal.");

            // HttpTrigger has (params string[] methods) and
            // (AuthorizationLevel authLevel, params string[] methods) constructors.
            // A leading string literal is a verb; any other leading argument must be
            // an AuthorizationLevel, so a verb constant is never silently skipped.
            var positional = arguments.Where(argument => argument.NameEquals is null).ToArray();
            var leadingIsVerb = positional.Length > 0 &&
                positional[0].Expression is LiteralExpressionSyntax leadingLiteral &&
                leadingLiteral.IsKind(SyntaxKind.StringLiteralExpression);
            if (positional.Length > 0 && !leadingIsVerb && !IsAuthorizationLevel(positional[0].Expression))
                throw new InvalidOperationException(
                    $"{sourceName}:{line}: the first HttpTrigger argument for method '{method!.Identifier.ValueText}' "
                    + "must be an AuthorizationLevel member or a string literal HTTP verb.");

            var verbArguments = leadingIsVerb ? positional : positional.Skip(1).ToArray();
            if (verbArguments.Any(argument =>
                    argument.Expression is not LiteralExpressionSyntax literal ||
                    !literal.IsKind(SyntaxKind.StringLiteralExpression)))
                throw new InvalidOperationException(
                    $"{sourceName}:{line}: each HTTP verb for method '{method!.Identifier.ValueText}' must be a string literal.");

            var verbs = verbArguments
                .Select(argument => ((LiteralExpressionSyntax)argument.Expression).Token.ValueText.ToUpperInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            if (verbs.Length == 0)
                throw new InvalidOperationException(
                    $"{sourceName}:{line}: HttpTrigger for method '{method!.Identifier.ValueText}' has no literal HTTP verbs.");

            var template = RouteConstraint().Replace(routeLiteral.Token.ValueText, "{$1}");
            routes.AddRange(verbs.Select(verb => (verb, template)));
        }

        return routes;
    }

    /// <summary>A parameter with constraints, which are not part of the template in the route map.</summary>
    [GeneratedRegex(@"\{(\w+):[^{}]*\}")]
    private static partial Regex RouteConstraint();

    private static string? GetInvokedName(ExpressionSyntax expression) =>
        expression switch
        {
            SimpleNameSyntax name => name.Identifier.ValueText,
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
            _ => null
        };

    private static bool IsAuthorizationLevel(ExpressionSyntax expression) =>
        expression is MemberAccessExpressionSyntax { Expression: var owner } &&
        owner switch
        {
            SimpleNameSyntax simple => simple.Identifier.ValueText == "AuthorizationLevel",
            MemberAccessExpressionSyntax qualified => qualified.Name.Identifier.ValueText == "AuthorizationLevel",
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText == "AuthorizationLevel",
            _ => false
        };

    private static string? GetAttributeName(NameSyntax name) =>
        name switch
        {
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
            _ => null
        };
}
