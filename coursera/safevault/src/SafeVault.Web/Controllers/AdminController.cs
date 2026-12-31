using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafeVault.Web.Data;
using SafeVault.Web.Models;
using SafeVault.Web.Security;

namespace SafeVault.Web.Controllers;

/// <summary>
/// Administrative endpoints. [Authorize(Roles = Roles.Admin)] makes ASP.NET Core
/// reject anonymous callers (401) and authenticated callers without the Admin role
/// claim (403) before any action code runs.
/// </summary>
[ApiController]
[Route("api/admin")]
[Authorize(Roles = Roles.Admin)]
public sealed class AdminController : ControllerBase
{
    private readonly UserRepository _users;

    public AdminController(UserRepository users) => _users = users;

    [HttpGet("dashboard")]
    public IActionResult Dashboard()
    {
        var users = _users.ListAll()
            .Select(u => new { u.UserId, u.Username, u.Role, u.CreatedAt });
        return Ok(new { message = "Admin dashboard", users });
    }

    [HttpPut("users/{id:int}/role")]
    public IActionResult ChangeRole(int id, [FromBody] ChangeRoleRequest request)
    {
        if (request.Role is not (Roles.Admin or Roles.User))
            return BadRequest(new { error = "Role must be 'Admin' or 'User'." });

        if (!_users.UpdateRole(id, request.Role))
            return NotFound(new { error = "User not found." });

        return NoContent();
    }
}
