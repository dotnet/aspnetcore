// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.E2ETesting;
using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

namespace Microsoft.AspNetCore.Components.E2ETest;

internal static class BasicTestAppWebDriverExtensions
{
    private const string TestConfigurationSeparator = "?test-configuration=";

    public static IWebElement MountTestComponent<TComponent>(this IWebDriver browser, string testConfiguration = null) where TComponent : IComponent
    {
        var componentType = typeof(TComponent);
        var componentTypeName = componentType.Assembly == typeof(BasicTestApp.Program).Assembly ?
            componentType.FullName :
            componentType.AssemblyQualifiedName;
        var testSelector = browser.WaitUntilTestSelectorReady();
        testSelector.SelectByValue("none");

        if (testConfiguration is not null)
        {
            componentTypeName += TestConfigurationSeparator + Uri.EscapeDataString(testConfiguration);
            ((IJavaScriptExecutor)browser).ExecuteScript("""
                const selector = arguments[0];
                const option = new Option(arguments[1], arguments[1]);
                selector.add(option);
                selector.value = option.value;
                selector.dispatchEvent(new Event('change', { bubbles: true }));
                option.remove();
                """, testSelector.WrappedElement, componentTypeName);
        }
        else
        {
            testSelector.SelectByValue(componentTypeName);
        }

        return browser.Exists(By.TagName("app"));
    }

    public static SelectElement WaitUntilTestSelectorReady(this IWebDriver browser)
    {
        var elemToFind = By.CssSelector("#test-selector > select");
        return new SelectElement(browser.Exists(elemToFind));
    }
}
