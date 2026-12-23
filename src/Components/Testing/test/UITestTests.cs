// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class UITestTests
{
    [Fact]
    public async Task DisposeAsync_DisposesRegisteredResourcesInReverseOrder()
    {
        var disposalOrder = new List<int>();
        var test = new TestUITest();
        test.Register(new TestAsyncDisposable(() => disposalOrder.Add(1)));
        test.Register(new TestAsyncDisposable(() => disposalOrder.Add(2)));

        await ((IAsyncDisposable)test).DisposeAsync();

        Assert.Equal([2, 1], disposalOrder);
    }

    [Fact]
    public async Task DisposeAsync_AttemptsAllRegisteredResourcesWhenDisposalFails()
    {
        var disposalOrder = new List<int>();
        var test = new TestUITest();
        test.Register(new TestAsyncDisposable(() => disposalOrder.Add(1)));
        test.Register(new TestAsyncDisposable(() => throw new InvalidOperationException("Failed to dispose.")));
        test.Register(new TestAsyncDisposable(() => disposalOrder.Add(3)));

        var exception = await Assert.ThrowsAsync<AggregateException>(
            async () => await ((IAsyncDisposable)test).DisposeAsync());

        Assert.Equal([3, 1], disposalOrder);
        Assert.IsType<InvalidOperationException>(Assert.Single(exception.InnerExceptions));
    }

    [Fact]
    public void TestCase_IsTheBindingsTestMethodAndArguments()
    {
        var test = new TestUITest { TestMethod = typeof(TestUITest).GetMethod(nameof(TestUITest.DataDrivenTest))!, TestArguments = [true, "row"] };

        Assert.Equal(nameof(TestUITest.DataDrivenTest), test.RunningTest.Method.Name);
        Assert.True(test.RunningTest.GetArgument<bool>("isEnabled"));
        Assert.Equal("row", test.RunningTest.GetArgument<string>("name"));
    }

    [Fact]
    public void GetArgument_UnknownParameter_FailsClearly()
    {
        var test = new TestUITest { TestMethod = typeof(TestUITest).GetMethod(nameof(TestUITest.DataDrivenTest))!, TestArguments = [true, "row"] };

        var exception = Assert.Throws<InvalidOperationException>(() => test.RunningTest.GetArgument<bool>("unknown"));

        Assert.Contains("has no parameter named 'unknown'", exception.Message);
    }

    [Fact]
    public void TestCase_WithoutABinding_FailsClearly()
    {
        var test = new UnboundUITest();

        var exception = Assert.Throws<InvalidOperationException>(() => test.RunningTest);

        Assert.Contains("isn't bound to a test framework", exception.Message);
    }

    [Fact]
    public void FindTestMethod_FindsTheOnlyTestMethodWithTheName()
    {
        var method = TestFrameworkBinding.FindTestMethod(typeof(TestUITest), nameof(TestUITest.DataDrivenTest), [true, "row"], typeof(TestMarkerAttribute));

        Assert.Equal(typeof(TestUITest).GetMethod(nameof(TestUITest.DataDrivenTest)), method);
    }

    [Theory]
    [InlineData(new object[0], 0)]
    [InlineData(new object[] { 1 }, 1)]
    public void FindTestMethod_ChoosesTheOverloadThatTakesTheArgumentCount(object[] arguments, int parameterCount)
    {
        var method = TestFrameworkBinding.FindTestMethod(typeof(TestUITest), nameof(TestUITest.OverloadedTest), arguments, typeof(TestMarkerAttribute));

        Assert.Equal(parameterCount, method.GetParameters().Length);
    }

    [Theory]
    [InlineData(1, typeof(int))]
    [InlineData("one", typeof(string))]
    public void FindTestMethod_ChoosesTheOverloadThatTakesTheArgumentTypes(object argument, Type parameterType)
    {
        var method = TestFrameworkBinding.FindTestMethod(typeof(TestUITest), nameof(TestUITest.TypedTest), [argument], typeof(TestMarkerAttribute));

        Assert.Equal(parameterType, Assert.Single(method.GetParameters()).ParameterType);
    }

    [Fact]
    public void FindTestMethod_IgnoresMethodsThatArentTestMethods()
    {
        var method = TestFrameworkBinding.FindTestMethod(typeof(TestUITest), nameof(TestUITest.PartlyTestMethod), [], typeof(TestMarkerAttribute));

        Assert.Equal(typeof(DerivedTestMarkerAttribute), method.GetCustomAttribute<TestMarkerAttribute>()!.GetType());
    }

    [Fact]
    public void FindTestMethod_FailsClearlyWhenTheArgumentsDontChooseAnOverload()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => TestFrameworkBinding.FindTestMethod(typeof(TestUITest), nameof(TestUITest.TypedTest), [1.5], typeof(TestMarkerAttribute)));

        Assert.Contains("Could not find a single test method named 'TypedTest'", exception.Message);
    }

    [Fact]
    public async Task Lifecycle_InitializesAndCleansUpOnce()
    {
        var test = new TestUITest();

        await TestFrameworkBinding.InitializeAsync(test);
        await TestFrameworkBinding.InitializeAsync(test);
        await TestFrameworkBinding.CleanupAsync(test);
        await TestFrameworkBinding.CleanupAsync(test);

        Assert.Equal(1, test.InitializeCount);
        Assert.Equal(1, test.CleanupCount);
    }

    [Fact]
    public async Task Lifecycle_CleansUpAfterAFailedInitialization()
    {
        var test = new TestUITest { FailInitialization = true };

        await Assert.ThrowsAsync<InvalidOperationException>(() => TestFrameworkBinding.InitializeAsync(test));
        await TestFrameworkBinding.CleanupAsync(test);

        Assert.Equal(1, test.CleanupCount);
    }

    [Fact]
    public async Task Lifecycle_DoesNotCleanUpATestThatDidNotInitialize()
    {
        var test = new TestUITest();

        await TestFrameworkBinding.CleanupAsync(test);

        Assert.Equal(0, test.CleanupCount);
    }

    [Theory]
    [InlineData(TestOutcome.Passed, false)]
    [InlineData(TestOutcome.Skipped, false)]
    [InlineData(TestOutcome.Failed, true)]
    [InlineData(TestOutcome.NotCompleted, true)]
    public void Artifacts_AreKeptUnlessTheTestPassedOrWasSkipped(TestOutcome outcome, bool expected)
    {
        var test = new TestUITest { Outcome = outcome };

        Assert.Equal(expected, test.ShouldSaveArtifacts);
    }

    [Fact]
    public async Task Artifacts_AreKeptWhenCleanupFailsAPassingTest()
    {
        var test = new TestUITest { Outcome = TestOutcome.Passed, FailCleanup = true };
        await TestFrameworkBinding.InitializeAsync(test);

        await Assert.ThrowsAsync<InvalidOperationException>(() => TestFrameworkBinding.CleanupAsync(test));

        Assert.True(test.ShouldSaveArtifacts);
    }

    [Fact]
    public void Artifacts_WithoutABinding_FailClearly()
    {
        var test = new UnboundUITest();

        var exception = Assert.Throws<InvalidOperationException>(() => test.ShouldSaveArtifacts);

        Assert.Contains("isn't bound to a test framework", exception.Message);
    }

    [Fact]
    public async Task ContextTest_StartsItsServerWithTheTestsCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var test = new ServerTest(cancellation.Token);

        await Assert.ThrowsAsync<ServerStartedException>(test.CreateContextForTestAsync);

        Assert.Equal(cancellation.Token, test.StartedWith);
    }

    [AttributeUsage(AttributeTargets.Method)]
    private class TestMarkerAttribute : Attribute;

    private sealed class DerivedTestMarkerAttribute : TestMarkerAttribute;

    private sealed class UnboundUITest : UITest
    {
        public bool ShouldSaveArtifacts => ArtifactManager.ShouldSaveArtifacts();

        public UITestCase RunningTest => TestCase;
    }

    private sealed class TestUITest : UITest, ITestFrameworkBinding
    {
        public bool ShouldSaveArtifacts => ArtifactManager.ShouldSaveArtifacts();

        public UITestCase RunningTest => TestCase;

        public int InitializeCount { get; private set; }

        public int CleanupCount { get; private set; }

        public bool FailInitialization { get; init; }

        public bool FailCleanup { get; init; }

        public MethodInfo TestMethod { get; init; } = typeof(TestUITest).GetMethod(nameof(PartlyTestMethod), [])!;

        public IReadOnlyList<object> TestArguments { get; init; } = [];

        public TestOutcome Outcome { get; init; } = TestOutcome.Passed;

        CancellationToken ITestFrameworkBinding.TestCancellation => CancellationToken.None;

        TextWriter ITestFrameworkBinding.Output { get; } = new StringWriter();

        [TestMarker]
        public void DataDrivenTest(bool isEnabled, string name)
        {
        }

        [TestMarker]
        public void OverloadedTest()
        {
        }

        [TestMarker]
        public void OverloadedTest(int value)
        {
        }

        [TestMarker]
        public void TypedTest(int value)
        {
        }

        [TestMarker]
        public void TypedTest(string value)
        {
        }

        public void PartlyTestMethod(int value)
        {
        }

        [DerivedTestMarker]
        public void PartlyTestMethod()
        {
        }

        public T Register<T>(T disposable) where T : IAsyncDisposable
            => RegisterForDisposal(disposable);

        public void AddResultFile(string path)
        {
        }

        protected internal override async Task InitializeCoreAsync()
        {
            await base.InitializeCoreAsync();
            InitializeCount++;
            if (FailInitialization)
            {
                throw new InvalidOperationException("Initialization failed.");
            }
        }

        protected internal override async Task CleanupCoreAsync()
        {
            CleanupCount++;
            await base.CleanupCoreAsync();
            if (FailCleanup)
            {
                throw new InvalidOperationException("Cleanup failed.");
            }
        }
    }

    private sealed class ServerTest(CancellationToken testCancellation) : ContextTest<ServerTest>, ITestFrameworkBinding
    {
        public CancellationToken StartedWith { get; private set; }

        MethodInfo ITestFrameworkBinding.TestMethod => typeof(ServerTest).GetMethod(nameof(CreateContextForTestAsync))!;

        IReadOnlyList<object> ITestFrameworkBinding.TestArguments => [];

        TestOutcome ITestFrameworkBinding.Outcome => TestOutcome.NotCompleted;

        CancellationToken ITestFrameworkBinding.TestCancellation => testCancellation;

        TextWriter ITestFrameworkBinding.Output { get; } = new StringWriter();

        public Task CreateContextForTestAsync() => CreateContextAsync();

        void ITestFrameworkBinding.AddResultFile(string path)
        {
        }

        // Stops the test before it starts a server and opens a browser context.
        protected override Task<ServerInstance> StartServerAsync(ServerStartOptions options, CancellationToken cancellationToken = default)
        {
            StartedWith = cancellationToken;
            throw new ServerStartedException();
        }
    }

    private sealed class ServerStartedException : Exception;

    private sealed class TestAsyncDisposable(Action dispose) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            dispose();
            return ValueTask.CompletedTask;
        }
    }
}
