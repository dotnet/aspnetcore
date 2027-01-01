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

    private static async Task<ImmutableArray<Diagnostic>> GetAnalyzerDiagnosticsAsync(string declarations)
    {
        return await CreateCompilation(declarations)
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
