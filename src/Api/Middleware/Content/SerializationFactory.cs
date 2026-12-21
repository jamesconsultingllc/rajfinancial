using System.Text.Json;
using System.Text.Json.Serialization;
using MemoryPack;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RajFinancial.Api.Configuration;

namespace RajFinancial.Api.Middleware.Content;

/// <summary>
/// Implementation of serialization factory supporting JSON and MemoryPack.
/// </summary>
/// <remarks>
/// <para>
/// <b>Strategy:</b>
/// <list type="bullet">
///   <item>Development: JSON by default, for easy debugging in browser/Postman. A developer can opt
///   in to MemoryPack with <c>Serialization:PreferMemoryPackInDevelopment=true</c>; it then applies
///   only to requests whose <c>Accept</c> header contains <c>application/x-memorypack</c> and not
///   <c>application/json</c>. The opt-in is ignored unless <c>AZURE_FUNCTIONS_ENVIRONMENT</c> is
///   explicitly <c>Development</c> and the host is not Azure App Service.</item>
///   <item>Production: MemoryPack by default for performance, JSON if explicitly requested</item>
/// </list>
/// </para>
/// <para>
/// <b>Performance Benefits of MemoryPack:</b>
/// <list type="bullet">
///   <item>7-8x faster serialization than System.Text.Json</item>
///   <item>60% smaller payload sizes</item>
///   <item>Near-zero memory allocation</item>
/// </list>
/// </para>
/// </remarks>
public partial class SerializationFactory(
    IConfiguration configuration,
    ILogger<SerializationFactory> logger)
    : ISerializationFactory
{
    public const string JsonContentType = "application/json";
    public const string MemoryPackContentType = "application/x-memorypack";

    private readonly JsonSerializerOptions jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>
    /// Whether to use MemoryPack in production (configurable).
    /// </summary>
    private bool UseMemoryPackInProduction =>
        configuration.GetValue(ConfigurationKeys.SerializationUseMemoryPackInProduction, true);

    /// <summary>
    /// Development-only opt-in to honor an explicit MemoryPack <c>Accept</c> header. Off by default.
    /// </summary>
    private bool PreferMemoryPackInDevelopment =>
        configuration.GetValue(ConfigurationKeys.SerializationPreferMemoryPackInDevelopment, false);

    /// <summary>
    /// Configured environment name, or null when <c>AZURE_FUNCTIONS_ENVIRONMENT</c> is unset.
    /// </summary>
    private string? ConfiguredEnvironment =>
        configuration.GetValue<string>(ConfigurationKeys.AzureFunctionsEnvironment);

    /// <summary>
    /// Current environment name. An unset value is treated as Development (tracked in AB#1228).
    /// </summary>
    private string Environment => ConfiguredEnvironment ?? Environments.Development;

    /// <summary>
    /// The Development MemoryPack opt-in fails closed: it applies only when the environment is
    /// explicitly Development (not the unset fallback) and the host is not Azure App Service,
    /// so a stray setting on a deployed app can never change its responses.
    /// </summary>
    private bool DevelopmentMemoryPackOptInAllowed =>
        PreferMemoryPackInDevelopment
        && string.Equals(ConfiguredEnvironment, Environments.Development, StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrEmpty(configuration[EnvironmentVariableNames.WebsiteSiteName]);

    /// <inheritdoc />
    public string GetPreferredContentType(string? acceptHeader)
    {
        var (acceptsJson, acceptsMemoryPack) = ParseAccept(acceptHeader);

        // In development, prefer JSON for debugging unless the developer opted in and the
        // client asked for MemoryPack alone.
        if (Environment.Equals(Environments.Development, StringComparison.OrdinalIgnoreCase))
        {
            if (acceptsMemoryPack && !acceptsJson && DevelopmentMemoryPackOptInAllowed)
            {
                LogDevelopmentMemoryPackSelected();
                return MemoryPackContentType;
            }

            LogDevelopmentJsonSelected();
            return JsonContentType;
        }

        // In production, check configuration and Accept header
        if (!UseMemoryPackInProduction)
        {
            return JsonContentType;
        }

        // Client only wants JSON
        if (acceptsJson && !acceptsMemoryPack)
        {
            return JsonContentType;
        }

        // Default to MemoryPack in production, including when the client asks for it explicitly
        return MemoryPackContentType;
    }

    private static (bool AcceptsJson, bool AcceptsMemoryPack) ParseAccept(string? acceptHeader) =>
        string.IsNullOrEmpty(acceptHeader)
            ? (false, false)
            : (acceptHeader.Contains(JsonContentType, StringComparison.OrdinalIgnoreCase),
               acceptHeader.Contains(MemoryPackContentType, StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc />
    public async Task<byte[]> SerializeAsync<T>(T value, string contentType, CancellationToken cancellationToken = default)
    {
        if (value is null)
        {
            return [];
        }

        using var stream = new MemoryStream();

        if (contentType.Equals(MemoryPackContentType, StringComparison.OrdinalIgnoreCase))
        {
            LogSerializeMemoryPack(typeof(T).Name);
            await MemoryPackSerializer.SerializeAsync(stream, value, cancellationToken: cancellationToken);
        }
        else
        {
            LogSerializeJson(typeof(T).Name);
            await JsonSerializer.SerializeAsync(stream, value, jsonOptions, cancellationToken);
        }

        return stream.ToArray();
    }

    /// <inheritdoc />
    public async Task<T?> DeserializeAsync<T>(byte[] data, string contentType, CancellationToken cancellationToken = default)
    {
        if (data.Length == 0)
        {
            return default;
        }

        using var stream = new MemoryStream(data);

        if (contentType.Equals(MemoryPackContentType, StringComparison.OrdinalIgnoreCase))
        {
            LogDeserializeMemoryPack(typeof(T).Name);
            return await MemoryPackSerializer.DeserializeAsync<T>(stream, cancellationToken: cancellationToken);
        }

        LogDeserializeJson(typeof(T).Name);
        return await JsonSerializer.DeserializeAsync<T>(stream, jsonOptions, cancellationToken);
    }

    [LoggerMessage(EventId = 5101, Level = LogLevel.Debug,
        Message = "Development environment: using JSON serialization")]
    private partial void LogDevelopmentJsonSelected();

    [LoggerMessage(EventId = 5102, Level = LogLevel.Debug,
        Message = "Serializing {TypeName} with MemoryPack")]
    private partial void LogSerializeMemoryPack(string typeName);

    [LoggerMessage(EventId = 5103, Level = LogLevel.Debug,
        Message = "Serializing {TypeName} with JSON")]
    private partial void LogSerializeJson(string typeName);

    [LoggerMessage(EventId = 5104, Level = LogLevel.Debug,
        Message = "Deserializing {TypeName} with MemoryPack")]
    private partial void LogDeserializeMemoryPack(string typeName);

    [LoggerMessage(EventId = 5105, Level = LogLevel.Debug,
        Message = "Deserializing {TypeName} with JSON")]
    private partial void LogDeserializeJson(string typeName);

    [LoggerMessage(EventId = 5106, Level = LogLevel.Debug,
        Message = "Development environment: MemoryPack opt-in enabled and requested, using MemoryPack serialization")]
    private partial void LogDevelopmentMemoryPackSelected();
}