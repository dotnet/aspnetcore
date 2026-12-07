# Microsoft.AspNetCore.OpenApi

This directory contains the source for the `Microsoft.AspNetCore.OpenApi` package which provides support for
generating OpenApi schemas directly for route handler endpoints in ASP.NET Core.

For MVC controller actions accepting complex `[FromForm]` models, generated form schemas use
effective binding and validation metadata for direct properties, including record constructor
parameters. Non-form constructor parameters are excluded, and whole-form `IFormCollection`
properties do not introduce named required fields. Validation-derived requirements respect
constructor defaults that satisfy the built-in `[Required]` validator and effective child-validation
settings; `[BindRequired]` still requires submitted input. Custom required validators are not run
during document generation. Opaque custom binders retain their form fields without inferred
requirements, including binders with an explicit form source. Inherited controller properties use
the concrete controller's metadata, and empty form aliases are preserved in emitted field names.
MVC metadata lookup does not apply to Minimal API form endpoints.
Models controlled by a binding request predicate retain documented fields without unconditional
requirements. Validation-derived requirements use the configured MVC validator providers and
do not treat replacement application validators as the built-in `[Required]` validator.
When a form key would trigger MVC's implicit parameter-name prefix, all fields for that
model are emitted with that prefix. Prefix detection uses effective constructor aliases and
sibling form parameters, but excludes file-only keys from the form value provider.
Arbitrary property initializer values are not evaluated during document generation, so bindable
`[Required]` properties without constructor defaults retain attribute-based requiredness.

