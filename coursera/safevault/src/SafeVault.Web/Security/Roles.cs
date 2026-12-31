namespace SafeVault.Web.Security;

/// <summary>Role names stored in the Roles column and emitted as JWT role claims.</summary>
public static class Roles
{
    public const string Admin = "Admin";
    public const string User = "User";

    public static readonly string[] All = { Admin, User };

    /// <summary>Returns true when <paramref name="role"/> is the role required by a protected operation.</summary>
    public static bool IsInRole(string? role, string requiredRole) =>
        !string.IsNullOrWhiteSpace(role)
        && string.Equals(role, requiredRole, StringComparison.Ordinal);

    public static bool CanAccessAdminDashboard(string? role) => IsInRole(role, Admin);

    public static bool CanChangeRoles(string? role) => IsInRole(role, Admin);

    /// <summary>Object-level check: a record may only be read by its owner or by an administrator.</summary>
    public static bool CanReadRecord(string? role, int callerUserId, int recordOwnerId) =>
        IsInRole(role, Admin) || (role == User && callerUserId == recordOwnerId);
}
