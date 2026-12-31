using Microsoft.AspNetCore.Mvc;
using UserApi.Dtos;
using UserApi.Services;

namespace UserApi.Controllers;

/// <summary>
/// CRUD endpoints for user management.
/// All routes are under /api/users and require the X-Api-Key header
/// (checked by ApiKeyAuthenticationMiddleware).
/// Invalid request bodies are rejected automatically with HTTP 400 before the action runs,
/// thanks to [ApiController] and the data annotations on the request DTOs.
/// </summary>
[ApiController]
[Route("api/users")]
[Produces("application/json")]
public class UsersController : ControllerBase
{
    private readonly IUserService _userService;

    public UsersController(IUserService userService)
    {
        _userService = userService;
    }

    /// <summary>GET /api/users - returns every user.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<UserResponse>), StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<UserResponse>> GetAll()
    {
        return Ok(_userService.GetAll());
    }

    /// <summary>GET /api/users/{id} - returns a single user.</summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(UserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public ActionResult<UserResponse> GetById(int id)
    {
        return Ok(_userService.GetById(id));
    }

    /// <summary>POST /api/users - creates a user.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(UserResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public ActionResult<UserResponse> Create([FromBody] UserCreateRequest request)
    {
        UserResponse created = _userService.Create(request);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    /// <summary>PUT /api/users/{id} - replaces the details of an existing user.</summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(UserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public ActionResult<UserResponse> Update(int id, [FromBody] UserUpdateRequest request)
    {
        return Ok(_userService.Update(id, request));
    }

    /// <summary>DELETE /api/users/{id} - deletes a user.</summary>
    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public IActionResult Delete(int id)
    {
        _userService.Delete(id);
        return NoContent();
    }
}
