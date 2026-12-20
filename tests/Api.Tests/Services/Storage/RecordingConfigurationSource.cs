using Microsoft.Extensions.Configuration;
using System.Collections.Concurrent;

namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// In-memory configuration source that records every key looked up, so tests can prove a code
/// path never reads a setting (not merely that it ignores the value).
/// </summary>
internal sealed class RecordingConfigurationSource(Dictionary<string, string?> values) : IConfigurationSource
{
    private readonly ConcurrentQueue<string> keys = new();

    public IReadOnlyCollection<string> Keys => keys;

    public IConfigurationProvider Build(IConfigurationBuilder builder) => new RecordingProvider(values, keys);

    private sealed class RecordingProvider : ConfigurationProvider
    {
        private readonly ConcurrentQueue<string> keys;

        public RecordingProvider(Dictionary<string, string?> values, ConcurrentQueue<string> keys)
        {
            this.keys = keys;
            foreach (var (key, value) in values)
                Data[key] = value;
        }

        public override bool TryGet(string key, out string? value)
        {
            keys.Enqueue(key);
            return base.TryGet(key, out value);
        }
    }
}
