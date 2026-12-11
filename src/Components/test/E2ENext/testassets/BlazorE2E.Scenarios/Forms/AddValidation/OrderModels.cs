// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Validation;

namespace BlazorE2E.Scenarios.Forms.AddValidation;

// An order with nested objects and a collection, which Microsoft.Extensions.Validation validates as a whole: the
// validation source generator in this project resolves it, and AddScenarioServices registers the resolver.
[ValidatableType]
public class OrderModel
{
    [Required(ErrorMessage = "Order Name is required.")]
    [StringLength(100, ErrorMessage = "Order Name cannot be longer than 100 characters.")]
    public string OrderName { get; set; }

    public CustomerModel CustomerDetails { get; set; } = new CustomerModel();

    public List<OrderItemModel> OrderItems { get; set; } = [new OrderItemModel()];
}

public class CustomerModel
{
    [Required(ErrorMessage = "Full Name is required.")]
    public string FullName { get; set; }

    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Invalid Email Address.")]
    public string Email { get; set; }

    public AddressModel PaymentAddress { get; set; } = new AddressModel();

    [SkipValidation]
    public AddressModel ShippingAddress { get; set; } = new AddressModel();
}

public class AddressModel
{
    [Required(ErrorMessage = "Street is required.")]
    public string Street { get; set; }

    [Required(ErrorMessage = "Zip Code is required.")]
    [StringLength(10, MinimumLength = 5, ErrorMessage = "Zip Code must be between 5 and 10 characters.")]
    public string ZipCode { get; set; }
}

public class OrderItemModel
{
    [Required(ErrorMessage = "Product Name is required.")]
    public string ProductName { get; set; }

    [Range(1, 100, ErrorMessage = "Quantity must be between 1 and 100.")]
    public int Quantity { get; set; } = 1;
}
