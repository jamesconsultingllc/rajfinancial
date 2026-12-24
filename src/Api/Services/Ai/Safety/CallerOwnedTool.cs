using System.Reflection;
using Microsoft.Extensions.AI;

namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// The supported way to build the <see cref="AIFunction"/> behind an
/// <see cref="EntityScopeRequirement.CallerOwned"/> tool.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="AIFunctionFactory"/> does not close object schemas by default, and
/// the registry refuses a caller-owned tool with an open one. This builder sets
/// <c>additionalProperties: false</c> on every object, and binds each
/// <see cref="VerifiedCaller"/> parameter to the verified caller while leaving it
/// out of the schema.
/// </para>
/// <para>
/// Use typed parameters. A dictionary, <see cref="object"/> or raw JSON parameter
/// has no closed schema, so the registry refuses it.
/// </para>
/// </remarks>
internal static class CallerOwnedTool
{
    private static readonly AIJsonSchemaCreateOptions ClosedSchemaOptions = new()
    {
        TransformOptions = new AIJsonSchemaTransformOptions { DisallowAdditionalProperties = true },
    };

    /// <summary>Builds a caller-owned tool from <paramref name="method"/>.</summary>
    /// <param name="method">
    /// The tool body. It must declare a <see cref="VerifiedCaller"/> parameter, or the
    /// registry refuses the tool. Declare an <see cref="IServiceProvider"/> parameter for request-scoped services.
    /// </param>
    /// <param name="name">Tool name; must equal the registered descriptor name.</param>
    /// <param name="description">Description shown to the model.</param>
    internal static AIFunction Create(Delegate method, string name, string? description = null)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return AIFunctionFactory.Create(method, new AIFunctionFactoryOptions
        {
            Name = name,
            Description = description,
            ConfigureParameterBinding = BindVerifiedCaller,
            JsonSchemaCreateOptions = ClosedSchemaOptions,
        });
    }

    private static AIFunctionFactoryOptions.ParameterBindingOptions BindVerifiedCaller(ParameterInfo parameter) =>
        parameter.ParameterType == typeof(VerifiedCaller)
            ? new AIFunctionFactoryOptions.ParameterBindingOptions
            {
                ExcludeFromSchema = true,
                BindParameter = static (_, arguments) => VerifiedCaller.Require(arguments),
            }
            : default;
}
