using Microsoft.EntityFrameworkCore;
using OrderFlow.Api.Data;
using OrderFlow.Api.Dtos;
using OrderFlow.Api.Models;

namespace OrderFlow.Api.Services;

public interface ICustomerService
{
    Task<PagedResult<CustomerDto>> GetCustomersAsync(string? search, int page, int pageSize, CancellationToken cancellationToken = default);

    Task<CustomerDto> GetAsync(int id, CancellationToken cancellationToken = default);

    Task<CustomerDto> CreateAsync(CustomerCreateRequest request, CurrentUserInfo caller, CancellationToken cancellationToken = default);

    Task<CustomerDto> UpdateAsync(int id, CustomerUpdateRequest request, CurrentUserInfo caller, CancellationToken cancellationToken = default);
}

public sealed class CustomerService : ICustomerService
{
    private const int MaxPageSize = 100;
    private readonly AppDbContext _db;
    private readonly TimeProvider _time;

    public CustomerService(AppDbContext db, TimeProvider time)
    {
        _db = db;
        _time = time;
    }

    public async Task<PagedResult<CustomerDto>> GetCustomersAsync(string? search, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var query = _db.Customers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(c => c.Name.Contains(term) || c.City != null && c.City.Contains(term));
        }

        var totalCount = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query
            .OrderBy(c => c.Name)
            .ThenBy(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new CustomerDto(c.Id, c.Name, c.ContactName, c.Phone, c.AddressLine, c.City, c.Country, c.IsActive, c.Orders.Count))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new PagedResult<CustomerDto>(items, page, pageSize, totalCount);
    }

    public async Task<CustomerDto> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var customer = await _db.Customers.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new CustomerDto(c.Id, c.Name, c.ContactName, c.Phone, c.AddressLine, c.City, c.Country, c.IsActive, c.Orders.Count))
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return customer ?? throw new NotFoundException("Customer", id);
    }

    public async Task<CustomerDto> CreateAsync(CustomerCreateRequest request, CurrentUserInfo caller, CancellationToken cancellationToken = default)
    {
        var customer = new Customer
        {
            Name = request.Name.Trim(),
            ContactName = request.ContactName.Trim(),
            Phone = request.Phone,
            AddressLine = request.AddressLine,
            City = request.City,
            Country = request.Country,
            IsActive = true,
            CreatedAtUtc = _time.GetUtcNow()
        };

        _db.Customers.Add(customer);
        _db.AuditLogs.Add(NewAudit("Customer", customer.Id.ToString(), "Created", caller.Username));
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new CustomerDto(customer.Id, customer.Name, customer.ContactName, customer.Phone, customer.AddressLine, customer.City, customer.Country, customer.IsActive, 0);
    }

    public async Task<CustomerDto> UpdateAsync(int id, CustomerUpdateRequest request, CurrentUserInfo caller, CancellationToken cancellationToken = default)
    {
        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == id, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Customer", id);

        customer.Name = request.Name.Trim();
        customer.ContactName = request.ContactName.Trim();
        customer.AddressLine = request.AddressLine;
        customer.City = request.City;
        customer.Country = request.Country;
        customer.IsActive = request.IsActive;

        _db.AuditLogs.Add(NewAudit("Customer", customer.Id.ToString(), "Updated", caller.Username));
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var orderCount = await _db.Orders.AsNoTracking().CountAsync(o => o.CustomerId == id, cancellationToken).ConfigureAwait(false);
        return new CustomerDto(customer.Id, customer.Name, customer.ContactName, customer.Phone, customer.AddressLine, customer.City, customer.Country, customer.IsActive, orderCount);
    }

    private AuditLog NewAudit(string entityType, string entityId, string action, string performedBy)
        => new()
        {
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            PerformedBy = performedBy,
            PerformedAtUtc = _time.GetUtcNow()
        };
}
