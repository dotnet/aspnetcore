// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using Microsoft.AspNetCore.Mvc;

namespace ErrorPageMiddlewareWebSite;

public class ErrorPageMiddlewareController : Controller
{
    [HttpGet("/RuntimeError")]
    public IActionResult RuntimeError() => View();

    [HttpGet("/LoaderException")]
    public IActionResult ReflectionTypeLoadException()
    {
        throw new ReflectionTypeLoadException(
            new[] { typeof(SomeType) },
            new[] { new TypeLoadException("Custom Loader Exception.") });
    }

    private class SomeType
    {
    }
}
