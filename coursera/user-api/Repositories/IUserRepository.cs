using UserApi.Models;

namespace UserApi.Repositories;

/// <summary>Storage abstraction for users.</summary>
public interface IUserRepository
{
    IReadOnlyList<User> GetAll();

    User? GetById(int id);

    /// <summary>Returns the user whose e-mail matches (case-insensitive), or null when none exists.</summary>
    User? GetByEmail(string email);

    /// <summary>Stores a new user and assigns its id.</summary>
    User Add(User user);

    /// <summary>Persists changes made to a user that is already stored.</summary>
    void Update(User user);

    /// <summary>Removes a user. Returns false when the id does not exist.</summary>
    bool Delete(int id);
}
