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
    [InlineData("[UITest] public partial class Tests : PageTest { [TestMethod] public void Test() { } }")]
    [InlineData("public abstract class Tests : PageTest { [TestMethod] public void Test() { } }")]
    [InlineData("public class Tests : PageTest { }")]
    [InlineData("[UITest] public partial class Base : PageTest { [TestMethod] public void Test() { } } [TestClass] public class Tests : Base { }")]
    [InlineData("public partial class Outer { [UITest] public partial class Tests : PageTest { [TestMethod] public void Test() { } } }")]
    [InlineData("public abstract class Base<TApp> : PageTest<TApp> { [TestMethod] public void Test() { } } [UITest] public partial class Tests : Base<App> { }")]
    [InlineData("[UITest] public partial class Base : PageTest { [TestMethod] public void Test() { } } [UITest] public partial class Tests : Base { [TestInitialize] public void Setup() { } [TestCleanup] public void Teardown() { } }")]
    [InlineData("public abstract class Base : PageTest<App> { [TestCleanup] public void Teardown() { } } [UITest] public partial class Tests : Base { [TestMethod] public void Test() { } }")]
    [InlineData("[UITest] public partial class Tests : PageTest<App> { [ServerConfiguration(\"Key\", \"value\")] [DedicatedServer] [TestMethod] public void Test() { } }")]
    [InlineData("[ServerConfiguration(\"Key\", \"value\")] public abstract class Base<TApp> : PageTest<TApp> { } [UITest] public partial class Tests : Base<App> { [TestMethod] public void Test() { } }")]
    [InlineData("public sealed class MarkerAttribute : TestOptionAttribute { public override void Apply(TestOptions options, UITestCase testCase) { } } [Marker] [UITest] public partial class Tests : PageTest { [TestMethod] public void Test() { } }")]
    [InlineData("[UITest] public partial class Tests : PageTest<App> { [TestMethod] [AppContextSwitch(\"Switch\", FromParameter = nameof(isEnabled))] public void Test(bool isEnabled) { } }")]
    [InlineData("[ServerConfiguration(\"Key\", FromParameter = \"mode\")] [UITest] public partial class Tests : PageTest<App> { [TestMethod] public void A(string mode) { } [TestMethod] public void B(int mode) { } }")]
    [InlineData("[ServerEnvironment(\"Testing\")] [UITest] public partial class Tests : PageTest<App> { [TestMethod] public void Test() { } }")]
    [InlineData("[assembly: ServerConfiguration(\"Key\", \"value\")] [UITest] public partial class Tests : PageTest { [TestMethod] public void Test() { } }")]
    public async Task NoDiagnostics_WhenTheTestInfrastructureAppliesTheDeclarations(string declarations)
    {
        var diagnostics = await GetAnalyzerDiagnosticsAsync(declarations);
        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(
        "public partial class Tests : PageTest { [TestMethod] public void Test() { } }",
        "E2E005", "'Tests' has test methods, but without [UITest] they don't run with the test infrastructure.")]
    [InlineData(
        "[TestClass] public partial class Tests : PageTest { [TestMethod] public void Test() { } }",
        "E2E005", "'Tests' has test methods, but without [UITest] they don't run with the test infrastructure.")]
    [InlineData(
        "public abstract class Base : PageTest<App> { [DataTestMethod] public void Test() { } } public partial class Tests : Base { }",
        "E2E005", "'Tests' has test methods, but without [UITest] they don't run with the test infrastructure.")]
    [InlineData(
        "[UITest] public partial class Base : PageTest { [TestMethod] public void Test() { } } public class Tests : Base { }",
        "E2E005", "'Tests' has test methods, but without [UITest] they don't run with the test infrastructure.")]
    [InlineData(
        "public partial class Tests : PageTest<App> { [TestInitialize] public void Setup() { } [TestMethod] public void Test() { } }",
        "E2E005", "'Tests' has test methods, but without [UITest] they don't run with the test infrastructure.")]
    [InlineData(
        "[UITest] public class Tests : PageTest { [TestMethod] public void Test() { } }",
        "E2E005", "'Tests' is marked with [UITest], so the test infrastructure generates its test framework binding into it, which needs 'Tests' to be partial.")]
    [InlineData(
        "[TestClass] [UITest] public class Tests : PageTest { [TestMethod] public void Test() { } }",
        "E2E005", "'Tests' is marked with [UITest], so the test infrastructure generates its test framework binding into it, which needs 'Tests' to be partial.")]
    [InlineData(
        "public class Outer { [UITest] public partial class Tests : PageTest { [TestMethod] public void Test() { } } }",
        "E2E005", "'Tests' is marked with [UITest], so the test infrastructure generates its test framework binding into it, which needs 'Outer' to be partial.")]
    [InlineData(
        "[UITest] public partial class Base : PageTest { [TestMethod] public void Test() { } } [UITest] public class Tests : Base { }",
        "E2E005", "'Tests' is marked with [UITest], so the test infrastructure generates its test framework binding into it, which needs 'Tests' to be partial.")]
    [InlineData(
        "[UITest] public partial class Tests<TApp> : PageTest<TApp> { [TestMethod] public void Test() { } }",
        "E2E011", "'Tests' has test methods, but the test framework can't create a generic class to run them.")]
    [InlineData(
        "public partial class Tests<TApp> : PageTest<TApp> { [TestMethod] public void Test() { } }",
        "E2E011", "'Tests' has test methods, but the test framework can't create a generic class to run them.")]
    [InlineData(
        "public partial class Outer<T> { [UITest] public partial class Tests : PageTest { [TestMethod] public void Test() { } } }",
        "E2E011", "'Tests' has test methods, but the test framework can't create a generic class to run them.")]
    [InlineData(
        "[ServerConfiguration(\"Key\", \"value\")] [UITest] public partial class Tests : PageTest { [TestMethod] public void Test() { } }",
        "E2E006", "[ServerConfiguration] configures the test's server, but 'Tests' has no app")]
    [InlineData(
        "[UITest] public partial class Tests : ContextTest { [DedicatedServer] [TestMethod] public void Test() { } }",
        "E2E006", "[DedicatedServer] configures the test's server, but 'Tests' has no app")]
    [InlineData(
        "[ServerEnvironment(\"Testing\")] [UITest] public partial class Tests : PageTest { [TestMethod] public void Test() { } }",
        "E2E006", "[ServerEnvironment] configures the test's server, but 'Tests' has no app")]
    [InlineData(
        "[UITest] public partial class Tests : PageTest { [AppContextSwitch(\"Switch\", true)] [TestMethod] public void Test() { } }",
        "E2E006", "[AppContextSwitch] configures the test's server, but 'Tests' has no app")]
    [InlineData(
        "public sealed class MarkerAttribute : TestOptionAttribute { public override void Apply(TestOptions options, UITestCase testCase) { } } [Marker] [UITest] public partial class Tests : BrowserTest { [TestMethod] public void Test() { } }",
        "E2E007", "[Marker] has no effect on 'Tests'")]
    [InlineData(
        "public sealed class MarkerAttribute : TestOptionAttribute { public override void Apply(TestOptions options, UITestCase testCase) { } } [Marker] public abstract class Tests : BrowserTest { }",
        "E2E007", "[Marker] has no effect on 'Tests'")]
    [InlineData(
        "[UITest] public partial class Tests : PageTest<App> { [TestMethod] [AppContextSwitch(\"Switch\", FromParameter = \"enabled\")] public void Test(bool isEnabled) { } }",
        "E2E008", "[AppContextSwitch] takes its value from parameter 'enabled', but test method 'Test' has no parameter")]
    [InlineData(
        "public abstract class Base : PageTest<App> { [TestMethod] public void Inherited() { } } [ServerConfiguration(\"Key\", FromParameter = \"mode\")] [UITest] public partial class Tests : Base { [TestMethod] public void Own(string mode) { } }",
        "E2E008", "[ServerConfiguration] takes its value from parameter 'mode', but test method 'Inherited' has no parameter")]
    [InlineData(
        "[ServerConfiguration(\"Key\", FromParameter = \"mode\")] public abstract class Base : PageTest<App> { } [UITest] public partial class Tests : Base { [TestMethod] public void Test() { } }",
        "E2E008", "[ServerConfiguration] takes its value from parameter 'mode', but test method 'Test' has no parameter")]
    [InlineData(
        "[assembly: ServerConfiguration(\"Key\", FromParameter = \"mode\")] [UITest] public partial class Tests : PageTest<App> { [TestMethod] public void Test() { } }",
        "E2E008", "[ServerConfiguration] takes its value from parameter 'mode', but test method 'Test' has no parameter")]
    [InlineData(
        "[UITest] public partial class Tests : PageTest<App> { [TestMethod] [ServerConfiguration(\"Key\", \"value\", FromParameter = nameof(value))] public void Test(string value) { } }",
        "E2E009", "[ServerConfiguration] needs either a value or FromParameter, but not both")]
    [InlineData(
        "[ServerConfiguration(\"Key\")] [UITest] public partial class Tests : PageTest<App> { [TestMethod] public void Test() { } }",
        "E2E009", "[ServerConfiguration] needs either a value or FromParameter, but not both")]
    [InlineData(
        "[UITest] public partial class Tests : PageTest<App> { [TestMethod] [AppContextSwitch(\"Switch\", FromParameter = nameof(mode))] public void Test(string mode) { } }",
        "E2E010", "[AppContextSwitch] needs a bool value, but parameter 'mode' of test method 'Test' is a string")]
    [InlineData(
        "[UITest] public partial class Tests : PageTest<App> { [TestInitialize] public void Setup() { } [TestMethod] public void Test() { } }",
        "E2E013", "'Tests' has a [TestInitialize] method, but the test infrastructure generates the [TestInitialize] method of 'Tests'")]
    [InlineData(
        "[UITest] public partial class Tests : PageTest<App> { [TestCleanup] public void Teardown() { } [TestMethod] public void Test() { } }",
        "E2E013", "'Tests' has a [TestCleanup] method, but the test infrastructure generates the [TestCleanup] method of 'Tests'")]
    [InlineData(
        "public abstract class Base : PageTest<App> { [TestInitialize] public void Setup() { } } [UITest] public partial class Tests : Base { [TestMethod] public void Test() { } }",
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

        var diagnostics = await GetAnalyzerDiagnosticsAsync("[UITest] public partial class Tests : PageTest { [TestMethod] public void Test() { } }", playwrightTestFramework);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("E2E012", diagnostic.Id);
        Assert.StartsWith($"The project references {assemblyName}, whose base classes", diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task DoesNotReportTheGeneratedTestInitializeAndTestCleanupMethods()
    {
        CSharpGeneratorDriver.Create(new UITestGenerator()).RunGeneratorsAndUpdateCompilation(
            CreateCompilation("[UITest] public partial class Tests : PageTest<App> { [TestMethod] public void Test() { } }"),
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
