using RajFinancial.Client.Core.Configuration;

namespace RajFinancial.Architecture.Tests;

/// <summary>
/// Architectural invariants for the Avalonia desktop client layering.
/// </summary>
/// <remarks>
/// <para>
/// Source: <c>docs/plans/2026-05-11-avalonia-replacement-plan-a.md</c>
/// §5 (directory layout) and §3.4 (architecture rule).
/// </para>
/// <para>
/// <c>Client.Core</c> is a headless library that must remain usable in non-UI hosts
/// (unit tests, future CLI tooling, server-side rendering). Pulling in any Avalonia
/// package would chain in System.Drawing, Skia, font/codec natives, and an
/// <c>ApplicationLifetime</c> — none of which belong below the UI shell.
/// </para>
/// </remarks>
public class ClientLayeringTests
{
    /// <summary>
    /// <c>Client.Core</c> MUST NOT take a runtime dependency on any Avalonia package.
    /// UI concerns live in <c>Client.App</c>; <c>Client.Core</c> stays headless.
    /// </summary>
    [Fact]
    public void ClientCore_ShouldNotDependOn_Avalonia()
    {
        var result = Types
            .InAssembly(typeof(ClientObservabilityDomains).Assembly)
            .ShouldNot()
            .HaveDependencyOn("Avalonia")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            "Client.Core must remain UI-agnostic; Avalonia deps belong in Client.App. Offenders: "
            + string.Join(", ", result.FailingTypeNames ?? []));
    }
}
