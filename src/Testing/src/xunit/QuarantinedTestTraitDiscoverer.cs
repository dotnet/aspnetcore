// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

// Do not change this namespace without changing the usage in QuarantinedTestAttribute
namespace Microsoft.AspNetCore.InternalTesting;

public static class QuarantinedTestTraitDiscoverer
{
    internal static bool IsQuarantined(QuarantinedTestAttribute attribute, OperatingSystems currentOperatingSystem)
    {
        return attribute.OperatingSystems is null
            || (attribute.OperatingSystems.Value & currentOperatingSystem) == currentOperatingSystem;
    }

    internal static bool IsQuarantined(QuarantinedTestAttribute attribute)
    {
        return IsQuarantined(attribute, GetCurrentOperatingSystem());
    }

    private static OperatingSystems GetCurrentOperatingSystem()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return OperatingSystems.Windows;
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            return OperatingSystems.Linux;
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            return OperatingSystems.MacOSX;
        }

        throw new PlatformNotSupportedException();
    }
}
