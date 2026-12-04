// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Analyzers;

// Constants for type and method names used in code-generation
// Keep these in sync with the actual definitions
internal static class ComponentsApi
{
    public const string AssemblyName = "Microsoft.AspNetCore.Components";

    public static class ParameterAttribute
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.ParameterAttribute";
        public const string MetadataName = FullTypeName;

        public const string CaptureUnmatchedValues = "CaptureUnmatchedValues";
    }

    public static class CascadingParameterAttribute
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.CascadingParameterAttribute";
        public const string MetadataName = FullTypeName;
    }

    public static class SupplyParameterFromFormAttribute
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.SupplyParameterFromFormAttribute";
        public const string MetadataName = FullTypeName;
    }

    public static class ComponentBase
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.ComponentBase";
        public const string MetadataName = FullTypeName;
    }

    public static class PersistentStateAttribute
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.PersistentStateAttribute";
        public const string MetadataName = FullTypeName;
    }

    public static class IComponent
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.IComponent";
        public const string MetadataName = FullTypeName;
    }

    public static class AuthenticationStateProvider
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider";
        public const string MetadataName = FullTypeName;
        public const string AuthenticationStateChanged = "AuthenticationStateChanged";
        public const string GetAuthenticationStateAsync = "GetAuthenticationStateAsync";
    }

    public static class BindConverter
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.BindConverter";
        public const string MetadataName = FullTypeName;
    }

    public static class EventCallbackFactory
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.EventCallbackFactory";
        public const string MetadataName = FullTypeName;
    }

    public static class RenderTreeBuilder
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder";
        public const string MetadataName = FullTypeName;
    }

    public static class RazorComponentResultOfT
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Http.HttpResults.RazorComponentResult<TComponent>";

        // The generic type is defined in Microsoft.AspNetCore.Components.Endpoints and has arity 1.
        public const string MetadataName = "Microsoft.AspNetCore.Http.HttpResults.RazorComponentResult`1";
    }

    public static class Dispatcher
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.Dispatcher";
        public const string MetadataName = FullTypeName;
    }

    public static class RendererInfo
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.RendererInfo";
        public const string MetadataName = FullTypeName;
        public const string IsInteractive = "IsInteractive";
    }

    public static class RenderModeAttribute
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.RenderModeAttribute";
        public const string MetadataName = FullTypeName;
        public const string Mode = "Mode";
    }

    public static class InteractiveServerRenderMode
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.Web.InteractiveServerRenderMode";
        public const string MetadataName = FullTypeName;
    }

    public static class InteractiveWebAssemblyRenderMode
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.Web.InteractiveWebAssemblyRenderMode";
        public const string MetadataName = FullTypeName;
    }

    public static class InteractiveAutoRenderMode
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.Web.InteractiveAutoRenderMode";
        public const string MetadataName = FullTypeName;
    }

    public static class WebViewManager
    {
        public const string FullTypeName = "Microsoft.AspNetCore.Components.WebView.WebViewManager";
        public const string MetadataName = FullTypeName;
    }

    public static class JSInteropRuntime
    {
        public const string FullTypeName = "Microsoft.JSInterop.IJSRuntime";
        public const string MetadataName = FullTypeName;
    }

    public static class JSObjectReference
    {
        public const string FullTypeName = "Microsoft.JSInterop.IJSObjectReference";
        public const string MetadataName = FullTypeName;
    }
}
