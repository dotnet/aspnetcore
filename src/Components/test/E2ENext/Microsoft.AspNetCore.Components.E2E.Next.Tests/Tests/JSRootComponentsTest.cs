// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BlazorE2E.Scenarios;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

[TestClass]
[RequiresInteractivity]
// With Auto, the Blazor Web App registers the JavaScript components on the server only when a test asks for it.
[AppConfiguration(ScenarioJSComponentConfigurationExtensions.RegisterOnServerConfigurationKey, "true")]
// The parameter values that the root components render are formatted with the app's culture.
[ScenarioCulture("en-US")]
[DependsOnConfiguration(ConfigurationDimensions.Interactivity | ConfigurationDimensions.Prerendering)]
public partial class JSRootComponentsTest : ScenarioTest
{
    private const string ScenarioUrl = "js-root-components";

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task CanAddAndDisposeRootComponents(bool intoBlazorUi, bool attachShadowRoot)
    {
        await NavigateToScenarioAsync(ScenarioUrl);
        var message = Page.Locator("#message");

        if (attachShadowRoot)
        {
            await Page.Locator("#add-shadow-root").CheckAsync();
        }

        // We can add root components with initial parameters
        var buttonId = intoBlazorUi ? "add-root-component-inside-blazor" : "add-root-component";
        await Page.Locator($"#{buttonId}").ClickAsync();
        var containerId = intoBlazorUi ? "container-rendered-by-blazor" : "root-container-1";
        await Expect(message).ToHaveTextAsync($"Added component in {(attachShadowRoot ? "ShadowDOM" : containerId)}");

        // They render and work. Playwright's CSS locators also find elements in open shadow roots.
        var dynamicRootContainer = Page.Locator($"#{containerId}");
        if (attachShadowRoot)
        {
            Assert.IsTrue(await dynamicRootContainer.EvaluateAsync<bool>("container => container.shadowRoot.querySelector('.dynamic-root-component') !== null"));
        }

        await Expect(dynamicRootContainer.Locator(".click-count")).ToHaveTextAsync("0");
        await dynamicRootContainer.Locator(".increment").ClickAsync();
        await dynamicRootContainer.Locator(".increment").ClickAsync();
        await Expect(dynamicRootContainer.Locator(".click-count")).ToHaveTextAsync("2");

        // We can dispose the root component
        await Page.Locator("#remove-root-component").ClickAsync();
        await Expect(message).ToHaveTextAsync($"Disposed component in {(attachShadowRoot ? "ShadowDOM" : containerId)}");

        // It's gone from the UI
        await Expect(dynamicRootContainer.Locator("*")).ToHaveCountAsync(0);

        await AssertGlobalErrorStateAsync(hasGlobalError: false);
    }

    // The Selenium StatePersistenceTest's PersistentStateIsSupportedInDynamicJSRoots: no prerendering persisted state for
    // a root component that JavaScript adds, and its [PersistentState] property starts from its default.
    [TestMethod]
    public async Task CanAddRootComponentWithPersistentState()
    {
        await NavigateToScenarioAsync(ScenarioUrl);

        await Page.Locator("#add-persistent-state-root-component").ClickAsync();
        await Expect(Page.Locator("#message")).ToHaveTextAsync("Added component in persistent-state-root-container");

        var container = Page.Locator("#persistent-state-root-container");
        await Expect(container.Locator(".persistent-count")).ToHaveTextAsync("Current count: 0");
        await container.Locator(".persistent-increment").ClickAsync();
        await Expect(container.Locator(".persistent-count")).ToHaveTextAsync("Current count: 1");
        await AssertGlobalErrorStateAsync(hasGlobalError: false);
    }

    [TestMethod]
    public async Task CanAddAndRemoveMultipleRootComponentsToTheSameElement()
    {
        await NavigateToScenarioAsync(ScenarioUrl);
        var message = Page.Locator("#message");

        // Add, remove, re-add, all to the same element
        await Page.Locator("#add-root-component-inside-blazor").ClickAsync();
        await Expect(message).ToHaveTextAsync("Added component in container-rendered-by-blazor");
        await Page.Locator("#remove-root-component").ClickAsync();
        await Expect(message).ToHaveTextAsync("Disposed component in container-rendered-by-blazor");
        await Page.Locator("#add-root-component-inside-blazor").ClickAsync();
        await Expect(message).ToHaveTextAsync("Added component in container-rendered-by-blazor");

        // It functions
        var dynamicRootContainer = Page.Locator("#container-rendered-by-blazor");
        await Expect(dynamicRootContainer.Locator(".click-count")).ToHaveTextAsync("0");
        await dynamicRootContainer.Locator(".increment").ClickAsync();
        await dynamicRootContainer.Locator(".increment").ClickAsync();
        await Expect(dynamicRootContainer.Locator(".click-count")).ToHaveTextAsync("2");

        await AssertGlobalErrorStateAsync(hasGlobalError: false);
    }

    [TestMethod]
    public async Task CanUpdateParameters()
    {
        await NavigateToScenarioAsync(ScenarioUrl);
        var dynamicRootContainer = await AddRootComponentAsync();

        // Create the initial component
        var incrementButton = dynamicRootContainer.Locator(".increment");
        var clickCount = dynamicRootContainer.Locator(".click-count");
        await incrementButton.ClickAsync();
        await Expect(clickCount).ToHaveTextAsync("1");

        // Supply updated parameters
        await Page.Locator("#increment-amount").FillAsync("4");
        await Page.Locator("#set-increment-amount").ClickAsync();
        await Expect(Page.Locator("#message")).ToHaveTextAsync("Updated parameters on component in root-container-1");
        await incrementButton.ClickAsync();
        await Expect(clickCount).ToHaveTextAsync("5");
    }

    [TestMethod]
    public async Task CannotUpdateParametersOnNonJSRootComponent()
    {
        // The scenario sets the parameters of a root component that JavaScript didn't add, the app's first root
        // component, through the renderer's interop methods, which only the page that asks for it captures.
        await NavigateToScenarioAsync($"{ScenarioUrl}?capture-renderer-interop");

        await Page.Locator("#set-non-js-root-parameters").ClickAsync();

        // The renderer rejects the call before it reads the parameters. (The Selenium test also checked that the root
        // component's parameter didn't change; none of the hosts' root components has a parameter that the page shows.)
        var message = Page.Locator("#message");
        await Expect(message).ToContainTextAsync("Error setting parameters on non-JS root");
        await Expect(message).ToContainTextAsync("Root component with ID '0' was not added by JavaScript.");
        await AssertGlobalErrorStateAsync(hasGlobalError: false);
    }

    [TestMethod]
    public async Task CanSupplyComplexParameters()
    {
        await NavigateToScenarioAsync(ScenarioUrl);
        var dynamicRootContainer = await AddRootComponentAsync();

        await Page.Locator("#set-complex-params").ClickAsync();

        await Expect(dynamicRootContainer.Locator(".increment-amount-value")).ToHaveTextAsync("123");
        await Expect(dynamicRootContainer.Locator(".person-info")).ToHaveTextAsync("Person is Bert, age 123.456");
        await Expect(dynamicRootContainer.Locator(".value-from-js")).ToHaveTextAsync("Value from JS object reference: You've added 1 components.");
        await Expect(dynamicRootContainer.Locator(".value-from-dotnetobject")).ToHaveTextAsync("Value from .NET object reference: This is correct");
        await Expect(dynamicRootContainer.Locator(".value-from-bytearray")).ToHaveTextAsync("Byte array value: 2,3,5,7,11,13,17");
    }

    [TestMethod]
    public async Task CanSupplyParametersIncrementally()
    {
        await NavigateToScenarioAsync(ScenarioUrl);
        var dynamicRootContainer = await AddRootComponentAsync();

        await Page.Locator("#set-complex-params").ClickAsync();
        await Expect(dynamicRootContainer.Locator(".increment-amount-value")).ToHaveTextAsync("123");

        // Supply updated parameters
        await Page.Locator("#set-increment-amount").ClickAsync();

        // This parameter was provided explicitly
        await Expect(dynamicRootContainer.Locator(".increment-amount-value")).ToHaveTextAsync("1");

        // ... but this one remains from before
        await Expect(dynamicRootContainer.Locator(".person-info")).ToHaveTextAsync("Person is Bert, age 123.456");
    }

    [TestMethod]
    public async Task SetParametersThrowsIfParametersAreInvalid()
    {
        await NavigateToScenarioAsync(ScenarioUrl);
        await AddRootComponentAsync();

        await Page.Locator("#set-invalid-params").ClickAsync();

        await Expect(Page.Locator("#message")).ToContainTextAsync("Error setting parameters");
    }

    [TestMethod]
    public async Task CanSupplyCatchAllParameters()
    {
        await NavigateToScenarioAsync(ScenarioUrl);
        var dynamicRootContainer = await AddRootComponentAsync();

        await Page.Locator("#set-catchall-params").ClickAsync();
        await Expect(Page.Locator("#message")).ToHaveTextAsync("Finished setting catchall parameters on component in root-container-1");

        // The values render in the order of the parameters; the null value has no value element.
        await Expect(dynamicRootContainer.Locator(".unmatched-value")).ToHaveCountAsync(6);
        await Expect(dynamicRootContainer.Locator(".unmatched-value-name"))
            .ToHaveTextAsync(["stringVal", "wholeNumberVal", "fractionalNumberVal", "trueVal", "falseVal", "nullVal"]);
        await Expect(dynamicRootContainer.Locator(".unmatched-value-type"))
            .ToHaveTextAsync(["String", "Double", "Double", "Boolean", "Boolean", "null"]);
        await Expect(dynamicRootContainer.Locator(".unmatched-value-value"))
            .ToHaveTextAsync(["Hello", "1", "-123.456", "True", "False"]);
        await Expect(dynamicRootContainer.Locator(".unmatched-value").Last.Locator(".unmatched-value-value")).ToHaveCountAsync(0);
    }

    [TestMethod]
    public async Task CanSupplyAndInvokeFunctionParameters()
    {
        var containerId = "root-container-1";
        var message = Page.Locator("#message");

        await NavigateToScenarioAsync(ScenarioUrl);
        var container = await AddRootComponentAsync();

        await Page.Locator("#set-callback-params").ClickAsync();
        await Expect(message).ToHaveTextAsync($"Finished setting callback parameters on component in {containerId}");

        // Invoke the callback without params.
        await container.Locator(".js-callback").ClickAsync();
        await Expect(message).ToHaveTextAsync("JavaScript button callback invoked (id=0)");

        // Invoke the callback with params.
        await container.Locator(".js-callback-with-params").ClickAsync();
        await Expect(message).ToHaveTextAsync("JavaScript button callback received mouse event args (id=0, buttons=0)");

        // Change the callback to one that displays the last ID (0) incremented by 1.
        await Page.Locator("#set-callback-params").ClickAsync();
        await Expect(message).ToHaveTextAsync($"Finished setting callback parameters on component in {containerId}");

        // Invoke callback without params (id=1).
        await container.Locator(".js-callback").ClickAsync();
        await Expect(message).ToHaveTextAsync("JavaScript button callback invoked (id=1)");

        // Remove all callbacks.
        await Page.Locator("#remove-callback-params").ClickAsync();
        await Expect(message).ToHaveTextAsync($"Finished removing callback parameters on component in {containerId}");

        // Invoke the callback with params, and check that it no-ops
        await Page.RunAndWaitForBlazorEventsAsync(() => container.Locator(".js-callback-with-params").ClickAsync());
        await Expect(message).ToHaveTextAsync($"Finished removing callback parameters on component in {containerId}");
    }

    [TestMethod]
    public async Task CallsJavaScriptInitializers()
    {
        await NavigateToScenarioAsync(ScenarioUrl);

        await Page.Locator("#show-initializer-call-log").ClickAsync();

        var expectedCallLog = "[{\"name\":\"component-with-many-parameters\",\"parameters\":[" +
            "{\"name\":\"StringParam\",\"type\":\"string\"}," +
            "{\"name\":\"IntParam\",\"type\":\"number\"}," +
            "{\"name\":\"LongParam\",\"type\":\"number\"}," +
            "{\"name\":\"FloatParam\",\"type\":\"number\"}," +
            "{\"name\":\"DoubleParam\",\"type\":\"number\"}," +
            "{\"name\":\"DecimalParam\",\"type\":\"number\"}," +
            "{\"name\":\"NullableIntParam\",\"type\":\"number?\"}," +
            "{\"name\":\"NullableLongParam\",\"type\":\"number?\"}," +
            "{\"name\":\"NullableFloatParam\",\"type\":\"number?\"}," +
            "{\"name\":\"NullableDoubleParam\",\"type\":\"number?\"}," +
            "{\"name\":\"NullableDecimalParam\",\"type\":\"number?\"}," +
            "{\"name\":\"BoolParam\",\"type\":\"boolean\"}," +
            "{\"name\":\"NullableBoolParam\",\"type\":\"boolean?\"}," +
            "{\"name\":\"DateTimeParam\",\"type\":\"object\"}," +
            "{\"name\":\"ComplexTypeParam\",\"type\":\"object\"}," +
            "{\"name\":\"JSObjectReferenceParam\",\"type\":\"object\"}]}" +
            "]";

        await Expect(Page.Locator("#message")).ToHaveTextAsync(expectedCallLog);
    }

    // Adds a root component to a new container, root-container-1, and waits until the scenario's script has it.
    private async Task<ILocator> AddRootComponentAsync()
    {
        await Page.Locator("#add-root-component").ClickAsync();
        await Expect(Page.Locator("#message")).ToHaveTextAsync("Added component in root-container-1");
        return Page.Locator("#root-container-1");
    }

    private Task AssertGlobalErrorStateAsync(bool hasGlobalError)
        => Expect(Page.Locator("#blazor-error-ui")).ToHaveCSSAsync("display", hasGlobalError ? "block" : "none");
}
