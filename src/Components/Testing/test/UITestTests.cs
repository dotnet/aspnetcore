// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Playwright;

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
    public async Task GetFailureToReport_IsTheMessageOfTheChecksAfterTheTest()
    {
        var test = new TestUITest { ReportedFailure = "The app logged 1 unexpected error for the test:" };
        await TestFrameworkBinding.InitializeAsync(test);
        var cleanupFailure = await Assert.ThrowsAnyAsync<Exception>(() => TestFrameworkBinding.CleanupAsync(test));

        // MSTest reports the exception of a cleanup method in an exception of its own.
        var failure = TestFrameworkBinding.GetFailureToReport(new Exception("TestCleanup method TestUITest.__UITestCleanupAsync threw exception.", cleanupFailure));

        Assert.Equal("The app logged 1 unexpected error for the test:", failure?.Message);
        Assert.Null(failure!.StackTrace);
    }

    [Fact]
    public async Task GetFailureToReport_KeepsTheFrameworksMessageForAnotherFailureOfTheCleanup()
    {
        var test = new TestUITest { FailCleanup = true };
        await TestFrameworkBinding.InitializeAsync(test);
        var cleanupFailure = await Assert.ThrowsAsync<InvalidOperationException>(() => TestFrameworkBinding.CleanupAsync(test));

        Assert.Null(TestFrameworkBinding.GetFailureToReport(new Exception("TestCleanup method threw exception.", cleanupFailure)));
    }

    [Fact]
    public void GetFailureToReport_KeepsOtherFailures()
    {
        Assert.Null(TestFrameworkBinding.GetFailureToReport(new Exception("Test method threw exception:", new InvalidOperationException("A check that the test called."))));
        Assert.Null(TestFrameworkBinding.GetFailureToReport(new Exception("TestCleanup method threw exception.", new InvalidOperationException("Cleanup failed."))));
        Assert.Null(TestFrameworkBinding.GetFailureToReport(new InvalidOperationException("The test failed.")));
    }

    [Fact]
    public async Task GetFailureToReport_IsTheMessageOfACheckThatFailedTheTestMethod()
    {
        var check = new PlaywrightException("Locator expected to be visible");
        var test = new TestUITest { Outcome = TestOutcome.Failed, TestException = check };
        await TestFrameworkBinding.InitializeAsync(test);
        await TestFrameworkBinding.CleanupAsync(test);

        var failure = TestFrameworkBinding.GetFailureToReport(new FrameworkFailure(
            $"Test method TestUITest.Test threw exception:{Environment.NewLine}Microsoft.Playwright.PlaywrightException: Locator expected to be visible",
            "   at TestUITest.Test()",
            check));

        Assert.Equal("Locator expected to be visible", failure?.Message);
        Assert.Equal("   at TestUITest.Test()", failure!.StackTrace);
    }

    [Fact]
    public async Task GetFailureToReport_KeepsTheFrameworksMessageForAFailedInitialization()
    {
        var check = new PlaywrightException("The browser didn't start.");
        var test = new TestUITest { Outcome = TestOutcome.Failed, TestException = check, FailInitialization = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() => TestFrameworkBinding.InitializeAsync(test));
        await TestFrameworkBinding.CleanupAsync(test);

        Assert.Null(TestFrameworkBinding.GetFailureToReport(new FrameworkFailure("Initialization method threw exception.", "   at TestUITest.Initialize()", check)));
    }

    [Fact]
    public async Task ReportFailure_OfATestThatFailed_EndsItsFailureMessage_AndDoesNotFailTheCleanup()
    {
        var error = new InvalidOperationException("The counter didn't increment.");
        var test = new TestUITest
        {
            Outcome = TestOutcome.Failed,
            TestException = error,
            ReportedFailure = "The browser logged 1 unexpected error: [error] Boom, with its stack",
            ReportedSummary = "The browser also logged 1 unexpected error during the test:",
        };
        await TestFrameworkBinding.InitializeAsync(test);
        await TestFrameworkBinding.CleanupAsync(test);

        var failure = TestFrameworkBinding.GetFailureToReport(new FrameworkFailure(
            "Test method TestUITest.Test threw exception: System.InvalidOperationException: The counter didn't increment.",
            "   at TestUITest.Test()",
            error));

        Assert.Equal(
            string.Join(
                Environment.NewLine,
                "Test method TestUITest.Test threw exception: System.InvalidOperationException: The counter didn't increment.",
                "",
                "The browser also logged 1 unexpected error during the test:",
                "The test's output has them in full."),
            failure?.Message);
        Assert.Equal("   at TestUITest.Test()", failure!.StackTrace);
        Assert.Contains("The browser logged 1 unexpected error: [error] Boom, with its stack", ((ITestFrameworkBinding)test).Output.ToString());
    }

    [Fact]
    public async Task ReportFailure_FailsATestWhoseMethodPassed_AndTheManifestListsIt()
    {
        var test = new TestUITest
        {
            TestMethod = s_dataDrivenTest,
            TestArguments = [true, Guid.NewGuid().ToString("N")],
            ReportedFailure = "The app logged 1 unexpected error for the test:",
        };
        try
        {
            await TestFrameworkBinding.InitializeAsync(test);
            var failure = await Assert.ThrowsAnyAsync<Exception>(() => TestFrameworkBinding.CleanupAsync(test));
            Assert.Equal("The app logged 1 unexpected error for the test:", failure.Message);

            await ((IAsyncDisposable)test).DisposeAsync();

            using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(test.ArtifactDirectory, "failure.json")));
            var root = manifest.RootElement;
            Assert.Equal("Failed", root.GetProperty("outcome").GetString());
            Assert.Equal("Passed", root.GetProperty("testMethodOutcome").GetString());
            Assert.True(root.GetProperty("cleanupFailed").GetBoolean());
            Assert.Equal("The app logged 1 unexpected error for the test:", Assert.Single(root.GetProperty("reportedFailures").EnumerateArray()).GetString());
        }
        finally
        {
            DeleteDirectory(test.ArtifactDirectory);
        }
    }

    [Fact]
    public void Artifacts_AreInTheDirectoryOfTheTestCase()
    {
        var method = typeof(UITestTests).GetMethod(nameof(Artifacts_AreInTheDirectoryOfTheTestCase))!;

        Assert.Equal(
            "UITestTests.Artifacts_AreInTheDirectoryOfTheTestCase",
            TestArtifacts.GetTestDirectoryName(typeof(UITestTests), method, method.Name, [], attempt: 1));
        Assert.Equal(
            "UITestTests.Artifacts_AreInTheDirectoryOfTheTestCase.attempt-2",
            TestArtifacts.GetTestDirectoryName(typeof(UITestTests), method, method.Name, [], attempt: 2));
    }

    [Fact]
    public void Artifacts_OfEachDataRowAreInADirectoryOfTheirOwn()
    {
        string GetName(params object[] arguments)
            => TestArtifacts.GetTestDirectoryName(typeof(UITestTests), s_dataDrivenTest, nameof(TestUITest.DataDrivenTest), arguments, attempt: 1);

        Assert.Matches("^UITestTests\\.DataDrivenTest-[0-9a-f]{8}$", GetName(true, "row"));
        Assert.Equal(GetName(true, "row"), GetName(true, "row"));
        Assert.NotEqual(GetName(true, "row"), GetName(false, "row"));
        Assert.NotEqual(GetName(new[] { 1, 2 }, "row"), GetName(new[] { 1, 3 }, "row"));
    }

    [Fact]
    public async Task Artifacts_OfAnEarlierRunAreRemovedWhenTheTestStarts()
    {
        var arguments = new object[] { true, Guid.NewGuid().ToString("N") };
        var earlierRun = new TestUITest { TestMethod = s_dataDrivenTest, TestArguments = arguments };
        var earlierRetry = new TestUITest { TestMethod = s_dataDrivenTest, TestArguments = arguments, TestAttempt = 2 };
        var retry = new TestUITest { TestMethod = s_dataDrivenTest, TestArguments = arguments, TestAttempt = 2 };
        try
        {
            foreach (var directory in new[] { earlierRun.ArtifactDirectory, earlierRetry.ArtifactDirectory })
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, "failure.json"), "{}");
            }

            await TestFrameworkBinding.InitializeAsync(retry);

            // A retry clears its own directory, and keeps the artifacts of the earlier attempts.
            Assert.False(Directory.Exists(earlierRetry.ArtifactDirectory));
            Assert.True(File.Exists(Path.Combine(earlierRun.ArtifactDirectory, "failure.json")));

            Directory.CreateDirectory(earlierRetry.ArtifactDirectory);
            await TestFrameworkBinding.InitializeAsync(new TestUITest { TestMethod = s_dataDrivenTest, TestArguments = arguments });

            // The first attempt removes the directories of the earlier run and of its retries.
            Assert.False(Directory.Exists(earlierRun.ArtifactDirectory));
            Assert.False(Directory.Exists(earlierRetry.ArtifactDirectory));
        }
        finally
        {
            DeleteDirectory(earlierRun.ArtifactDirectory);
            DeleteDirectory(earlierRetry.ArtifactDirectory);
        }
    }

    [Fact]
    public async Task Artifacts_OfAFailedTestIncludeAManifestAndATimeline()
    {
        var test = new TestUITest
        {
            TestMethod = s_dataDrivenTest,
            TestArguments = [true, Guid.NewGuid().ToString("N")],
            TestDisplayName = "DataDrivenTest (True, row)",
            Outcome = TestOutcome.Failed,
            TestException = new InvalidOperationException("The counter didn't increment."),
            FailureDetails = { ["configuration"] = "Server" },
        };
        try
        {
            await TestFrameworkBinding.InitializeAsync(test);
            await TestFrameworkBinding.CleanupAsync(test);

            await ((IAsyncDisposable)test).DisposeAsync();

            var manifestPath = Path.Combine(test.ArtifactDirectory, "failure.json");
            var timelinePath = Path.Combine(test.ArtifactDirectory, "timeline.txt");
            using var manifest = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
            var root = manifest.RootElement;
            Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
            Assert.Equal(typeof(TestUITest).FullName, root.GetProperty("test").GetProperty("class").GetString());
            Assert.Equal(nameof(TestUITest.DataDrivenTest), root.GetProperty("test").GetProperty("method").GetString());
            Assert.Equal("DataDrivenTest (True, row)", root.GetProperty("test").GetProperty("displayName").GetString());
            Assert.Equal("True", root.GetProperty("test").GetProperty("arguments")[0].GetString());
            Assert.Equal(1, root.GetProperty("test").GetProperty("attempt").GetInt32());
            Assert.Equal("Failed", root.GetProperty("outcome").GetString());
            Assert.Equal("Failed", root.GetProperty("testMethodOutcome").GetString());
            Assert.False(root.GetProperty("cleanupFailed").GetBoolean());
            Assert.EndsWith("Z", root.GetProperty("startedAt").GetString());
            Assert.Equal(typeof(InvalidOperationException).FullName, root.GetProperty("error").GetProperty("type").GetString());
            Assert.Equal("The counter didn't increment.", root.GetProperty("error").GetProperty("message").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("cleanupError").ValueKind);
            Assert.Empty(root.GetProperty("reportedFailures").EnumerateArray());
            Assert.Equal("Server", root.GetProperty("details").GetProperty("configuration").GetString());
            Assert.Equal(
                [("failure.json", "manifest"), ("timeline.txt", "timeline")],
                root.GetProperty("artifacts").EnumerateArray().Select(artifact => (artifact.GetProperty("path").GetString(), artifact.GetProperty("kind").GetString())));
            var timeline = File.ReadAllText(timelinePath);
            Assert.Contains("test  Started DataDrivenTest (True, row)", timeline);
            Assert.Contains("test  The test method ended: Failed. Cleaning up.", timeline);
            Assert.True(
                timeline.IndexOf("Started DataDrivenTest", StringComparison.Ordinal) < timeline.IndexOf("The test method ended", StringComparison.Ordinal),
                timeline);
            Assert.Equal([manifestPath, timelinePath], test.ResultFiles);
        }
        finally
        {
            DeleteDirectory(test.ArtifactDirectory);
        }
    }

    [Fact]
    public async Task Artifacts_OfATestThatOnlyItsCleanupFailedReportItAsFailed()
    {
        var test = new TestUITest
        {
            TestMethod = s_dataDrivenTest,
            TestArguments = [true, Guid.NewGuid().ToString("N")],
            Outcome = TestOutcome.Passed,
            FailCleanup = true,
        };
        try
        {
            await TestFrameworkBinding.InitializeAsync(test);
            await Assert.ThrowsAsync<InvalidOperationException>(() => TestFrameworkBinding.CleanupAsync(test));

            await ((IAsyncDisposable)test).DisposeAsync();

            using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(test.ArtifactDirectory, "failure.json")));
            var root = manifest.RootElement;
            Assert.Equal("Failed", root.GetProperty("outcome").GetString());
            Assert.Equal("Passed", root.GetProperty("testMethodOutcome").GetString());
            Assert.True(root.GetProperty("cleanupFailed").GetBoolean());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("error").ValueKind);
            Assert.Equal("Cleanup failed.", root.GetProperty("cleanupError").GetProperty("message").GetString());
            Assert.Contains("test  The cleanup failed the test: Cleanup failed.", File.ReadAllText(Path.Combine(test.ArtifactDirectory, "timeline.txt")));
        }
        finally
        {
            DeleteDirectory(test.ArtifactDirectory);
        }
    }

    [Fact]
    public async Task Artifacts_OfAPassedTestLeaveNoDirectory()
    {
        var test = new TestUITest { TestMethod = s_dataDrivenTest, TestArguments = [true, Guid.NewGuid().ToString("N")] };
        await TestFrameworkBinding.InitializeAsync(test);

        // Like the directory of a browser context whose trace the test discards.
        Directory.CreateDirectory(Path.Combine(test.ArtifactDirectory, "context-1"));
        await TestFrameworkBinding.CleanupAsync(test);
        await ((IAsyncDisposable)test).DisposeAsync();

        Assert.False(Directory.Exists(test.ArtifactDirectory));
    }

    [Fact]
    public async Task Lifecycle_CompletesEveryTestAfterItsCleanup_BeforeItDisposesItsResources()
    {
        var steps = new List<string>();
        var test = new TestUITest
        {
            TestMethod = s_dataDrivenTest,
            TestArguments = [true, Guid.NewGuid().ToString("N")],
            OnCleanup = () => steps.Add("cleanup"),
            Complete = completion =>
            {
                steps.Add($"completed (failed: {completion.Failed})");
                return Task.CompletedTask;
            },
        };
        await TestFrameworkBinding.InitializeAsync(test);
        test.Register(new TestAsyncDisposable(() => steps.Add("dispose")));
        await TestFrameworkBinding.CleanupAsync(test);

        await ((IAsyncDisposable)test).DisposeAsync();

        Assert.Equal(["cleanup", "completed (failed: False)", "dispose"], steps);
    }

    [Fact]
    public async Task OnTestCompletedAsync_OfAFailedTest_AddsFilesAndEventsBeforeTheTestDisposesItsResources()
    {
        var steps = new List<string>();
        var test = new TestUITest
        {
            TestMethod = s_dataDrivenTest,
            TestArguments = [true, Guid.NewGuid().ToString("N")],
            Outcome = TestOutcome.Failed,
            TestException = new InvalidOperationException("The counter didn't increment."),
            Complete = async completion =>
            {
                steps.Add($"save (failed: {completion.Failed})");
                completion.AddTimelineEvent("server:App", "Logged by the app", DateTimeOffset.UtcNow);
                await completion.WriteFileAsync("logs/app.txt", "The app's log", "server-log");
            },
        };
        try
        {
            await TestFrameworkBinding.InitializeAsync(test);
            test.Register(new TestAsyncDisposable(() => steps.Add("dispose")));
            await TestFrameworkBinding.CleanupAsync(test);

            await ((IAsyncDisposable)test).DisposeAsync();

            Assert.Equal(["save (failed: True)", "dispose"], steps);
            var logPath = Path.Combine(test.ArtifactDirectory, "logs", "app.txt");
            Assert.Equal("The app's log", File.ReadAllText(logPath));
            Assert.Contains(logPath, test.ResultFiles);
            using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(test.ArtifactDirectory, "failure.json")));
            var log = Assert.Single(manifest.RootElement.GetProperty("artifacts").EnumerateArray(), artifact => artifact.GetProperty("path").GetString() == "logs/app.txt");
            Assert.Equal("server-log", log.GetProperty("kind").GetString());
            Assert.Contains("server:App  Logged by the app", File.ReadAllText(Path.Combine(test.ArtifactDirectory, "timeline.txt")));
        }
        finally
        {
            DeleteDirectory(test.ArtifactDirectory);
        }
    }

    [Fact]
    public async Task OnTestCompletedAsync_OfAPassedTest_KeepsNothing()
    {
        bool? failed = null;
        var test = new TestUITest
        {
            TestMethod = s_dataDrivenTest,
            TestArguments = [true, Guid.NewGuid().ToString("N")],
            Complete = async completion =>
            {
                failed = completion.Failed;
                completion.AddTimelineEvent("server:App", "Logged by the app", DateTimeOffset.UtcNow);
                await completion.WriteFileAsync("app.txt", "The app's log");
            },
        };
        await TestFrameworkBinding.InitializeAsync(test);
        await TestFrameworkBinding.CleanupAsync(test);

        await ((IAsyncDisposable)test).DisposeAsync();

        Assert.False(failed);
        Assert.False(Directory.Exists(test.ArtifactDirectory));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData(".")]
    public async Task WriteFileAsync_OutsideTheArtifactDirectory_FailsClearly(string name)
    {
        ArgumentException failure = null;
        var test = new TestUITest
        {
            TestMethod = s_dataDrivenTest,
            TestArguments = [true, Guid.NewGuid().ToString("N")],
            Outcome = TestOutcome.Failed,
            TestException = new InvalidOperationException("Failed."),
            Complete = async completion => failure = await Assert.ThrowsAsync<ArgumentException>(() => completion.WriteFileAsync(name, "text", cancellationToken: TestContext.Current.CancellationToken)),
        };
        try
        {
            await TestFrameworkBinding.InitializeAsync(test);
            await TestFrameworkBinding.CleanupAsync(test);

            await ((IAsyncDisposable)test).DisposeAsync();

            Assert.StartsWith($"'{name}' isn't a file in the test's artifact directory.", failure.Message);
        }
        finally
        {
            DeleteDirectory(test.ArtifactDirectory);
        }
    }

    [Fact]
    public async Task WriteFileAsync_WithACanceledToken_DoesNotWriteTheFile()
    {
        OperationCanceledException failure = null;
        var test = new TestUITest
        {
            TestMethod = s_dataDrivenTest,
            TestArguments = [true, Guid.NewGuid().ToString("N")],
            Outcome = TestOutcome.Failed,
            TestException = new InvalidOperationException("Failed."),
            Complete = async completion => failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => completion.WriteFileAsync("app.txt", "The app's log", cancellationToken: new CancellationToken(canceled: true))),
        };
        try
        {
            await TestFrameworkBinding.InitializeAsync(test);
            await TestFrameworkBinding.CleanupAsync(test);

            await ((IAsyncDisposable)test).DisposeAsync();

            Assert.NotNull(failure);
            Assert.False(File.Exists(Path.Combine(test.ArtifactDirectory, "app.txt")));
        }
        finally
        {
            DeleteDirectory(test.ArtifactDirectory);
        }
    }

    [Fact]
    public async Task ContextTest_StartsItsServerWithTheTestsCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var test = new ServerTest(cancellation.Token);

        await Assert.ThrowsAsync<ServerStartedException>(test.CreateContextForTestAsync);

        Assert.Equal(cancellation.Token, test.StartedWith);
    }

    private static readonly MethodInfo s_dataDrivenTest = typeof(TestUITest).GetMethod(nameof(TestUITest.DataDrivenTest))!;

    private static void DeleteDirectory(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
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

        public Action OnCleanup { get; init; }

        public Func<TestCompletion, Task> Complete { get; init; }

        public Dictionary<string, string> FailureDetails { get; } = [];

        public List<string> ResultFiles { get; } = [];

        public int InitializeCount { get; private set; }

        public int CleanupCount { get; private set; }

        public bool FailInitialization { get; init; }

        public bool FailCleanup { get; init; }

        public string ReportedFailure { get; init; }

        public string ReportedSummary { get; init; }

        public MethodInfo TestMethod { get; init; } = typeof(TestUITest).GetMethod(nameof(PartlyTestMethod), [])!;

        public IReadOnlyList<object> TestArguments { get; init; } = [];

        public string TestDisplayName { get; init; } = nameof(PartlyTestMethod);

        public int TestAttempt { get; init; } = 1;

        public TestOutcome Outcome { get; init; } = TestOutcome.Passed;

        public Exception TestException { get; init; }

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

        public void AddResultFile(string path) => ResultFiles.Add(path);

        protected override Task OnTestCompletedAsync(TestCompletion completion)
        {
            foreach (var (name, value) in FailureDetails)
            {
                completion.Details[name] = value;
            }

            return Complete?.Invoke(completion) ?? Task.CompletedTask;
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

        // Checks what the test did, as the base classes of a test suite do: what it finds fails a test that passed, and
        // ends the failure message of a test that failed.
        protected internal override async Task CleanupCoreAsync()
        {
            CleanupCount++;
            OnCleanup?.Invoke();
            await base.CleanupCoreAsync();
            if (FailCleanup)
            {
                throw new InvalidOperationException("Cleanup failed.");
            }

            if (ReportedFailure is not null)
            {
                ReportFailure(ReportedFailure, ReportedSummary);
            }
        }
    }

    private sealed class ServerTest(CancellationToken testCancellation) : ContextTest<ServerTest>, ITestFrameworkBinding
    {
        public CancellationToken StartedWith { get; private set; }

        MethodInfo ITestFrameworkBinding.TestMethod => typeof(ServerTest).GetMethod(nameof(CreateContextForTestAsync))!;

        IReadOnlyList<object> ITestFrameworkBinding.TestArguments => [];

        string ITestFrameworkBinding.TestDisplayName => nameof(CreateContextForTestAsync);

        int ITestFrameworkBinding.TestAttempt => 1;

        TestOutcome ITestFrameworkBinding.Outcome => TestOutcome.NotCompleted;

        Exception ITestFrameworkBinding.TestException => null;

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

    // How MSTest reports what failed a test: in an exception of its own, with its message and the stack of what failed.
    private sealed class FrameworkFailure(string message, string stackTrace, Exception failure) : Exception(message, failure)
    {
        public override string StackTrace => stackTrace;
    }

    private sealed class TestAsyncDisposable(Action dispose) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            dispose();
            return ValueTask.CompletedTask;
        }
    }
}
