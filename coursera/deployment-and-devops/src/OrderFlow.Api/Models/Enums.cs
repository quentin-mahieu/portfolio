namespace OrderFlow.Api.Models;

/// <summary>Application roles used by the JWT role claim and the authorization policies.</summary>
public enum UserRole
{
    Customer = 1,
    Manager = 2,
    Administrator = 3
}

/// <summary>
/// Order lifecycle. Allowed transitions are enforced by <see cref="Services.OrderService"/>:
/// Draft -> Submitted -> Approved -> Shipped -> Delivered, and Draft/Submitted/Approved -> Cancelled.
/// </summary>
public enum OrderStatus
{
    Draft = 0,
    Submitted = 1,
    Approved = 2,
    Shipped = 3,
    Delivered = 4,
    Cancelled = 5
}
