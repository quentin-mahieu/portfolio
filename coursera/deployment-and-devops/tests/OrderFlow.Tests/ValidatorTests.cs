using OrderFlow.Api.Dtos;
using OrderFlow.Api.Models;
using OrderFlow.Api.Validation;
using Xunit;

namespace OrderFlow.Tests;

public class ValidatorTests
{
    // Obviously fake value used only to exercise the password policy rules in unit tests.
    private const string SampleSecret = "Strong-Passw0rd!-2026";

    [Fact]
    public void OrderCreate_DuplicateProductLines_IsInvalid()
    {
        var validator = new OrderCreateRequestValidator();
        var request = new OrderCreateRequest
        {
            Items =
            {
                new OrderItemRequest { ProductId = 1, Quantity = 1 },
                new OrderItemRequest { ProductId = 1, Quantity = 2 }
            }
        };

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.ErrorMessage.Contains("same product", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void OrderCreate_EmptyLines_IsInvalid()
    {
        var validator = new OrderCreateRequestValidator();

        var result = validator.Validate(new OrderCreateRequest());

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(OrderCreateRequest.Items));
    }

    [Fact]
    public void OrderCreate_ValidRequest_Passes()
    {
        var validator = new OrderCreateRequestValidator();
        var request = new OrderCreateRequest
        {
            ShippingAddress = "12 Market Street, Lyon",
            Items = { new OrderItemRequest { ProductId = 7, Quantity = 3 } }
        };

        var result = validator.Validate(request);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void OrderCreate_ZeroQuantity_IsInvalid()
    {
        var validator = new OrderCreateRequestValidator();
        var request = new OrderCreateRequest
        {
            Items = { new OrderItemRequest { ProductId = 7, Quantity = 0 } }
        };

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void UserCreate_WeakSecret_IsInvalid()
    {
        var validator = new UserCreateRequestValidator();
        var request = new UserCreateRequest
        {
            Username = "new.manager",
            Password = "short",
            Role = UserRole.Manager
        };

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(UserCreateRequest.Password));
    }

    [Fact]
    public void UserCreate_CustomerWithoutCustomerId_IsInvalid()
    {
        var validator = new UserCreateRequestValidator();
        var request = new UserCreateRequest
        {
            Username = "customer2",
            Password = SampleSecret,
            Role = UserRole.Customer
        };

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(UserCreateRequest.CustomerId));
    }

    [Fact]
    public void UserCreate_StaffAccountWithoutCustomerId_IsValid()
    {
        var validator = new UserCreateRequestValidator();
        var request = new UserCreateRequest
        {
            Username = "warehouse.manager",
            Password = SampleSecret,
            Role = UserRole.Manager
        };

        var result = validator.Validate(request);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void ProductCreate_InvalidSku_IsInvalid()
    {
        var validator = new ProductCreateRequestValidator();
        var request = new ProductCreateRequest
        {
            Sku = "bad sku!",
            Name = "USB-C travel hub",
            Category = "Accessories",
            UnitPrice = 39.50m,
            UnitsInStock = 10,
            ReorderLevel = 2
        };

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(ProductCreateRequest.Sku));
    }
}
