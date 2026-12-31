using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrderFlow.Api.Security;
using OrderFlow.Api.Services;

namespace OrderFlow.Api.Controllers;

/// <summary>
/// Administrative housekeeping endpoints called by the nightly maintenance workflow
/// (.github/workflows/nightly-maintenance.yml). Administrator role only; every call is logged
/// with the operator's username.
/// </summary>
[ApiController]
[Route("api/maintenance")]
[Authorize(Policy = "AdminOnly")]
[Produces("application/json")]
public sealed class MaintenanceController : ControllerBase
{
    private readonly IMaintenanceService _maintenanceService;
    private readonly ILogger<MaintenanceController> _logger;

    public MaintenanceController(IMaintenanceService maintenanceService, ILogger<MaintenanceController> logger)
    {
        _maintenanceService = maintenanceService;
        _logger = logger;
    }

    [HttpPost("purge-expired-refresh-tokens")]
    [ProducesResponseType(typeof(MaintenanceResultDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<MaintenanceResultDto>> PurgeExpiredRefreshTokens(CancellationToken cancellationToken)
    {
        var result = await _maintenanceService.PurgeExpiredTokensAsync(cancellationToken).ConfigureAwait(false);
        LogOperator(result.Operation);
        return Ok(result);
    }

    [HttpPost("purge-old-audit-logs")]
    [ProducesResponseType(typeof(MaintenanceResultDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<MaintenanceResultDto>> PurgeOldAuditLogs(CancellationToken cancellationToken)
    {
        var result = await _maintenanceService.PurgeOldAuditLogsAsync(cancellationToken).ConfigureAwait(false);
        LogOperator(result.Operation);
        return Ok(result);
    }

    [HttpPost("clear-cache")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ClearCache(CancellationToken cancellationToken)
    {
        await _maintenanceService.ClearCatalogCacheAsync(cancellationToken).ConfigureAwait(false);
        LogOperator("clear-cache");
        return NoContent();
    }

    private void LogOperator(string operation)
    {
        _logger.LogInformation("Maintenance operation {Operation} executed by {Operator}", operation, User.ToCurrentUser().Username);
    }
}
