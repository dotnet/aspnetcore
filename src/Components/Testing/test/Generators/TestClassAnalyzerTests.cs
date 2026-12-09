// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Globalization;
using Microsoft.AspNetCore.Components.Testing.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.AspNetCore.Components.Testing.Tests.Generators;

public class TestClassAnalyzerTests
{
    [Theory]
    [InlineData("[UITest] public partial class Tests : PageTest { [TestMethod] public void Test() { } }")]
    [InlineData("public abstract class Tests : PageTest { [TestMethod] public void Test() { } }")]
    [InlineData("public class Tests : PageTest { }")]
    [InlineData("[UITest] public partial class Tests : PageTest<App> { [AppConfiguration(\"Key\", \"value\")] [DedicatedApp] [TestMethod] public void Test() { } }")]
    [InlineData("[AppConfiguration(\"Key\", \"value\")] public abstract class Base<TApp> : PageTest<TApp> { } [UITest] public partial class Tests : Base<App> { [TestMethod] public void Test() { } }")]
    [InlineData("[UITest] [BlazorStartOption(\"ssr.disableDomPreservation\", true)] public partial class Tests : PageTest { [TestMethod] public void Test() { } }")]
    [InlineData("[UITest] public partial class Tests : PageTest<App> { [TestMethod] [AppContextSwitch(\"Switch\", FromParameter = nameof(isEnabled))] public void Test(bool isEnabled) { } }")]
    [InlineData("[UITest] [AppConfiguration(\"Key\", FromParameter = \"mode\")] public partial class Tests : PageTest<App> { [TestMethod] public void A(string mode) { } [TestMethod] public void B(int mode) { } }")]
    [InlineData("[UITest] [ServiceOverride(typeof(Tests), \"Use\")] public partial class Tests : PageTest<App> { [TestMethod] public void Test() { } }")]
    public async Task NoDiagnostics_WhenTheTestInfrastructureAppliesTheDeclarations(string declarations)
    {
        var diagnostics = await GetAnalyzerDiagnosticsAsync(declarations);
        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(
        "public class Tests : PageTest { [TestMethod] public void Test() { } }",
        "E2E005", "'Tests' has test methods, but without [UITest]")]
    [InlineData(
        "public abstract class Base : PageTest<App> { [DataTestMethod] public void Test() { } } public class Tests : Base { }",
        "E2E005", "'Tests' has test methods, but without [UITest]")]
    [InlineData(
        "[UITest] [AppConfiguration(\"Key\", \"value\")] public partial class Tests : PageTest { [TestMethod] public void Test() { } }",
        "E2E006", "[AppConfiguration] configures the test's app, but 'Tests' has no app")]
    [InlineData(
        "[UITest] public partial class Tests : ContextTest { [DedicatedApp] [TestMethod] public void Test() { } }",
        "E2E006", "[DedicatedApp] configures the test's app, but 'Tests' has no app")]
    [InlineData(
        "[UITest] [ServiceOverride(typeof(Tests), \"Use\")] public partial class Tests : PageTest { [TestMethod] public void Test() { } }",
        "E2E006", "[ServiceOverride] configures the test's app, but 'Tests' has no app")]
    [InlineData(
        "[UITest] [BlazorStartOption(\"ssr.disableDomPreservation\", true)] public partial class Tests : BrowserTest { [TestMethod] public void Test() { } }",
        "E2E007", "[BlazorStartOption] has no effect on 'Tests'")]
    [InlineData(
        "[UITest] public partial class Tests : PageTest<App> { [TestMethod] [AppContextSwitch(\"Switch\", FromParameter = \"enabled\")] public void Test(bool isEnabled) { } }",
        "E2E008", "[AppContextSwitch] takes its value from parameter 'enabled', but test method 'Test' has no parameter")]
    [InlineData(
        "public abstract class Base : PageTest<App> { [TestMethod] public void Inherited() { } } [UITest] [AppConfiguration(\"Key\", FromParameter = \"mode\")] public partial class Tests : Base { [TestMethod] public void Own(string mode) { } }",
        "E2E008", "[AppConfiguration] takes its value from parameter 'mode', but test method 'Inherited' has no parameter")]
    [InlineData(
        "[AppConfiguration(\"Key\", FromParameter = \"mode\")] public abstract class Base : PageTest<App> { } [UITest] public partial class Tests : Base { [TestMethod] public void Test() { } }",
        "E2E008", "[AppConfiguration] takes its value from parameter 'mode', but test method 'Test' has no parameter")]
    [InlineData(
        "[assembly: AppConfiguration(\"Key\", FromParameter = \"mode\")] [UITest] public partial class Tests : PageTest<App> { [TestMethod] public void Test() { } }",
        "E2E008", "[AppConfiguration] takes its value from parameter 'mode', but test method 'Test' has no parameter")]
    [InlineData(
        "[UITest] public partial class Tests : PageTest<App> { [TestMethod] [AppConfiguration(\"Key\", \"value\", FromParameter = nameof(value))] public void Test(string value) { } }",
        "E2E009", "[AppConfiguration] needs either a value or FromParameter, but not both")]
    [InlineData(
        "[UITest] [BlazorStartOption(\"ssr.disableDomPreservation\")] public partial class Tests : PageTest { [TestMethod] public void Test() { } }",
        "E2E009", "[BlazorStartOption] needs either a value or FromParameter, but not both")]
    [InlineData(
        "[UITest] public partial class Tests : PageTest<App> { [TestMethod] [AppContextSwitch(\"Switch\", FromParameter = nameof(mode))] public void Test(string mode) { } }",
        "E2E010", "[AppContextSwitch] needs a bool value, but parameter 'mode' of test method 'Test' is a string")]
    public async Task ReportsDeclarationsThatTheTestInfrastructureIgnoresOrRejects(string declarations, string id, string message)
    {
        var diagnostics = await GetAnalyzerDiagnosticsAsync(declarations);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(id, diagnostic.Id);
        Assert.StartsWith(message, diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    private static async Task<ImmutableArray<Diagnostic>> GetAnalyzerDiagnosticsAsync(string declarations)
    {
        var compilation = StartupHookGeneratorTests.CreateCompilationWithLibrary($$"""
            using Microsoft.AspNetCore.Components.Testing.Playwright;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            {{declarations}}

            public class App { }
            """);

        return await compilation
            .WithAnalyzers([new TestClassAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
    }
}
