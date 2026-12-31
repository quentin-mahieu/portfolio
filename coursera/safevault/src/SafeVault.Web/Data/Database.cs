using Microsoft.Data.Sqlite;

namespace SafeVault.Web.Data;

/// <summary>
/// Opens SQLite connections and creates the schema on startup.
/// Schema matches the Activity 1 baseline (Users table) and adds the password hash,
/// role and vault record columns needed by Activities 2 and 3.
/// </summary>
public sealed class Database
{
    private readonly string _connectionString;

    public Database(IConfiguration configuration)
    {
        var path = configuration["Database:Path"];
        if (string.IsNullOrWhiteSpace(path))
            path = Environment.GetEnvironmentVariable("SAFEVAULT_DB_PATH");
        if (string.IsNullOrWhiteSpace(path))
            path = "safevault.db";

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
        }.ToString();

        Initialize();
    }

    public SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    private void Initialize()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Users (
                UserID       INTEGER PRIMARY KEY AUTOINCREMENT,
                Username     TEXT NOT NULL UNIQUE COLLATE NOCASE,
                Email        TEXT NOT NULL UNIQUE COLLATE NOCASE,
                PasswordHash TEXT NOT NULL,
                Role         TEXT NOT NULL DEFAULT 'User' CHECK (Role IN ('User', 'Admin')),
                CreatedAt    TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS VaultRecords (
                RecordID  INTEGER PRIMARY KEY AUTOINCREMENT,
                OwnerID   INTEGER NOT NULL REFERENCES Users(UserID) ON DELETE CASCADE,
                Title     TEXT NOT NULL,
                Content   TEXT NOT NULL,
                CreatedAt TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_VaultRecords_OwnerID ON VaultRecords(OwnerID);
            """;
        command.ExecuteNonQuery();
    }
}
