using FluentValidation;
using OrderFlow.Api.Dtos;
using OrderFlow.Api.Models;

namespace OrderFlow.Api.Validation;

public class ProductCreateRequestValidator : AbstractValidator<ProductCreateRequest>
{
    public ProductCreateRequestValidator()
    {
        RuleFor(x => x.Sku)
            .NotEmpty()
            .Matches("^[A-Z0-9][A-Z0-9\\-]{2,31}$").WithMessage("SKU must be 3-32 characters: upper-case letters, digits or hyphens.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Category).NotEmpty().MaximumLength(80);
        RuleFor(x => x.UnitPrice).GreaterThan(0).LessThanOrEqualTo(1_000_000);
        RuleFor(x => x.UnitsInStock).GreaterThanOrEqualTo(0);
        RuleFor(x => x.ReorderLevel).GreaterThanOrEqualTo(0);
    }
}

public class ProductUpdateRequestValidator : AbstractValidator<ProductUpdateRequest>
{
    public ProductUpdateRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Category).NotEmpty().MaximumLength(80);
        RuleFor(x => x.UnitPrice).GreaterThan(0).LessThanOrEqualTo(1_000_000);
        RuleFor(x => x.ReorderLevel).GreaterThanOrEqualTo(0);
    }
}

public class OrderItemRequestValidator : AbstractValidator<OrderItemRequest>
{
    public OrderItemRequestValidator()
    {
        RuleFor(x => x.ProductId).GreaterThan(0);
        RuleFor(x => x.Quantity).InclusiveBetween(1, 1000);
    }
}

public class OrderCreateRequestValidator : AbstractValidator<OrderCreateRequest>
{
    public OrderCreateRequestValidator()
    {
        RuleFor(x => x.Items)
            .NotEmpty().WithMessage("An order must contain at least one line.")
            .Must(items => items.Count <= 50).WithMessage("An order cannot contain more than 50 lines.")
            .Must(items => items.Select(i => i.ProductId).Distinct().Count() == items.Count)
            .WithMessage("The same product cannot appear on two lines; merge the quantities instead.");
        RuleForEach(x => x.Items).SetValidator(new OrderItemRequestValidator());
        RuleFor(x => x.CustomerId).GreaterThan(0).When(x => x.CustomerId.HasValue);
        RuleFor(x => x.ShippingAddress).MaximumLength(300);
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}

public class OrderUpdateRequestValidator : AbstractValidator<OrderUpdateRequest>
{
    public OrderUpdateRequestValidator()
    {
        RuleFor(x => x.Items)
            .NotEmpty().WithMessage("An order must contain at least one line.")
            .Must(items => items.Count <= 50).WithMessage("An order cannot contain more than 50 lines.")
            .Must(items => items.Select(i => i.ProductId).Distinct().Count() == items.Count)
            .WithMessage("The same product cannot appear on two lines; merge the quantities instead.");
        RuleForEach(x => x.Items).SetValidator(new OrderItemRequestValidator());
        RuleFor(x => x.ShippingAddress).MaximumLength(300);
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}

public class UserCreateRequestValidator : AbstractValidator<UserCreateRequest>
{
    public UserCreateRequestValidator()
    {
        RuleFor(x => x.Username)
            .NotEmpty()
            .Matches("^[a-z0-9._\\-]{3,64}$").WithMessage("Username must be lower-case letters, digits, dots, underscores or hyphens (3-64 characters).");
        RuleFor(x => x.Password)
            .NotEmpty()
            .MinimumLength(12).WithMessage("Password must be at least 12 characters long.")
            .Matches("[A-Z]").WithMessage("Password must contain an upper-case letter.")
            .Matches("[a-z]").WithMessage("Password must contain a lower-case letter.")
            .Matches("[0-9]").WithMessage("Password must contain a digit.")
            .Matches("[^a-zA-Z0-9]").WithMessage("Password must contain a symbol.");
        RuleFor(x => x.Role).IsInEnum();
        RuleFor(x => x.CustomerId)
            .NotNull().WithMessage("CustomerId is required for a Customer account.")
            .GreaterThan(0)
            .When(x => x.Role == UserRole.Customer);
    }
}

public class CustomerCreateRequestValidator : AbstractValidator<CustomerCreateRequest>
{
    public CustomerCreateRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.ContactName).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Country).MaximumLength(120);
    }
}
