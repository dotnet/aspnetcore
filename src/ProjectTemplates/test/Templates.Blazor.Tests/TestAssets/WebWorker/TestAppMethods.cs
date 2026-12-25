// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace TestAppExports;

[SupportedOSPlatform("browser")]
public static partial class TestAppMethods
{
    [JSExport]
    public static int Add(int a, int b) => a + b;
}
