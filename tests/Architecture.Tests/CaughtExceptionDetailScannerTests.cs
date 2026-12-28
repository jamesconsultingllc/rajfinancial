namespace RajFinancial.Architecture.Tests;

/// <summary>
/// Detector tests for <see cref="CaughtExceptionDetailScanner"/>: each positive row is a way to
/// leak a caught exception's detail that the scan must catch, including the bypasses of the
/// earlier regex check; each negative row is safe code it must leave alone.
/// </summary>
public class CaughtExceptionDetailScannerTests
{
    /// <summary>Wraps catch-clause code in a compilable method.</summary>
    private static string InMethod(string body) => $$"""
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Runtime.ExceptionServices;
        using System.Text;
        using System.Text.Json;
        using System.Threading.Tasks;
        using E = System.Exception;

        internal sealed class Sample
        {
            private Exception? last;

            public object Run(StringBuilder sb, string s)
            {
                {{body}}
                return s;
            }

            private static void LogFailed(Exception ex, string message) { }
            private static object Ok(object value) => value;
            private static bool Note(object value) => false;
            private static bool Keep(string value, out string kept) { kept = value; return false; }
            private static bool IsTransient(Exception ex) => false;
        }
        """;

    public static TheoryData<string, string> Leaks() => new()
    {
        { "Message", "try { } catch (Exception ex) { return Ok(ex.Message); }" },
        { "ConditionalMessage", "try { } catch (Exception ex) { return Ok(ex?.Message!); }" },
        { "InnerMessageSuppressed", "try { } catch (Exception ex) { return Ok(ex.InnerException!.Message); }" },
        { "InnerMessageConditional", "try { } catch (Exception ex) { return Ok(ex.InnerException?.Message!); }" },
        { "InnerInnerMessage", "try { } catch (Exception ex) { return Ok(ex.InnerException!.InnerException!.Message); }" },
        { "BaseExceptionMessage", "try { } catch (Exception ex) { return Ok(ex.GetBaseException().Message); }" },
        { "AggregateElementMessage", "try { } catch (AggregateException ex) { return Ok(ex.InnerExceptions[0].Message); }" },
        { "ToString", "try { } catch (Exception ex) { return Ok(ex.ToString()); }" },
        { "StackTrace", "try { } catch (Exception ex) { return Ok(ex.StackTrace!); }" },
        { "Data", "try { } catch (Exception ex) { return Ok(ex.Data[\"k\"]!); }" },
        { "Source", "try { } catch (Exception ex) { return Ok(ex.Source!); }" },
        { "Interpolation", "try { } catch (Exception ex) { return Ok($\"failed: {ex}\"); }" },
        { "InterpolatedInner", "try { } catch (Exception ex) { return Ok($\"failed: {ex.InnerException}\"); }" },
        { "Concatenation", "try { } catch (Exception ex) { return Ok(\"failed: \" + ex); }" },
        { "StringFormat", "try { } catch (Exception ex) { return Ok(string.Format(\"{0}\", ex)); }" },
        { "StringBuilderAppend", "try { } catch (Exception ex) { sb.Append(ex); }" },
        { "ConvertToString", "try { } catch (Exception ex) { return Ok(Convert.ToString(ex)!); }" },
        { "LocalAlias", "try { } catch (Exception ex) { var e = ex; return Ok(e.Message); }" },
        { "InnerAlias", "try { } catch (Exception ex) { var inner = ex.InnerException; return Ok(inner!.Message); }" },
        { "CastAlias", "try { } catch (Exception ex) { var inner = (Exception)ex.InnerException!; return Ok(inner.Message); }" },
        { "CoalesceAlias", "try { } catch (Exception ex) { var e = ex.InnerException ?? ex; return Ok(e.Message); }" },
        { "AliasOfAlias", "try { } catch (Exception ex) { var a = ex; var b = a.GetBaseException(); return Ok(b.Message); }" },
        { "AssignedField", "try { } catch (Exception ex) { last = ex; return Ok(last.Message); }" },
        { "MessageOnNextLine", "try { } catch (Exception ex) { return Ok(ex\n                    .Message); }" },
        { "GlobalQualifiedType", "try { } catch (global::System.Exception ex) { return Ok(ex.Message); }" },
        { "UsingAliasType", "try { } catch (E ex) { return Ok(ex.Message); }" },
        { "DoubleSlashInStringOnSameLine", "try { } catch (Exception ex) { return Ok(\"https://example.test/\" + ex.Message); }" },
        { "IsPatternVariable", "try { } catch (Exception ex) { if (ex.InnerException is TimeoutException timeout) return Ok(timeout.Message); }" },
        { "SwitchCaseVariable", "try { } catch (Exception ex) { switch (ex) { case InvalidOperationException ioe: return Ok(ioe.Message); } }" },
        { "SwitchExpressionArm", "try { } catch (Exception ex) { return Ok(ex switch { InvalidOperationException ioe => ioe.Message, _ => \"x\" }); }" },
        { "InnerExceptionSubpattern", "try { } catch (Exception ex) { if (ex is { InnerException: TimeoutException t }) return Ok(t.Message); }" },
        { "ForEachInner", "try { } catch (AggregateException ex) { foreach (var inner in ex.Flatten().InnerExceptions) sb.Append(inner.Message); }" },
        { "Lambda", "try { } catch (Exception ex) { return Task.Run(() => ex.Message); }" },
        { "NestedCatch", "try { } catch (Exception ex) { try { } catch (Exception inner) { return Ok(inner.Message + ex.Message); } }" },
        { "MessageInLogCall", "try { } catch (Exception ex) { LogFailed(ex, ex.Message); }" },
        // Any member outside the reviewed list is flagged, so subtype detail is caught too.
        { "HelpLink", "try { } catch (Exception ex) { return Ok(ex.HelpLink!); }" },
        { "SqlErrorsMessage", "try { } catch (Exception ex) { if (ex is SqlException sql) return Ok(sql.Errors[0].Message); }" },
        { "ArgumentParamName", "try { } catch (ArgumentException ex) { return Ok(ex.ParamName!); }" },
        { "DbUpdateEntries", "try { } catch (DbUpdateException ex) { return Ok(ex.Entries); }" },
        // LINQ element operators and ExceptionDispatchInfo lead to another exception.
        { "FirstMessage", "try { } catch (AggregateException ex) { return Ok(ex.InnerExceptions.First().Message); }" },
        { "FirstOrDefaultAlias", "try { } catch (AggregateException ex) { var first = ex.InnerExceptions.FirstOrDefault(); return Ok(first!.Message); }" },
        { "SingleMessage", "try { } catch (AggregateException ex) { return Ok(ex.InnerExceptions.Single().Message); }" },
        { "SingleOrDefaultMessage", "try { } catch (AggregateException ex) { return Ok(ex.InnerExceptions.SingleOrDefault()!.Message); }" },
        { "LastMessage", "try { } catch (AggregateException ex) { return Ok(ex.Flatten().InnerExceptions.Last().Message); }" },
        { "LastOrDefaultMessage", "try { } catch (AggregateException ex) { return Ok(ex.InnerExceptions.LastOrDefault()?.Message!); }" },
        { "ElementAtMessage", "try { } catch (AggregateException ex) { return Ok(ex.InnerExceptions.ElementAt(0).Message); }" },
        { "OfTypeFirstMessage", "try { } catch (AggregateException ex) { return Ok(ex.InnerExceptions.OfType<TimeoutException>().First().Message); }" },
        { "ToListIndexer", "try { } catch (AggregateException ex) { return Ok(ex.InnerExceptions.ToList()[0].Message); }" },
        { "ToArrayAlias", "try { } catch (AggregateException ex) { var all = ex.InnerExceptions.ToArray(); return Ok(all[0].Message); }" },
        { "DispatchInfoSource", "try { } catch (Exception ex) { return Ok(ExceptionDispatchInfo.Capture(ex).SourceException.Message); }" },
        { "DispatchInfoAlias", "try { } catch (Exception ex) { var captured = ExceptionDispatchInfo.Capture(ex).SourceException; return Ok(captured.Message); }" },
        { "QualifiedDispatchInfo", "try { } catch (Exception ex) { return Ok(System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex).SourceException.ToString()); }" },
        { "ConditionalAlias", "try { } catch (Exception ex) { var e = s.Length > 0 ? ex : null; return Ok(e!.Message); }" },
        // += is concatenation.
        { "PlusAssign", "try { } catch (Exception ex) { s += ex; return Ok(s); }" },
        { "PlusAssignInner", "try { } catch (Exception ex) { s += ex.InnerException; return Ok(s); }" },
        // Property subpatterns read the member too.
        { "MessageSubpattern", "try { } catch (Exception ex) { if (ex is { Message: var m }) return Ok(m); }" },
        { "MessageSubpatternConstant", "try { } catch (Exception ex) { if (ex is { Message: \"x\" }) return Ok(s); }" },
        { "ExtendedSubpattern", "try { } catch (Exception ex) { if (ex is { InnerException.Message: var m }) return Ok(m); }" },
        { "NestedSubpattern", "try { } catch (Exception ex) { if (ex is { InnerException: { Message: var m } }) return Ok(m); }" },
        { "SwitchExpressionSubpattern", "try { } catch (Exception ex) { return Ok(ex switch { { Message: var m } => m, _ => \"x\" }); }" },
        { "SwitchStatementSubpattern", "try { } catch (Exception ex) { switch (ex) { case { Message: var m }: return Ok(m); } }" },
        { "SubpatternOnAlias", "try { } catch (Exception ex) { var e = ex; if (e is { StackTrace: { } trace }) return Ok(trace); }" },
        // Serializers and other sinks.
        { "JsonSerialize", "try { } catch (Exception ex) { return Ok(JsonSerializer.Serialize(ex)); }" },
        { "JsonSerializeToElement", "try { } catch (Exception ex) { return Ok(JsonSerializer.SerializeToElement(ex.InnerException)); }" },
        { "JsonSerializeToUtf8Bytes", "try { } catch (Exception ex) { return Ok(JsonSerializer.SerializeToUtf8Bytes(ex)); }" },
        { "WriteAsJsonAsync", "try { } catch (Exception ex) { return response.WriteAsJsonAsync(ex); }" },
        { "SerializationFactory", "try { } catch (Exception ex) { return serializationFactory.SerializeAsync(ex, \"application/json\"); }" },
        { "StringBuilderInsert", "try { } catch (Exception ex) { sb.Insert(0, ex); }" },
        { "StringBuilderAppendJoin", "try { } catch (AggregateException ex) { sb.AppendJoin(\",\", ex.InnerExceptions); }" },
        { "AnonymousObject", "try { } catch (Exception ex) { return Ok(new { Error = ex }); }" },
        { "AnonymousObjectInner", "try { } catch (Exception ex) { return Ok(new { ex.InnerException }); }" },
        { "ObjectInitializer", "try { } catch (Exception ex) { return Ok(new Holder { Error = ex }); }" },
        { "InitializerMemberNamedLikeLocal", "var Error = s; try { } catch (Exception ex) { return Ok(new Holder { Error = ex }); }" },
        { "DictionaryInitializer", "try { } catch (Exception ex) { return Ok(new Dictionary<string, object> { [\"error\"] = ex }); }" },
        { "FieldAssignment", "try { } catch (Exception ex) { last = ex; return Ok(s); }" },
        { "ThisFieldAssignment", "try { } catch (Exception ex) { this.last = ex; return Ok(s); }" },
        { "PropertyAssignment", "try { } catch (Exception ex) { holder.Error = ex.InnerException; return Ok(s); }" },
        // Exception filters: assignments, out arguments and calls that are not predicates.
        { "FilterAssignment", "string? msg = null; try { } catch (Exception ex) when ((msg = ex.Message) is not null) { return Ok(msg); }" },
        { "FilterCompoundAssignment", "try { } catch (Exception ex) when ((s += ex.Message) is not null) { return Ok(s); }" },
        { "FilterOutArgument", "try { } catch (Exception ex) when (Keep(ex.Message, out var kept)) { return Ok(kept); }" },
        { "FilterPredicateWithOutArgument", "try { } catch (Exception ex) when (IsTransient(ex, out var copy)) { return Ok(copy); }" },
        { "FilterNonPredicateCall", "try { } catch (Exception ex) when (Note(ex)) { return Ok(s); }" },
        { "FilterNonPredicateCallOnDetail", "try { } catch (Exception ex) when (Note(ex.Message.Contains(\"x\"))) { return Ok(s); }" },
        { "FilterConstructor", "try { } catch (Exception ex) when (new Holder(ex).Ok) { return Ok(s); }" },
        { "FilterSubpatternDesignation", "try { } catch (Exception ex) when (ex is { Message: var m }) { return Ok(m); }" },
        { "FilterIsVarOnDetail", "try { } catch (Exception ex) when (ex.Message is var m && m.Length > 0) { return Ok(m); }" },
        { "FilterPatternVariableReadInBlock", "try { } catch (Exception ex) when (ex is InvalidOperationException ioe) { return Ok(ioe.Message); }" },
    };

    [Theory]
    [MemberData(nameof(Leaks))]
    public void Scan_FlagsLeak(string name, string body)
    {
        var scan = CaughtExceptionDetailScanner.Scan(InMethod(body), name);

        scan.Findings.Should().NotBeEmpty($"'{name}' exposes a caught exception's detail");
    }

    public static TheoryData<string, string> SafeCode() => new()
    {
        { "LogAndRethrow", "try { } catch (Exception ex) { LogFailed(ex, \"fixed\"); throw; }" },
        { "TypeName", "try { } catch (Exception ex) { return Ok(ex.GetType().Name); }" },
        { "HResult", "try { } catch (Exception ex) { return Ok(ex.HResult); }" },
        { "WrapAsInner", "try { } catch (Exception ex) { throw new InvalidOperationException(\"fixed\", ex); }" },
        { "TypeCheck", "try { } catch (Exception ex) { return Ok(ex is TimeoutException); }" },
        { "Nameof", "try { } catch (Exception ex) { return Ok(nameof(ex.Message)); }" },
        { "NoVariable", "try { } catch (Exception) { return Ok(\"fixed\"); }" },
        { "NoDeclaration", "try { } catch { return Ok(\"fixed\"); }" },
        { "CommentAndString", "try { } catch (Exception ex) { // ex.Message\n return Ok(\"ex.Message\" + nameof(ex)); }" },
        { "OtherObjectsMessage", "try { } catch (Exception ex) { var other = new InvalidOperationException(\"x\"); LogFailed(ex, \"fixed\"); return Ok(other.Message); }" },
        { "NonTraversalProperty", "try { } catch (Exception ex) when (ex is not null) { var code = ex.HResult; return Ok(code.ToString()); }" },
        { "PropertySubpattern", "try { } catch (Exception ex) { if (ex is { HResult: var code }) return Ok(code.ToString()); }" },
        { "ExceptionFilter", "try { } catch (Exception ex) when (ex.Message.Length > 0) { return Ok(\"fixed\"); }" },
        { "FilterPredicateCall", "try { } catch (Exception ex) when (ex.Message.Contains(\"timeout\") || string.IsNullOrEmpty(ex.Source)) { return Ok(\"fixed\"); }" },
        { "FilterReviewedHelper", "try { } catch (Exception ex) when (IsTransient(ex)) { return Ok(\"fixed\"); }" },
        { "FilterConstantSubpattern", "try { } catch (Exception ex) when (ex is { Message: \"x\" }) { return Ok(\"fixed\"); }" },
        { "FilterTypePatternVariable", "try { } catch (Exception ex) when (ex is SqlException { Number: 1205 } sql) { return Ok(sql.Number); }" },
        { "ReviewedStatus", "try { } catch (RequestFailedException ex) when (ex.Status == 409) { return Ok(ex.Status + ex.ErrorCode!); }" },
        { "ReviewedStatusCode", "try { } catch (HttpRequestException ex) { return Ok(ex.StatusCode!); }" },
        { "FirstInnerType", "try { } catch (AggregateException ex) { return Ok(ex.InnerExceptions.First().GetType().Name); }" },
        { "FirstOrDefaultAliasHResult", "try { } catch (AggregateException ex) { var first = ex.Flatten().InnerExceptions.OfType<TimeoutException>().FirstOrDefault(); return Ok(first?.HResult ?? 0); }" },
        { "ToListIndexerType", "try { } catch (AggregateException ex) { return Ok(ex.InnerExceptions.ToList()[0].GetType().Name); }" },
        { "InnerCount", "try { } catch (AggregateException ex) { return Ok(ex.InnerExceptions.Count); }" },
        { "DispatchInfoThrow", "try { } catch (Exception ex) { ExceptionDispatchInfo.Capture(ex).Throw(); }" },
        { "TypeNameInAnonymousObject", "try { } catch (Exception ex) { return Ok(new { Type = ex.GetType().Name }); }" },
        { "TraversalTypeSubpattern", "try { } catch (Exception ex) { if (ex is { InnerException: TimeoutException }) return Ok(\"fixed\"); }" },
        { "LocalAssignment", "Exception? captured = null; try { } catch (Exception ex) { captured = ex; } return Ok(captured is null);" },
        { "MemberNamedLikeVariable", "try { } catch (Exception ex) { LogFailed(ex, \"fixed\"); return Ok(s.Length); }" },
        { "PassedToHelper", "try { } catch (Exception ex) { LogFailed(ex, \"fixed\"); last = null; return Ok(\"fixed\"); }" },
    };

    [Theory]
    [MemberData(nameof(SafeCode))]
    public void Scan_LeavesSafeCodeAlone(string name, string body)
    {
        var scan = CaughtExceptionDetailScanner.Scan(InMethod(body), name);

        scan.Findings.Should().BeEmpty($"'{name}' exposes nothing");
    }

    [Fact]
    public void Scan_ReportsTheLineAndExpressionOfEachRead()
    {
        const string body = "try { } catch (Exception ex) { LogFailed(ex, ex.Message); return Ok(ex.Source); }";

        var scan = CaughtExceptionDetailScanner.Scan(InMethod(body), "Sample.cs");

        scan.Findings.Select(finding => finding.Code).Should().Equal("ex.Message", "ex.Source");
        scan.Findings.Should().OnlyContain(finding => finding.Line == 16 && finding.Source == "Sample.cs");
    }

    [Fact]
    public void Scan_CountsEveryCatchClause()
    {
        const string body = "try { } catch (TimeoutException) { } catch (Exception ex) { LogFailed(ex, \"x\"); } catch { }";

        CaughtExceptionDetailScanner.Scan(InMethod(body), "Sample.cs").CatchClauses.Should().Be(3);
    }

    [Fact]
    public void Scan_WithConditionalCompilation_Refuses()
    {
        var source = "#if DEBUG\n" + InMethod("try { } catch (Exception ex) { return Ok(ex.Message); }") + "\n#endif";

        var act = () => CaughtExceptionDetailScanner.Scan(source, "Sample.cs");

        act.Should().Throw<InvalidOperationException>().WithMessage("*conditional compilation*");
    }

    [Fact]
    public void Scan_WithSyntaxError_Refuses()
    {
        var act = () => CaughtExceptionDetailScanner.Scan("class Broken {", "Broken.cs");

        act.Should().Throw<InvalidOperationException>().WithMessage("*syntax error*");
    }
}
