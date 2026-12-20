// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Mvc.ViewFeatures.Filters;

internal sealed class AutoValidateAntiforgeryTokenAuthorizationFilter : ValidateAntiforgeryTokenAuthorizationFilter
{
    public AutoValidateAntiforgeryTokenAuthorizationFilter(IAntiforgery antiforgery, ILoggerFactory loggerFactory)
        : base(antiforgery, loggerFactory)
    {
    }

    protected override bool ShouldValidate(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var method = context.HttpContext.Request.Method;
        if (SafeHttpMethods.IsSafe(method))
        {
            // Endpoint routing selects the action before HttpMethodOverrideMiddleware can
            // rewrite Request.Method. If the selected endpoint does not accept the safe
            // method, the method changed after routing, so keep antiforgery validation.
            var endpointMethods = context.HttpContext.GetEndpoint()
                ?.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
            if (endpointMethods is not { Count: > 0 })
            {
                return false;
            }

            foreach (var endpointMethod in endpointMethods)
            {
                if (string.Equals(endpointMethod, method, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        // Anything else requires a token.
        return true;
    }
}
