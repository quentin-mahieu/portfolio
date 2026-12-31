using System.Globalization;
using System.Security.Claims;
using OrderFlow.Api.Models;
using OrderFlow.Api.Services;

namespace OrderFlow.Api.Security;

/// <summary>Authenticated caller reconstructed from the validated JWT claims.</summary>
public sealed record CurrentUser(int UserId, string Username, UserRole Role, int? CustomerId)
{
    public bool IsStaff => Role is UserRole.Manager or UserRole.Administrator;

    public bool IsAdministrator => Role == UserRole.Administrator;

    /// <summary>Role-based rule combined with the ownership check for Customer accounts.</summary>
    public bool CanAccessCustomer(int customerId) => IsStaff || (Role == UserRole.Customer && CustomerId == customerId);
}

public static class ClaimsPrincipalExtensions
{
    public static CurrentUser ToCurrentUser(this ClaimsPrincipal principal)
    {
        var subject = principal.FindFirstValue("sub") ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(subject, NumberStyles.Integer, CultureInfo.InvariantCulture, out var userId))
        {
            throw new UnauthorizedException("The access token does not contain a valid subject.");
        }

        var username = principal.FindFirstValue("username") ?? principal.FindFirstValue(ClaimTypes.Name) ?? "unknown";
        var roleValue = principal.FindFirstValue("role") ?? principal.FindFirstValue(ClaimTypes.Role) ?? nameof(UserRole.Customer);
        var role = Enum.TryParse<UserRole>(roleValue, ignoreCase: true, out var parsed) ? parsed : UserRole.Customer;

        var customerClaim = principal.FindFirstValue("customerId");
        int? customerId = int.TryParse(customerClaim, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cid) ? cid : null;

        return new CurrentUser(userId, username, role, customerId);
    }
}
