// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Immutable;
using System.Globalization;
using Microsoft.AspNetCore.Components.Testing.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.AspNetCore.Components.Testing.Tests.Generators;

public class TestClassAnalyzerTests
{
    [Theory]
    [InlineData("public partial class Tests : PageTest { [TestMethod] public void Test() { } }")]
    [InlineData("public abstract class Tests : PageTest { [TestMethod] public void Test() { } }")]
    [InlineData("public class Tests : PageTest { }")]
    [InlineData("public partial class Base : PageTest { [TestMethod] public void Test() { } } [TestClass] public class Tests : Base { }")]
    [InlineData("public partial class Outer { public partial class Tests : PageTest { [TestMethod] public void Test() { } } }")]
    [InlineData("public abstract class Base<TApp> : PageTest<TApp> { [TestMethod] public void Test() { } } public partial class Tests : Base<App> { }")]    [InlineData("public partial class Tests : PageTest<App> { [AppConfiguration(\"Key\", \"value\")] [DedicatedApp] [TestMethod] public void Test() { } }")]
    [InlineData("[AppConfiguration(\"Key\", \"value\")] public abstract class Base<TApp> : PageTest<TApp> { } public partial class Tests : Base<App> { [TestMethod] public void Test() { } }")]
    [InlineData("public sealed class MarkerAttribute : TestOptionAttribute { public override void Apply(TestOptions options, UITestCase testCase) { } } [Marker] public partial class Tests : PageTest { [TestMethod] public void Test() { } }")]
    [InlineData("public partial class Tests : PageTest<App> { [TestMethod] [AppContextSwitch(\"Switch\", FromParameter = nameof(isEnabled))] public void Test(bool isEnabled) { } }")]
    [InlineData("[AppConfiguration(\"Key\", FromParameter = \"mode\")] public partial class Tests : PageTest<App> { [TestMethod] public void A(string mode) { } [TestMethod] public void B(int mode) { } }")]
    [InlineData("[AppEnvironment(\"Testing\")] public partial class Tests : PageTest<App> { [TestMethod] public void Test() { } }")]
    [InlineData("public partial class Base : PageTest { [TestMethod] public void Test() { } } public partial class Tests : Base { [TestInitialize] public void Setup() { } [TestCleanup] public void Teardown() { } }")]
    [InlineData("public abstract class Base : PageTest<App> { [TestCleanup] public void Teardown() { } } public partial class Tests : Base { [TestMethod] public void Test() { } }")]
    public async Task NoDiagnostics_WhenTheTestInfrastructureAppliesTheDeclarations(string declarations)
    {
        var diagnostics = await GetAnalyzerDiagnosticsAsync(declarations);
        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(
        "public class Tests : PageTest { [TestMethod] public void Test() { } }",
        "E2E005", "'Tests' has test methods, so the test infrastructure generates its test framework binding into it, which needs 'Tests' to be partial.")]
    [InlineData(
        "[TestClass] public class Tests : PageTest { [TestMethod] public void Test() { } }",
        "E2E005", "'Tests' has test methods, so the test infrastructure generates its test framework binding into it, which needs 'Tests' to be partial.")]
    [InlineData(
        "public abstract class Base : PageTest<App> { [DataTestMethod] public void Test() { } } public class Tests : Base { }",
        "E2E005", "'Tests' has test methods, so the test infrastructure generates its test framework binding into it, which needs 'Tests' to be partial.")]
    [InlineData(
        "public class Outer { public partial class Tests : PageTest { [TestMethod] public void Test() { } } }",
        "E2E005", "'Tests' has test methods, so the test infrastructure generates its test framework binding into it, which needs 'Outer' to be partial.")]
    [InlineData(
        "public partial class Base : PageTest { [TestMethod] public void Test() { } } public class Tests : Base { }",
        "E2E005", "'Tests' has test methods, so the test infrastructure generates its test framework binding into it, which needs 'Tests' to be partial.")]
    [InlineData(
        "public partial class Tests<TApp> : PageTest<TApp> { [TestMethod] public void Test() { } }",
        "E2E011", "'Tests' has test methods, but the test framework can't create a generic class to run them.")]
    [InlineData(
        "public partial class Outer<T> { public partial class Tests : PageTest { [TestMethod] public void Test() { } } }",
        "E2E011", "'Tests' has test methods, but the test framework can't create a generic class to run them.")]
    [InlineData(
        "[AppConfiguration(\"Key\", \"value\")] public partial class Tests : PageTest { [TestMethod] public void Test() { } }",
        "E2E006", "[AppConfiguration] configures the test's app, but 'Tests' has no app")]
    [InlineData(
        "public partial class Tests : ContextTest { [DedicatedApp] [TestMethod] public void Test() { } }",
        "E2E006", "[DedicatedApp] configures the test's app, but 'Tests' has no app")]
    [InlineData(
        "[AppEnvironment(\"Testing\")] public partial class Tests : PageTest { [TestMethod] public void Test() { } }",
        "E2E006", "[AppEnvironment] configures the test's app, but 'Tests' has no app")]
    [InlineData(
        "public sealed class MarkerAttribute : TestOptionAttribute { public override void Apply(TestOptions options, UITestCase testCase) { } } [Marker] public partial class Tests : BrowserTest { [TestMethod] public void Test() { } }",
        "E2E007", "[Marker] has no effect on 'Tests'")]
    [InlineData(
        "public partial class Tests : PageTest<App> { [TestMethod] [AppContextSwitch(\"Switch\", FromParameter = \"enabled\")] public void Test(bool isEnabled) { } }",
        "E2E008", "[AppContextSwitch] takes its value from parameter 'enabled', but test method 'Test' has no parameter")]
    [InlineData(
        "public abstract class Base : PageTest<App> { [TestMethod] public void Inherited() { } } [AppConfiguration(\"Key\", FromParameter = \"mode\")] public partial class Tests : Base { [TestMethod] public void Own(string mode) { } }",
        "E2E008", "[AppConfiguration] takes its value from parameter 'mode', but test method 'Inherited' has no parameter")]
    [InlineData(
        "[AppConfiguration(\"Key\", FromParameter = \"mode\")] public abstract class Base : PageTest<App> { } public partial class Tests : Base { [TestMethod] public void Test() { } }",
        "E2E008", "[AppConfiguration] takes its value from parameter 'mode', but test method 'Test' has no parameter")]
    [InlineData(
        "[assembly: AppConfiguration(\"Key\", FromParameter = \"mode\")] public partial class Tests : PageTest<App> { [TestMethod] public void Test() { } }",
        "E2E008", "[AppConfiguration] takes its value from parameter 'mode', but test method 'Test' has no parameter")]
    [InlineData(
        "public partial class Tests : PageTest<App> { [TestMethod] [AppConfiguration(\"Key\", \"value\", FromParameter = nameof(value))] public void Test(string value) { } }",
        "E2E009", "[AppConfiguration] needs either a value or FromParameter, but not both")]
    [InlineData(
        "[AppConfiguration(\"Key\")] public partial class Tests : PageTest<App> { [TestMethod] public void Test() { } }",
        "E2E009", "[AppConfiguration] needs either a value or FromParameter, but not both")]
    [InlineData(
        "public partial class Tests : PageTest<App> { [TestMethod] [AppContextSwitch(\"Switch\", FromParameter = nameof(mode))] public void Test(string mode) { } }",
        "E2E010", "[AppContextSwitch] needs a bool value, but parameter 'mode' of test method 'Test' is a string")]
    [InlineData(
        "public partial class Tests : PageTest<App> { [TestInitialize] public void Setup() { } [TestMethod] public void Test() { } }",
        "E2E013", "'Tests' has a [TestInitialize] method, but the test infrastructure generates the [TestInitialize] method of 'Tests'")]
    [InlineData(
        "public partial class Tests : PageTest<App> { [TestCleanup] public void Teardown() { } [TestMethod] public void Test() { } }",
        "E2E013", "'Tests' has a [TestCleanup] method, but the test infrastructure generates the [TestCleanup] method of 'Tests'")]
    [InlineData(
        "public abstract class Base : PageTest<App> { [TestInitialize] public void Setup() { } } public partial class Tests : Base { [TestMethod] public void Test() { } }",
        "E2E014", "'Setup' is a [TestInitialize] method of base class 'Base', which MSTest runs before the test infrastructure starts the test")]
    public async Task ReportsDeclarationsThatTheTestInfrastructureIgnoresOrRejects(string declarations, string id, string message)
    {
        var diagnostics = await GetAnalyzerDiagnosticsAsync(declarations);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(id, diagnostic.Id);
        Assert.StartsWith(message, diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("Microsoft.Playwright.MSTest")]
    [InlineData("Microsoft.Playwright.MSTest.v4")]
    public async Task ReportsAReferenceToPlaywrightsTestBaseClasses(string assemblyName)
    {
        var playwrightTestFramework = CSharpCompilation.Create(assemblyName).ToMetadataReference();

        var diagnostics = await GetAnalyzerDiagnosticsAsync("public partial class Tests : PageTest { [TestMethod] public void Test() { } }", playwrightTestFramework);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("E2E012", diagnostic.Id);
        Assert.StartsWith($"The project references {assemblyName}, whose base classes", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task DoesNotReportTheGeneratedTestInitializeAndTestCleanupMethods()
    {
        CSharpGeneratorDriver.Create(new UITestGenerator()).RunGeneratorsAndUpdateCompilation(
            CreateCompilation("public partial class Tests : PageTest<App> { [TestMethod] public void Test() { } }"),
            out var compilation,
            out _,
            TestContext.Current.CancellationToken);

        var diagnostics = await compilation
            .WithAnalyzers([new TestClassAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
    }

    private static async Task<ImmutableArray<Diagnostic>> GetAnalyzerDiagnosticsAsync(string declarations, params MetadataReference[] references)
    {
        return await CreateCompilation(declarations)
            .AddReferences(references)
            .WithAnalyzers([new TestClassAnalyzer()])
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
    }

    private static Compilation CreateCompilation(string declarations)
        => StartupHookGeneratorTests.CreateCompilationWithLibrary($$"""
            using Microsoft.AspNetCore.Components.Testing;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            {{declarations}}

            public class App { }
            """);
}
