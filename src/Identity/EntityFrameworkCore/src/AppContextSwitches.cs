// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Identity.EntityFrameworkCore;

internal static class AppContextSwitches
{
    public static bool InsecurePopulateFullPasskeyInfo { get; } = AppContext.TryGetSwitch("Microsoft.AspNetCore.Identity.InsecurePopulateFullPasskeyInfo", out var enabled) && enabled;
}
