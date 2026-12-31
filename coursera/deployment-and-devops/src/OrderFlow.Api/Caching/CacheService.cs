using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OrderFlow.Api.Options;

namespace OrderFlow.Api.Caching;

public interface ICacheService
{
    Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default) where T : class;

    Task SetAsync<T>(string key, T value, TimeSpan timeToLive, CancellationToken cancellationToken = default) where T : class;

    Task RemoveAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Read-through helper with single-flight protection: only one caller recomputes a missing key.</summary>
    Task<T> GetOrCreateAsync<T>(string key, TimeSpan timeToLive, Func<CancellationToken, Task<T>> factory, CancellationToken cancellationToken = default) where T : class;
}

public abstract class CacheServiceBase : ICacheService
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);

    public async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default) where T : class
    {
        var payload = await GetRawAsync(key, cancellationToken).ConfigureAwait(false);
        return payload is null ? null : JsonSerializer.Deserialize<T>(payload, SerializerOptions);
    }

    public Task SetAsync<T>(string key, T value, TimeSpan timeToLive, CancellationToken cancellationToken = default) where T : class
    {
        var payload = JsonSerializer.Serialize(value, SerializerOptions);
        return SetRawAsync(key, payload, timeToLive, cancellationToken);
    }

    public Task RemoveAsync(string key, CancellationToken cancellationToken = default) => RemoveRawAsync(key, cancellationToken);

    public async Task<T> GetOrCreateAsync<T>(string key, TimeSpan timeToLive, Func<CancellationToken, Task<T>> factory, CancellationToken cancellationToken = default) where T : class
    {
        var cached = await GetAsync<T>(key, cancellationToken).ConfigureAwait(false);
        if (cached is not null)
        {
            return cached;
        }

        var gate = _locks.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Double check: another caller may have populated the key while this one waited.
            cached = await GetAsync<T>(key, cancellationToken).ConfigureAwait(false);
            if (cached is not null)
            {
                return cached;
            }

            var created = await factory(cancellationToken).ConfigureAwait(false);
            if (created is not null)
            {
                await SetAsync(key, created, timeToLive, cancellationToken).ConfigureAwait(false);
            }

            return created;
        }
        finally
        {
            gate.Release();
        }
    }

    protected abstract Task<string?> GetRawAsync(string key, CancellationToken cancellationToken);

    protected abstract Task SetRawAsync(string key, string payload, TimeSpan timeToLive, CancellationToken cancellationToken);

    protected abstract Task RemoveRawAsync(string key, CancellationToken cancellationToken);
}

/// <summary>Per-process cache used for single-instance deployments and local development.</summary>
public sealed class MemoryCacheService : CacheServiceBase
{
    private readonly IMemoryCache _memoryCache;

    public MemoryCacheService(IMemoryCache memoryCache)
    {
        _memoryCache = memoryCache;
    }

    protected override Task<string?> GetRawAsync(string key, CancellationToken cancellationToken)
        => Task.FromResult(_memoryCache.TryGetValue(key, out string? payload) ? payload : null);

    protected override Task SetRawAsync(string key, string payload, TimeSpan timeToLive, CancellationToken cancellationToken)
    {
        _memoryCache.Set(key, payload, timeToLive);
        return Task.CompletedTask;
    }

    protected override Task RemoveRawAsync(string key, CancellationToken cancellationToken)
    {
        _memoryCache.Remove(key);
        return Task.CompletedTask;
    }
}

/// <summary>Shared cache used when the API runs on several instances behind the App Service load balancer.</summary>
public sealed class RedisCacheService : CacheServiceBase
{
    private readonly IDistributedCache _distributedCache;
    private readonly string _instanceName;

    public RedisCacheService(IDistributedCache distributedCache, IOptions<CacheOptions> options)
    {
        _distributedCache = distributedCache;
        _instanceName = options.Value.InstanceName;
    }

    protected override async Task<string?> GetRawAsync(string key, CancellationToken cancellationToken)
        => await _distributedCache.GetStringAsync(Prefixed(key), cancellationToken).ConfigureAwait(false);

    protected override async Task SetRawAsync(string key, string payload, TimeSpan timeToLive, CancellationToken cancellationToken)
    {
        var entryOptions = new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = timeToLive };
        await _distributedCache.SetStringAsync(Prefixed(key), payload, entryOptions, cancellationToken).ConfigureAwait(false);
    }

    protected override async Task RemoveRawAsync(string key, CancellationToken cancellationToken)
        => await _distributedCache.RemoveAsync(Prefixed(key), cancellationToken).ConfigureAwait(false);

    private string Prefixed(string key) => _instanceName + key;
}
