using UserApi.Dtos;
using UserApi.Exceptions;
using UserApi.Models;
using UserApi.Repositories;
using UserApi.Security;

namespace UserApi.Services;

/// <summary>
/// Applies the business rules on top of the repository:
/// e-mail addresses are normalized and unique across users, full names are trimmed,
/// passwords are hashed before they are stored, and timestamps are kept in UTC.
/// </summary>
public class UserService : IUserService
{
    private readonly IUserRepository _repository;
    private readonly TimeProvider _timeProvider;

    // Serializes the "check e-mail uniqueness, then write" critical section so that two
    // concurrent requests cannot create two users with the same e-mail.
    private readonly object _writeLock = new();

    public UserService(IUserRepository repository, TimeProvider timeProvider)
    {
        _repository = repository;
        _timeProvider = timeProvider;
    }

    public IReadOnlyList<UserResponse> GetAll() => _repository.GetAll().Select(ToResponse).ToList();

    public UserResponse GetById(int id)
    {
        User user = _repository.GetById(id)
            ?? throw new NotFoundException($"User with id {id} was not found.");
        return ToResponse(user);
    }

    public UserResponse Create(UserCreateRequest request)
    {
        string email = NormalizeEmail(request.Email);

        lock (_writeLock)
        {
            if (_repository.GetByEmail(email) is not null)
            {
                throw new ConflictException($"A user with email '{email}' already exists.");
            }

            DateTime now = UtcNow();
            var user = new User
            {
                FullName = request.FullName.Trim(),
                Email = email,
                PasswordHash = PasswordHasher.Hash(request.Password),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            _repository.Add(user);
            return ToResponse(user);
        }
    }

    public UserResponse Update(int id, UserUpdateRequest request)
    {
        string email = NormalizeEmail(request.Email);

        lock (_writeLock)
        {
            User user = _repository.GetById(id)
                ?? throw new NotFoundException($"User with id {id} was not found.");

            User? ownerOfEmail = _repository.GetByEmail(email);
            if (ownerOfEmail is not null && ownerOfEmail.Id != id)
            {
                throw new ConflictException($"A user with email '{email}' already exists.");
            }

            user.FullName = request.FullName.Trim();
            user.Email = email;
            if (!string.IsNullOrEmpty(request.Password))
            {
                user.PasswordHash = PasswordHasher.Hash(request.Password);
            }

            user.UpdatedAtUtc = UtcNow();
            _repository.Update(user);
            return ToResponse(user);
        }
    }

    public void Delete(int id)
    {
        lock (_writeLock)
        {
            if (!_repository.Delete(id))
            {
                throw new NotFoundException($"User with id {id} was not found.");
            }
        }
    }

    private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    private static UserResponse ToResponse(User user) => new()
    {
        Id = user.Id,
        FullName = user.FullName,
        Email = user.Email,
        CreatedAtUtc = user.CreatedAtUtc,
        UpdatedAtUtc = user.UpdatedAtUtc
    };
}
