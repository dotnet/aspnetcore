// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace BlazorE2E.Scenarios.Forms;

// Wrap resources to make them available as public properties for [Display]. That attribute does not support
// internal properties, and the class that the build generates from FormsResources.resx is internal.
public static class TestResources
{
    public static string ProductName => FormsResources.ProductName;
}
