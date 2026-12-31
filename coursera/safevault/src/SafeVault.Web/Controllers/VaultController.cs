using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafeVault.Web.Data;
using SafeVault.Web.Models;
using SafeVault.Web.Security;

namespace SafeVault.Web.Controllers;

/// <summary>
/// Vault records of the authenticated user. [Authorize] without roles rejects
/// anonymous callers (401); every query is additionally scoped to the caller's
/// user id so one user can never read another user's records (IDOR protection).
/// </summary>
[ApiController]
[Route("api/vault")]
[Authorize]
public sealed class VaultController : ControllerBase
{
    private readonly VaultRepository _vault;

    public VaultController(VaultRepository vault) => _vault = vault;

    private int CurrentUserId =>
        int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0", System.Globalization.CultureInfo.InvariantCulture);

    [HttpGet]
    public IActionResult List()
    {
        var records = _vault.ListForOwner(CurrentUserId)
            .Select(ToDto);
        return Ok(records);
    }

    [HttpGet("{id:int}")]
    public IActionResult Get(int id)
    {
        var record = _vault.FindForOwner(id, CurrentUserId);
        return record is null ? NotFound() : Ok(ToDto(record));
    }

    [HttpPost]
    public IActionResult Create([FromBody] CreateVaultRecordRequest request)
    {
        var rawTitle = request.Title?.Trim() ?? string.Empty;
        var rawContent = request.Content?.Trim() ?? string.Empty;

        if (rawTitle.Length == 0 || rawTitle.Length > InputValidator.MaxTitleLength)
            return BadRequest(new { error = $"Title must be between 1 and {InputValidator.MaxTitleLength} characters." });
        if (rawContent.Length == 0 || rawContent.Length > InputValidator.MaxContentLength)
            return BadRequest(new { error = $"Content must be between 1 and {InputValidator.MaxContentLength} characters." });

        // Sanitized before storage; the stored text is still HTML-encoded on output.
        var title = InputValidator.SanitizeFreeText(rawTitle);
        var content = InputValidator.SanitizeFreeText(rawContent);
        if (title.Length == 0 || content.Length == 0)
            return BadRequest(new { error = "Title and content must contain text after sanitization." });

        var id = _vault.Insert(CurrentUserId, title, content);
        var created = _vault.FindForOwner(id, CurrentUserId);
        return Created($"/api/vault/{id}", created is null ? null : ToDto(created));
    }

    [HttpGet("search")]
    public IActionResult Search([FromQuery] string? q)
    {
        var term = (q ?? string.Empty).Trim();
        if (term.Length == 0 || term.Length > 100)
            return BadRequest(new { error = "Search term must be between 1 and 100 characters." });

        var records = _vault.SearchForOwner(CurrentUserId, term)
            .Select(ToDto);
        return Ok(records);
    }

    /// <summary>
    /// Renders a record as HTML. Title and content were sanitized on input and are
    /// HTML-encoded here again before being written into the document, so stored
    /// markup such as &lt;script&gt; can never execute in a browser.
    /// </summary>
    [HttpGet("{id:int}/preview")]
    [Produces("text/html")]
    public IActionResult Preview(int id)
    {
        var record = _vault.FindForOwner(id, CurrentUserId);
        if (record is null)
            return NotFound();

        var title = InputValidator.EncodeForHtml(record.Title);
        var content = InputValidator.EncodeForHtml(record.Content).Replace("\n", "<br>");
        var html = $"<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>{title}</title></head>" +
                   $"<body><h1>{title}</h1><div class=\"record-content\">{content}</div></body></html>";
        return Content(html, "text/html; charset=utf-8");
    }

    private static object ToDto(VaultRecord r) => new
    {
        id = r.RecordId,
        title = r.Title,
        content = r.Content,
        createdAt = r.CreatedAt,
    };
}
