using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrderFlow.Api.Dtos;
using OrderFlow.Api.Security;
using OrderFlow.Api.Services;

namespace OrderFlow.Api.Controllers;

/// <summary>Account administration. Reserved to the Administrator role.</summary>
[ApiController]
[Route("api/users")]
[Authorize(Policy = "AdminOnly")]
[Produces("application/json")]
public sealed class UsersController : ControllerBase
{
    private readonly IUserService _userService;

    public UsersController(IUserService userService)
    {
        _userService = userService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<UserDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<UserDto>>> GetUsers(CancellationToken cancellationToken)
    {
        var users = await _userService.ListAsync(cancellationToken).ConfigureAwait(false);
        return Ok(users);
    }

    [HttpPost]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UserDto>> Create([FromBody] UserCreateRequest request, CancellationToken cancellationToken)
    {
        var user = User.ToCurrentUser();
        var created = await _userService.CreateAsync(request, new CurrentUserInfo(user.UserId, user.Username), cancellationToken).ConfigureAwait(false);
        return Created($"/api/users/{created.Id}", created);
    }
}
