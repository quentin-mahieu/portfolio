using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OrderFlow.Api.Data;
using OrderFlow.Api.Dtos;
using OrderFlow.Api.Models;

namespace OrderFlow.Api.Services;

public interface IUserService
{
    Task<IReadOnlyList<UserDto>> ListAsync(CancellationToken cancellationToken = default);

    Task<UserDto> CreateAsync(UserCreateRequest request, CurrentUserInfo caller, CancellationToken cancellationToken = default);
}

/// <summary>Administrator-only account provisioning. Passwords are hashed before they touch the database.</summary>
public sealed class UserService : IUserService
{
    private readonly AppDbContext _db;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly TimeProvider _time;
    private readonly ILogger<UserService> _logger;

    public UserService(AppDbContext db, IPasswordHasher<User> passwordHasher, TimeProvider time, ILogger<UserService> logger)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _time = time;
        _logger = logger;
    }

    public async Task<IReadOnlyList<UserDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        return await _db.Users.AsNoTracking()
            .OrderBy(u => u.Username)
            .Select(u => new UserDto(u.Id, u.Username, u.Role, u.CustomerId, u.IsActive, u.CreatedAtUtc))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<UserDto> CreateAsync(UserCreateRequest request, CurrentUserInfo caller, CancellationToken cancellationToken = default)
    {
        var username = request.Username.Trim().ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Username == username, cancellationToken).ConfigureAwait(false))
        {
            throw new ConflictException($"Username '{username}' is already taken.", "username_taken");
        }

        int? customerId = null;
        if (request.Role == UserRole.Customer)
        {
            var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == request.CustomerId, cancellationToken).ConfigureAwait(false)
                ?? throw new NotFoundException("Customer", request.CustomerId ?? 0);
            if (!customer.IsActive)
            {
                throw new BusinessRuleException("A Customer account cannot be linked to an inactive customer.");
            }

            customerId = customer.Id;
        }

        var user = new User
        {
            Username = username,
            Role = request.Role,
            CustomerId = customerId,
            IsActive = true,
            CreatedAtUtc = _time.GetUtcNow()
        };
        user.PasswordHash = _passwordHasher.HashPassword(user, request.Password);

        _db.Users.Add(user);
        _db.AuditLogs.Add(new AuditLog
        {
            EntityType = "User",
            EntityId = username,
            Action = "Created",
            PerformedBy = caller.Username,
            Details = $"Role={user.Role}",
            PerformedAtUtc = _time.GetUtcNow()
        });
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("User {Username} with role {Role} created by {Administrator}", user.Username, user.Role, caller.Username);
        return new UserDto(user.Id, user.Username, user.Role, user.CustomerId, user.IsActive, user.CreatedAtUtc);
    }
}
