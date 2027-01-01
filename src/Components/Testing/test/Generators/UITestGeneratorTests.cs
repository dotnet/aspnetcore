// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Microsoft.AspNetCore.Components.Testing.Tests.Generators;

public class UITestGeneratorTests
{
    [Fact]
    public void BindsAMarkedTestClass_AndAddsTestClass()
    {
        var generated = GenerateAndCompile("""
            namespace Tests;

            [UITest] public partial class CounterTests : PageTest { [TestMethod] public void Test() { } }
            """);

        var (hintName, source) = Assert.Single(generated);
        Assert.Equal("Tests.CounterTests.UITest.g.cs", hintName);
        Assert.Contains("[global::Microsoft.AspNetCore.Components.Testing.Generated.UITestClass]", source);
        Assert.Contains("partial class CounterTests : global::Microsoft.AspNetCore.Components.Testing.Infrastructure.ITestFrameworkBinding", source);
        Assert.Contains("public global::Microsoft.VisualStudio.TestTools.UnitTesting.TestContext TestContext { get; set; }", source);
    }

    [Fact]
    public void DeclaresNoOtherPropertyNamedLikeTestContext()
    {
        // MSTest rejects a test class (UTA031) with another property whose name ends with TestContext.
        var compilation = Run("[UITest] public partial class CounterTests : PageTest { [TestMethod] public void Test() { } }").Compilation;

        var properties = compilation.GetTypeByMetadataName("CounterTests")!.GetMembers().OfType<IPropertySymbol>();
        Assert.Equal("TestContext", Assert.Single(properties, property => property.Name.EndsWith("TestContext", StringComparison.Ordinal)).Name);
    }

    [Fact]
    public void KeepsTheClassesOwnTestClassAttribute()
    {
        var (_, source) = Assert.Single(GenerateAndCompile("""
            [TestClass] [UITest] public partial class CounterTests : PageTest { [TestMethod] public void Test() { } }
            """));

        Assert.DoesNotContain("TestClass]", source);
        Assert.Contains("ITestFrameworkBinding", source);
    }

    [Fact]
    public void UsesTheClassesOwnTestContextProperty()
    {
        var (_, source) = Assert.Single(GenerateAndCompile("""
            [UITest]
            public partial class CounterTests : PageTest
            {
                public TestContext TestContext { get; set; }

                [TestMethod] public void Test() { }
            }
            """));

        Assert.DoesNotContain("TestContext TestContext", source);
    }

    [Fact]
    public void BindsTheFirstTestClassOfAChain_AndAddsTestClassToTheOthers()
    {
        var generated = GenerateAndCompile("""
            public abstract class Base : PageTest { [TestMethod] public void Inherited() { } }
            [UITest] public partial class First : Base { }
            [UITest] public partial class Second : First { [TestMethod] public void Own() { } }
            """);

        Assert.Equal(["First.UITest.g.cs", "Second.UITest.g.cs"], generated.Select(file => file.HintName).Order());
        Assert.Contains("ITestFrameworkBinding", generated.Single(file => file.HintName == "First.UITest.g.cs").Source);
        var second = generated.Single(file => file.HintName == "Second.UITest.g.cs").Source;
        Assert.DoesNotContain("ITestFrameworkBinding", second);
        Assert.Contains("TestClass]", second);
    }

    [Fact]
    public void BindsANestedTestClass()
    {
        var (hintName, source) = Assert.Single(GenerateAndCompile("""
            namespace Tests
            {
                public partial class Outer
                {
                    public partial record Inner
                    {
                        [UITest] public partial class CounterTests : PageTest { [TestMethod] public void Test() { } }
                    }
                }
            }
            """));

        Assert.Equal("Tests.Outer.Inner.CounterTests.UITest.g.cs", hintName);
        Assert.Contains("partial record Inner", source);
    }

    [Fact]
    public void BindsAClassWithSeveralPartialDeclarationsOnce()
    {
        var generated = GenerateAndCompile("""
            [UITest] public partial class CounterTests : PageTest { [TestMethod] public void Test() { } }
            public partial class CounterTests : System.IDisposable { public void Dispose() { } }
            """);

        Assert.Single(generated);
    }

    [Fact]
    public void AddsTheGeneratedTestClassAttributeOnce_WhenAClassNeedsIt()
    {
        var withoutTestClass = Run("""
            [UITest] public partial class First : PageTest { [TestMethod] public void Test() { } }
            [UITest] public partial class Second : PageTest { [TestMethod] public void Test() { } }
            """);
        var withTestClass = Run("[TestClass] [UITest] public partial class CounterTests : PageTest { [TestMethod] public void Test() { } }");

        var (_, source) = Assert.Single(withoutTestClass.All, file => file.HintName == TestClassAttributeHintName);
        Assert.Contains("internal sealed class UITestClassAttribute : global::Microsoft.VisualStudio.TestTools.UnitTesting.TestClassAttribute", source);
        Assert.Contains("GetFailureToReport(failure)", source);
        Assert.DoesNotContain(withTestClass.All, file => file.HintName == TestClassAttributeHintName);
    }

    [Theory]
    [InlineData("public partial class CounterTests : PageTest { [TestMethod] public void Test() { } }")]
    [InlineData("[UITest] public partial class Helper : PageTest { }")]
    [InlineData("[UITest] public abstract partial class Base : PageTest { [TestMethod] public void Test() { } }")]
    [InlineData("[UITest] public class CounterTests : PageTest { [TestMethod] public void Test() { } }")]
    [InlineData("[UITest] public partial class CounterTests<TApp> : PageTest<TApp> { [TestMethod] public void Test() { } }")]
    [InlineData("[UITest] public partial class CounterTests { [TestMethod] public void Test() { } }")]
    [InlineData("[TestClass] [UITest] public partial class Base : PageTest { [TestMethod] public void Test() { } } [TestClass] [UITest] public partial class CounterTests : Base { }")]
    public void LeavesOtherClassesAlone(string declarations)
    {
        var generated = Generate(declarations).Where(file => file.HintName != "Base.UITest.g.cs");

        Assert.Empty(generated);
    }

    private const string TestClassAttributeHintName = "UITestClassAttribute.g.cs";

    private static (string HintName, string Source)[] Generate(string declarations)
        => Run(declarations).Generated;

    // Generates the bindings, and checks that the test assembly compiles with them.
    private static (string HintName, string Source)[] GenerateAndCompile(string declarations)
    {
        var (generated, _, compilation) = Run(declarations);
        Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        return generated;
    }

    // The generated files of the classes, and all generated files, which include the generated [TestClass].
    private static ((string HintName, string Source)[] Generated, (string HintName, string Source)[] All, Compilation Compilation) Run(string declarations)
    {
        var compilation = StartupHookGeneratorTests.CreateCompilationWithLibrary($$"""
            using Microsoft.AspNetCore.Components.Testing;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            {{declarations}}
            """);

        CSharpGeneratorDriver.Create(new UITestGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _, TestContext.Current.CancellationToken);
        var all = output.SyntaxTrees
            .Skip(compilation.SyntaxTrees.Length)
            .Select(tree => (Path.GetFileName(tree.FilePath), tree.GetText(TestContext.Current.CancellationToken).ToString()))
            .ToArray();
        return (all.Where(file => file.Item1 != TestClassAttributeHintName).ToArray(), all, output);
    }
}
