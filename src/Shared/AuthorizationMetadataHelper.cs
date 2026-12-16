// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Authorization;

internal static class AuthorizationMetadataHelper
{
    public static (bool HasAuthorizationMetadata, bool AllowsAnonymous) GetAuthorizationMetadataPresence(IReadOnlyList<object> metadata)
    {
        var hasAuthorizationMetadata = false;
        var allowsAnonymous = false;

        for (var i = 0; i < metadata.Count; i++)
        {
            var item = metadata[i];

            // Keep these types in sync with AuthorizationPolicy.CombineAsync(IEnumerable<object>).
            if (item is IAuthorizeData or AuthorizationPolicy or IAuthorizationRequirementData)
            {
                hasAuthorizationMetadata = true;
            }

            if (item is IAllowAnonymous)
            {
                allowsAnonymous = true;
            }

            if (hasAuthorizationMetadata && allowsAnonymous)
            {
                break;
            }
        }

        return (hasAuthorizationMetadata, allowsAnonymous);
    }
}
