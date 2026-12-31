using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OrderFlow.Api.Caching;
using OrderFlow.Api.Data;
using OrderFlow.Api.Options;

namespace OrderFlow.Api.Services;

public sealed record MaintenanceResultDto(string Operation, int AffectedRows, DateTimeOffset ExecutedAtUtc);

public interface IMaintenanceService
{
    Task<MaintenanceResultDto> PurgeExpiredTokensAsync(CancellationToken cancellationToken = default);

    Task<MaintenanceResultDto> PurgeOldAuditLogsAsync(CancellationToken cancellationToken = default);

    Task ClearCatalogCacheAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Housekeeping operations invoked by the nightly maintenance workflow (scripts/maintenance/*.sh).
/// They use set-based DELETE statements so the table is never loaded into memory.
/// </summary>
public sealed class MaintenanceService : IMaintenanceService
{
    private readonly AppDbContext _db;
    private readonly ICatalogCache _catalogCache;
    private readonly ICacheService _cache;
    private readonly MaintenanceOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<MaintenanceService> _logger;

    public MaintenanceService(
        AppDbContext db,
        ICatalogCache catalogCache,
        ICacheService cache,
        IOptions<MaintenanceOptions> options,
        TimeProvider time,
        ILogger<MaintenanceService> logger)
    {
        _db = db;
        _catalogCache = catalogCache;
        _cache = cache;
        _options = options.Value;
        _time = time;
        _logger = logger;
    }

    public async Task<MaintenanceResultDto> PurgeExpiredTokensAsync(CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow();
        var cutoff = now.AddDays(-_options.RefreshTokenRetentionDays);

        // Keep a short grace window after expiry/revocation so security investigations can still read the trail.
        var deleted = await _db.RefreshTokens
            .Where(t => t.ExpiresAtUtc < cutoff || (t.RevokedAtUtc != null && t.RevokedAtUtc < cutoff))
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

        _logger.LogInformation("Purged {Count} stale refresh token(s) older than {Cutoff}", deleted, cutoff);
        return new MaintenanceResultDto("purge-expired-refresh-tokens", deleted, now);
    }

    public async Task<MaintenanceResultDto> PurgeOldAuditLogsAsync(CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow();
        var cutoff = now.AddDays(-_options.AuditLogRetentionDays);

        var deleted = await _db.AuditLogs
            .Where(a => a.PerformedAtUtc < cutoff)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

        _logger.LogInformation("Purged {Count} audit log row(s) older than {Cutoff}", deleted, cutoff);
        return new MaintenanceResultDto("purge-old-audit-logs", deleted, now);
    }

    public async Task ClearCatalogCacheAsync(CancellationToken cancellationToken = default)
    {
        await _catalogCache.InvalidateAsync(null, cancellationToken).ConfigureAwait(false);
        await _cache.RemoveAsync(CacheKeys.OrderStats, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Catalogue and statistics cache entries invalidated");
    }
}
