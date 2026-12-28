using System.Reflection;
using Microsoft.Azure.Functions.Worker;

namespace RajFinancial.Api.Tests.Middleware;

/// <summary>
/// Test stand-in for the Functions worker's internal <c>IFunctionBindingsFeature</c>, which
/// <c>FunctionContext.GetInvocationResult()</c> requires. The interface is internal to the SDK,
/// so this proxy is created for it at run time and simply records property values.
/// </summary>
/// <remarks>
/// <see cref="DispatchProxy"/> requires a public, non-sealed proxy type with a public
/// parameterless constructor.
/// </remarks>
public class RecordingFunctionBindingsFeature : DispatchProxy
{
    private const string FEATURE_TYPE_NAME = "Microsoft.Azure.Functions.Worker.Context.Features.IFunctionBindingsFeature";
    private const string INVOCATION_RESULT_PROPERTY = "InvocationResult";
    private const string GETTER_PREFIX = "get_";
    private const string SETTER_PREFIX = "set_";

    /// <summary>The SDK's internal bindings feature interface.</summary>
    internal static readonly Type FeatureType =
        typeof(FunctionContext).Assembly.GetType(FEATURE_TYPE_NAME, throwOnError: true)!;

    private readonly Dictionary<string, object?> values = new();

    /// <summary>Creates a recording proxy that implements <see cref="FeatureType"/>.</summary>
    internal static object Create() =>
        DispatchProxy.Create(FeatureType, typeof(RecordingFunctionBindingsFeature));

    /// <summary>Reads the invocation result recorded by <paramref name="feature"/>.</summary>
    internal static object? GetInvocationResult(object feature) =>
        ((RecordingFunctionBindingsFeature)feature).values.GetValueOrDefault(INVOCATION_RESULT_PROPERTY);

    /// <inheritdoc/>
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        var name = targetMethod.Name;

        if (name.StartsWith(SETTER_PREFIX, StringComparison.Ordinal))
        {
            values[name[SETTER_PREFIX.Length..]] = args?[0];
            return null;
        }

        if (name.StartsWith(GETTER_PREFIX, StringComparison.Ordinal))
        {
            if (values.TryGetValue(name[GETTER_PREFIX.Length..], out var value))
            {
                return value;
            }

            var returnType = targetMethod.ReturnType;
            return returnType.IsValueType ? Activator.CreateInstance(returnType) : null;
        }

        throw new NotSupportedException($"{name} is not supported by {nameof(RecordingFunctionBindingsFeature)}.");
    }
}
