using UserApi.Dtos;

namespace UserApi.Services;

/// <summary>Business rules for managing users.</summary>
public interface IUserService
{
    IReadOnlyList<UserResponse> GetAll();

    /// <summary>Throws <see cref="UserApi.Exceptions.NotFoundException"/> when the user does not exist.</summary>
    UserResponse GetById(int id);

    /// <summary>Throws <see cref="UserApi.Exceptions.ConflictException"/> when the e-mail is already used.</summary>
    UserResponse Create(UserCreateRequest request);

    /// <summary>
    /// Throws <see cref="UserApi.Exceptions.NotFoundException"/> when the user does not exist and
    /// <see cref="UserApi.Exceptions.ConflictException"/> when the e-mail belongs to another user.
    /// </summary>
    UserResponse Update(int id, UserUpdateRequest request);

    /// <summary>Throws <see cref="UserApi.Exceptions.NotFoundException"/> when the user does not exist.</summary>
    void Delete(int id);
}
