// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;

namespace BlazorE2E.Scenarios.RouterTest;

public class NavLinkNotIgnoreQueryOrFragmentString : NavLink
{
    private readonly NavigationManager _navigationManager;
    private string _hrefAbsolute;

    public NavLinkNotIgnoreQueryOrFragmentString(NavigationManager navigationManager)
    {
        _navigationManager = navigationManager;
    }

    protected override void OnInitialized()
    {
        var href = "";
        if (AdditionalAttributes != null && AdditionalAttributes.TryGetValue("href", out var obj))
        {
            href = Convert.ToString(obj, CultureInfo.InvariantCulture) ?? "";
        }

        _hrefAbsolute = _navigationManager.ToAbsoluteUri(href).AbsoluteUri;
        base.OnInitialized();
    }

    protected override bool ShouldMatch(string currentUriAbsolute)
    {
        var baseMatch = base.ShouldMatch(currentUriAbsolute);
        if (!baseMatch || string.IsNullOrEmpty(_hrefAbsolute) || Match != NavLinkMatch.All)
        {
            return baseMatch;
        }

        return NormalizeUri(_hrefAbsolute) == NormalizeUri(currentUriAbsolute);
    }

    private static string NormalizeUri(string uri) =>
        uri.EndsWith('/') ? uri.TrimEnd('/') : uri;
}
