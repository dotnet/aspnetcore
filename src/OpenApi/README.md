# Microsoft.AspNetCore.OpenApi

This directory contains the source for the `Microsoft.AspNetCore.OpenApi` package which provides support for
generating OpenApi schemas directly for route handler endpoints in ASP.NET Core.

For MVC controller actions accepting complex `[FromForm]` models, generated form schemas use
effective binding and validation metadata for direct properties, including record constructor
parameters. Non-form constructor parameters are excluded, and whole-form `IFormCollection`
properties do not introduce named required fields. Validation-derived requirements respect
constructor defaults that satisfy `[Required]`; `[BindRequired]` still requires submitted input.
Arbitrary property initializer values are not evaluated during document generation, so bindable
`[Required]` properties without constructor defaults retain attribute-based requiredness.

