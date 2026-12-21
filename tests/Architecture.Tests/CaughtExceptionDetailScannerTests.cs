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
        using System.Text;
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
        { "LoggingCallWhenNotAllowed", "try { } catch (Exception ex) { LogFailed(ex, ex.Message); }" },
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
    public void Scan_WithLoggingCallsAllowed_AllowsReadsInsideLogArgumentsOnly()
    {
        const string body = "try { } catch (Exception ex) { LogFailed(ex, ex.Message); return Ok(ex.Message); }";

        var scan = CaughtExceptionDetailScanner.Scan(InMethod(body), "Sample.cs", allowLoggingCalls: true);

        scan.Findings.Should().ContainSingle("only the read outside the Log call is a leak")
            .Which.Code.Should().Be("ex.Message");
        scan.Findings[0].Line.Should().Be(12);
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
