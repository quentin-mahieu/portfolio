using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SafeVault.Web.Models;
using SafeVault.Web.Services;

namespace SafeVault.Web.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly AuthService _auth;

    public AuthController(AuthService auth) => _auth = auth;

    [HttpPost("register")]
    [AllowAnonymous]
    public IActionResult Register([FromBody] RegisterRequest request)
    {
        var result = _auth.Register(request.Username, request.Email, request.Password);
        if (!result.Succeeded)
            return BadRequest(new { error = result.Error });

        return StatusCode(StatusCodes.Status201Created, new
        {
            id = result.User!.UserId,
            username = result.User.Username,
            role = result.User.Role,
        });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public IActionResult Login([FromBody] LoginRequest request)
    {
        var result = _auth.Login(request.Username, request.Password);
        if (!result.Succeeded)
            return Unauthorized(new { error = "Invalid username or password." });

        return Ok(new
        {
            token = result.Token,
            role = result.Role,
            expiresIn = result.ExpiresInSeconds,
        });
    }
}
