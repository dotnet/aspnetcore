// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;

namespace BlazorE2E.Scenarios.Forms;

// Async per-field validation attribute used by the DataAnnotations async E2E components.
// It awaits the test controlled AsyncValidationGate when one is registered, so the pending to settled
// transition is deterministic.
// The field value selects the outcome:
// "error" -> throws (surfaced as a faulted field), "taken" -> invalid, anything else -> valid.
public sealed class AsyncAvailabilityAttribute : AsyncValidationAttribute
{
    protected override async Task<ValidationResult> IsValidAsync(object value, ValidationContext validationContext, CancellationToken cancellationToken)
    {
        await AsyncRegistrationModelBase.WaitForGateOrYieldAsync(validationContext, cancellationToken);

        var text = value as string;
        if (string.Equals(text, "error", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Username service unavailable");
        }

        if (string.Equals(text, "taken", StringComparison.Ordinal))
        {
            return new ValidationResult("Username is taken", new[] { nameof(AsyncRegistrationModelBase.Username) });
        }

        return ValidationResult.Success;
    }

    protected override ValidationResult IsValid(object value, ValidationContext validationContext)
        => throw new NotSupportedException("This attribute only supports asynchronous validation.");
}

// Base model shared by the Validator-path and MEV-path components. The async [ValidationAttribute] on
// Username exercises the per-field async path; the IAsyncValidatableObject implementation exercises the
// form-level async path on submit ("reserved" passes the per-field check but is rejected by the form).
public abstract class AsyncRegistrationModelBase : IAsyncValidatableObject
{
    [Required(ErrorMessage = "Username is required.")]
    [AsyncAvailability]
    public string Username { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        => Enumerable.Empty<ValidationResult>();

    public async IAsyncEnumerable<ValidationResult> ValidateAsync(
        ValidationContext validationContext,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await WaitForGateOrYieldAsync(validationContext, cancellationToken);

        if (string.Equals(Username, "reserved", StringComparison.Ordinal))
        {
            yield return new ValidationResult("Username is reserved", new[] { nameof(Username) });
        }
    }

    // The hosts register AsyncValidationGate so the test controls when validation settles.
    // When it is absent the validators complete on their own.
    internal static async Task WaitForGateOrYieldAsync(ValidationContext validationContext, CancellationToken cancellationToken)
    {
        if (validationContext.GetService(typeof(AsyncValidationGate)) is AsyncValidationGate gate)
        {
            await gate.WaitAsync(cancellationToken);
        }
        else
        {
            await Task.Yield();
        }
    }
}

// Not registered with any IValidatableInfoResolver, so EnableDataAnnotationsValidation falls back to
// the static System.ComponentModel.DataAnnotations.Validator path (Validator.TryValidate*Async).
public sealed class ValidatorPathModel : AsyncRegistrationModelBase
{
}

// Resolved by the validation source generator, so EnableDataAnnotationsValidation uses the
// Microsoft.Extensions.Validation (MEV) path (IValidatableTypeInfo.ValidateAsync). The generator runs in this project
// and intercepts the AddValidation call in AddScenarioServices, which registers the generated resolver in every host.
[Microsoft.Extensions.Validation.ValidatableType]
public sealed class MevPathModel : AsyncRegistrationModelBase
{
}
