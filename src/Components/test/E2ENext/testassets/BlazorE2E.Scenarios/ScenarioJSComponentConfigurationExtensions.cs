// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios.CustomElements;
using BlazorE2E.Scenarios.JSRootComponents;
using Microsoft.AspNetCore.Components.Web;

namespace BlazorE2E.Scenarios;

/// <summary>
/// Registers the components that the scenarios add from JavaScript: JavaScript root components and custom elements. A
/// renderer enables them when it starts, so every host registers them with its root component options.
/// </summary>
public static class ScenarioJSComponentConfigurationExtensions
{
    /// <summary>
    /// The configuration value that makes the Blazor Web App register the components on the server when it uses both
    /// Server and WebAssembly (see the app's Program.cs). Tests set it with <c>[AppConfiguration]</c>.
    /// </summary>
    public const string RegisterOnServerConfigurationKey = "Scenarios:RegisterJSComponentsOnServer";

    public static void RegisterScenarioJSComponents(this IJSComponentConfiguration configuration)
    {
        configuration.RegisterForJavaScript<DynamicallyAddedRootComponent>("my-dynamic-root-component");
        configuration.RegisterForJavaScript<PersistentStateCounter>("persistent-state-counter");
        configuration.RegisterForJavaScript<JavaScriptRootComponentParameterTypes>(
            "component-with-many-parameters",
            javaScriptInitializer: "myJsRootComponentInitializers.testInitializer");
        configuration.RegisterCustomElement<CustomElementParameterTypes>("my-custom-element");
    }
}
