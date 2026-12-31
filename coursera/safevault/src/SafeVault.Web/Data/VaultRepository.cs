using Microsoft.Data.Sqlite;
using SafeVault.Web.Models;

namespace SafeVault.Web.Data;

/// <summary>
/// Data access for sensitive vault records. Every statement is parameterized and
/// every lookup is scoped by OwnerID (object-level authorization against IDOR).
/// </summary>
public sealed class VaultRepository
{
    private const string SelectColumns =
        "SELECT RecordID, OwnerID, Title, Content, CreatedAt FROM VaultRecords";

    private readonly Database _db;

    public VaultRepository(Database db) => _db = db;

    public IReadOnlyList<VaultRecord> ListForOwner(int ownerId)
    {
        var records = new List<VaultRecord>();
        using var connection = _db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"{SelectColumns} WHERE OwnerID = @ownerId ORDER BY RecordID DESC;";
        command.Parameters.AddWithValue("@ownerId", ownerId);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            records.Add(Map(reader));
        return records;
    }

    public VaultRecord? FindForOwner(int recordId, int ownerId)
    {
        using var connection = _db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"{SelectColumns} WHERE RecordID = @recordId AND OwnerID = @ownerId LIMIT 1;";
        command.Parameters.AddWithValue("@recordId", recordId);
        command.Parameters.AddWithValue("@ownerId", ownerId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public int Insert(int ownerId, string title, string content)
    {
        using var connection = _db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO VaultRecords (OwnerID, Title, Content, CreatedAt)
            VALUES (@ownerId, @title, @content, @createdAt);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("@ownerId", ownerId);
        command.Parameters.AddWithValue("@title", title);
        command.Parameters.AddWithValue("@content", content);
        command.Parameters.AddWithValue("@createdAt", DateTime.UtcNow.ToString("O"));
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public IReadOnlyList<VaultRecord> SearchForOwner(int ownerId, string term)
    {
        // The search term is bound as a parameter. LIKE wildcards inside it are
        // escaped so that a term such as "%" cannot match every record.
        var escaped = term
            .Replace("!", "!!")
            .Replace("%", "!%")
            .Replace("_", "!_");

        var records = new List<VaultRecord>();
        using var connection = _db.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            {SelectColumns}
            WHERE OwnerID = @ownerId
              AND (Title LIKE @pattern ESCAPE '!' OR Content LIKE @pattern ESCAPE '!')
            ORDER BY RecordID DESC;
            """;
        command.Parameters.AddWithValue("@ownerId", ownerId);
        command.Parameters.AddWithValue("@pattern", $"%{escaped}%");
        using var reader = command.ExecuteReader();
        while (reader.Read())
            records.Add(Map(reader));
        return records;
    }

    private static VaultRecord Map(SqliteDataReader reader) => new()
    {
        RecordId = reader.GetInt32(0),
        OwnerId = reader.GetInt32(1),
        Title = reader.GetString(2),
        Content = reader.GetString(3),
        CreatedAt = reader.GetString(4),
    };
}
