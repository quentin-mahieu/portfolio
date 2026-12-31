using System.Collections.Concurrent;
using UserApi.Models;

namespace UserApi.Repositories;

/// <summary>
/// Thread-safe in-memory user store. Data lives for the lifetime of the process
/// (it is reset when the API restarts), which keeps the project self-contained:
/// no database server is required to run or review it.
/// </summary>
public class InMemoryUserRepository : IUserRepository
{
    private readonly ConcurrentDictionary<int, User> _users = new();
    private int _lastId;

    public IReadOnlyList<User> GetAll() => _users.Values.OrderBy(u => u.Id).ToList();

    public User? GetById(int id) => _users.TryGetValue(id, out User? user) ? user : null;

    public User? GetByEmail(string email) =>
        _users.Values.FirstOrDefault(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase));

    public User Add(User user)
    {
        user.Id = Interlocked.Increment(ref _lastId);
        _users[user.Id] = user;
        return user;
    }

    public void Update(User user)
    {
        // The instance was obtained through GetById/GetByEmail, so mutating it is enough:
        // the dictionary holds a reference to the same object. Re-assigning also covers
        // a future store that returns copies instead of references.
        _users[user.Id] = user;
    }

    public bool Delete(int id) => _users.TryRemove(id, out _);
}
