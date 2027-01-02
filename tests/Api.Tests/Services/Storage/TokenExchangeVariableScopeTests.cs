using System.Reflection;
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RajFinancial.Api.Tests.StepDefinitions.Storage;
using Reqnroll;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// AB#674: only the keyless tests clear the workload-identity token-file variable, and each restores the
/// value it found, so a runner that sets the variable keeps it for every other test. The runner's value is
/// an inert path; no file or credential is involved.
/// </summary>
[Collection(nameof(TokenExchangeVariableCollection))]
public sealed class TokenExchangeVariableScopeTests : IDisposable
{
    private const string TOKEN_FILE_VARIABLE = TableStoreFailures.FederatedTokenFileVariable;
    private const string RUNNER_VALUE = KeylessCredentialInputs.RunnerTokenFilePath;
    private const string TEST_FAILURE = "Synthetic test failure.";

    // These tests set the runner's value themselves, so the real one is restored after each.
    private readonly TokenExchangeVariableScope tokenFile = TokenExchangeVariableScope.Clear();

    public void Dispose() => tokenFile.Dispose();

    [Fact]
    public void A_scope_clears_the_variable_and_restores_the_runners_value_over_a_tests_value()
    {
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, RUNNER_VALUE);

        using (TokenExchangeVariableScope.Clear())
        {
            Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE).Should().BeNull();
            Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, KeylessCredentialInputs.TokenFilePath);
        }

        Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE).Should().Be(RUNNER_VALUE);
    }

    [Fact]
    public void A_keyless_scenario_context_starts_without_the_runners_value_and_restores_it_after_setting_its_own()
    {
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, RUNNER_VALUE);

        using (var context = new KeylessTableStorageContext())
        {
            Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE).Should().BeNull();
            context.SetTokenFileVariable(true);
        }

        Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE).Should().Be(RUNNER_VALUE);
    }

    // A scope held in a local, unwound by an exception. A scope held in a test-class field is restored when xUnit disposes
    // the class, also after a failing test; Every_test_class_that_clears_the_variable_runs_in_the_serial_collection
    // checks those classes are disposable.
    [Fact]
    public void A_scope_left_by_an_exception_restores_the_runners_value_over_a_tests_value()
    {
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, RUNNER_VALUE);

        var leave = () =>
        {
            using var scope = TokenExchangeVariableScope.Clear();
            scope.Set(KeylessCredentialInputs.TokenFilePath);
            throw new InvalidOperationException(TEST_FAILURE);
        };

        leave.Should().Throw<InvalidOperationException>().WithMessage(TEST_FAILURE);
        Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE).Should().Be(RUNNER_VALUE);
    }

    [Fact]
    public void A_keyless_scenario_context_restores_the_runners_value_when_disposing_its_services_throws()
    {
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, RUNNER_VALUE);
        var context = new KeylessTableStorageContext();
        context.Register(services => services.AddSingleton<IStartupValidator, OnlyAsyncDisposable>());
        context.ValidateStartup();
        context.StartupFailure.Should().BeNull();
        context.SetTokenFileVariable(true);

        context.Invoking(scenario => scenario.Dispose())
            .Should().Throw<InvalidOperationException>().WithMessage($"*{nameof(OnlyAsyncDisposable)}*");
        Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE).Should().Be(RUNNER_VALUE);
    }

    // Reqnroll can start the keyless feature on a second pooled test runner before the first ends it. The runner has
    // no value here (this class's scope cleared it), so the hooks hold the inert value until the last end.
    [Fact]
    public void The_feature_hooks_restore_the_runners_value_only_when_the_last_runner_ends_the_feature()
    {
        string? heldAfterTheFirstEnd;
        KeylessTableStorageHooks.HoldTheTokenFileVariable();
        try
        {
            KeylessTableStorageHooks.HoldTheTokenFileVariable();
            KeylessTableStorageHooks.TheLastScenarioRestoredTheTokenFileVariable();
            heldAfterTheFirstEnd = Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE);
        }
        finally
        {
            KeylessTableStorageHooks.TheLastScenarioRestoredTheTokenFileVariable();
        }

        heldAfterTheFirstEnd.Should().Be(KeylessCredentialInputs.RunnerTokenFilePath, "the second runner still holds the feature");
        Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE).Should().BeNull("the last end restores the runner's value");
    }

    // An end without a start fails before it changes the count or the variable: the next start is still the first, and
    // its end the last, which restores the runner's missing value.
    [Fact]
    public void The_feature_hooks_refuse_an_end_without_a_start()
    {
        var end = KeylessTableStorageHooks.TheLastScenarioRestoredTheTokenFileVariable;

        end.Should().Throw<Exception>().WithMessage($"*{KeylessTableStorageHooks.EndsFollowStarts}*");
        Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE).Should().BeNull();

        string? held;
        KeylessTableStorageHooks.HoldTheTokenFileVariable();
        try
        {
            held = Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE);
        }
        finally
        {
            KeylessTableStorageHooks.TheLastScenarioRestoredTheTokenFileVariable();
        }

        held.Should().Be(KeylessCredentialInputs.RunnerTokenFilePath, "the next start is the first, which holds the inert value");
        Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE).Should().BeNull("its end is the last, so the count was unchanged");
    }

    // The runner's own value differs from the inert one the hooks hold when the runner has none, so the end must write
    // back exactly what the start found, even when the check before it fails.
    [Fact]
    public void The_feature_hooks_restore_the_runners_own_value_when_the_last_scenario_leaked_another()
    {
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, KeylessCredentialInputs.TokenFilePath);
        KeylessTableStorageHooks.HoldTheTokenFileVariable();
        var held = Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE);
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, KeylessCredentialInputs.RunnerTokenFilePath);

        var end = KeylessTableStorageHooks.TheLastScenarioRestoredTheTokenFileVariable;

        end.Should().Throw<Exception>().WithMessage($"*{KeylessTableStorageHooks.Restored}*");
        held.Should().Be(KeylessCredentialInputs.TokenFilePath, "the start holds the runner's own value");
        Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE)
            .Should().Be(KeylessCredentialInputs.TokenFilePath, "the end restores the runner's own value");
    }

    [Fact]
    public void A_restored_scope_refuses_to_set_the_variable_because_nothing_would_restore_it()
    {
        Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, RUNNER_VALUE);
        var scope = TokenExchangeVariableScope.Clear();
        scope.Dispose();

        scope.Invoking(restored => restored.Set(KeylessCredentialInputs.TokenFilePath))
            .Should().Throw<ObjectDisposedException>();
        Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE).Should().Be(RUNNER_VALUE);
    }

    // A module initializer or a Reqnroll test-run hook runs once before every test in the assembly, so it would change
    // the variable for unrelated tests too.
    [Fact]
    public void The_test_assembly_declares_no_module_initializer_or_test_run_hook() =>
        typeof(TokenExchangeVariableScopeTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(ModuleInitializerAttribute), inherit: false)
                || method.IsDefined(typeof(BeforeTestRunAttribute), inherit: false))
            .Select(method => $"{method.DeclaringType!.FullName}.{method.Name}")
            .Should().BeEmpty("either would change the environment of every test in the assembly");

    // Parallelization disabled also keeps the collection from running beside the parallel tests, which keep the
    // runner's value.
    [Fact]
    public void The_collection_that_clears_the_variable_runs_apart_from_the_parallel_tests() =>
        typeof(TokenExchangeVariableCollection).GetCustomAttributesData()
            .Where(attribute => attribute.AttributeType == typeof(CollectionDefinitionAttribute)
                && attribute.ConstructorArguments[0].Value as string == nameof(TokenExchangeVariableCollection))
            .SelectMany(attribute => attribute.NamedArguments)
            .Should().ContainSingle(argument =>
                argument.MemberName == nameof(CollectionDefinitionAttribute.DisableParallelization)
                && Equals(argument.TypedValue.Value, true));

    // The variable is process-wide: a test clearing it beside another would restore the other's value.
    [Fact]
    public void Every_test_class_that_clears_the_variable_runs_in_the_serial_collection()
    {
        var scopedTestClasses = ScopedTestClasses();

        scopedTestClasses.Should().Contain(typeof(TokenExchangeVariableScopeTests));
        scopedTestClasses
            .Where(type => !type.GetCustomAttributesData().Any(attribute =>
                attribute.AttributeType == typeof(CollectionAttribute)
                && attribute.ConstructorArguments[0].Value as string == nameof(TokenExchangeVariableCollection)))
            .Select(type => type.FullName)
            .Should().BeEmpty();
        // xUnit disposes a test class only when it is disposable; otherwise its scope never restores the value.
        scopedTestClasses
            .Where(type => !typeof(IDisposable).IsAssignableFrom(type))
            .Select(type => type.FullName)
            .Should().BeEmpty();
    }

    // What xUnit does around each test of those classes: construct the class, which clears the variable, then dispose
    // it, which must restore the value its scope found, also when the test set its own.
    [Fact]
    public void Disposing_each_test_class_that_clears_the_variable_restores_the_runners_value_over_a_tests_value()
    {
        var scopedTestClasses = ScopedTestClasses();
        var notRestored = new List<string>();

        foreach (var type in scopedTestClasses)
        {
            Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, RUNNER_VALUE);
            var instance = Activator.CreateInstance(type);
            var cleared = Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE) is null;
            Environment.SetEnvironmentVariable(TOKEN_FILE_VARIABLE, KeylessCredentialInputs.TokenFilePath);
            (instance as IDisposable)?.Dispose();
            if (!cleared || Environment.GetEnvironmentVariable(TOKEN_FILE_VARIABLE) != RUNNER_VALUE)
                notRestored.Add(type.FullName!);
        }

        scopedTestClasses.Should().Contain(typeof(TokenExchangeVariableScopeTests));
        notRestored.Should().BeEmpty(
            "constructing each class clears the variable and disposing it restores the value its scope found");
    }

    private static List<Type> ScopedTestClasses() =>
        typeof(TokenExchangeVariableScopeTests).Assembly.GetTypes()
            .Where(type => type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .Any(field => field.FieldType == typeof(TokenExchangeVariableScope)))
            .Where(type => type.GetMethods().Any(method => method.IsDefined(typeof(FactAttribute), inherit: true)))
            .ToList();

    // Resolved by startup validation, so the provider creates it and must dispose it with the scenario's services. A
    // service that is only asynchronously disposable makes the provider's synchronous Dispose throw.
    private sealed class OnlyAsyncDisposable : IStartupValidator, IAsyncDisposable
    {
        public void Validate()
        {
            // Nothing to validate: the test needs only a service that the provider created and must dispose.
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
