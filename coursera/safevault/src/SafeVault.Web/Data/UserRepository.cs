using Microsoft.Data.Sqlite;
using SafeVault.Web.Models;

namespace SafeVault.Web.Data;

/// <summary>
/// All user data access. Every SQL statement is parameterized: user-supplied values
/// are bound as parameters and are never concatenated into the command text, so
/// payloads such as "' OR '1'='1" or "'; DROP TABLE Users; --" are treated as data.
/// </summary>
public sealed class UserRepository
{
    private const string SelectColumns =
        "SELECT UserID, Username, Email, PasswordHash, Role, CreatedAt FROM Users";

    private readonly Database _db;

    public UserRepository(Database db) => _db = db;

    public User? FindByUsername(string username)
    {
        using var connection = _db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"{SelectColumns} WHERE Username = @username LIMIT 1;";
        command.Parameters.AddWithValue("@username", username);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public User? FindByEmail(string email)
    {
        using var connection = _db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"{SelectColumns} WHERE Email = @email LIMIT 1;";
        command.Parameters.AddWithValue("@email", email);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public User? FindByLogin(string login)
    {
        using var connection = _db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"{SelectColumns} WHERE Username = @login OR Email = @login LIMIT 1;";
        command.Parameters.AddWithValue("@login", login);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public User? FindById(int userId)
    {
        using var connection = _db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"{SelectColumns} WHERE UserID = @id LIMIT 1;";
        command.Parameters.AddWithValue("@id", userId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public int Insert(string username, string email, string passwordHash, string role)
    {
        using var connection = _db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Users (Username, Email, PasswordHash, Role, CreatedAt)
            VALUES (@username, @email, @hash, @role, @createdAt);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@username", username);
        command.Parameters.AddWithValue("@email", email);
        command.Parameters.AddWithValue("@hash", passwordHash);
        command.Parameters.AddWithValue("@role", role);
        command.Parameters.AddWithValue("@createdAt", DateTime.UtcNow.ToString("O"));
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public IReadOnlyList<User> ListAll()
    {
        var users = new List<User>();
        using var connection = _db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"{SelectColumns} ORDER BY UserID;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            users.Add(Map(reader));
        return users;
    }

    public int Count()
    {
        using var connection = _db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Users;";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public bool UpdateRole(int userId, string role)
    {
        using var connection = _db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Users SET Role = @role WHERE UserID = @id;";
        command.Parameters.AddWithValue("@role", role);
        command.Parameters.AddWithValue("@id", userId);
        return command.ExecuteNonQuery() == 1;
    }

    private static User Map(SqliteDataReader reader) => new()
    {
        UserId = reader.GetInt32(0),
        Username = reader.GetString(1),
        Email = reader.GetString(2),
        PasswordHash = reader.GetString(3),
        Role = reader.GetString(4),
        CreatedAt = reader.GetString(5),
    };
}
