// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components.Endpoints.DependencyInjection;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Endpoints.Forms;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Components.Endpoints.Tests.TestComponents;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Forms.Mapping;
using Microsoft.AspNetCore.Components.Infrastructure;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Microsoft.AspNetCore.Components.Endpoints;

public class RazorComponentResultTest
{
    [Fact]
    public void RejectsNullParameters()
    {
        Assert.Throws<ArgumentNullException>(() => new RazorComponentResult(typeof(SimpleComponent), (object)null));
        Assert.Throws<ArgumentNullException>(() => new RazorComponentResult(typeof(SimpleComponent), null));
    }

    [Fact]
    public void AcceptsDictionaryParameters()
    {
        var paramsDict = new Dictionary<string, object> { { "First", 123 } };
        var result = new RazorComponentResult(typeof(SimpleComponent), paramsDict);
        Assert.Single(result.Parameters);
        Assert.Equal(123, result.Parameters["First"]);
        Assert.Same(paramsDict, result.Parameters);
    }

    [Fact]
    public void AcceptsObjectParameters()
    {
        var result = new RazorComponentResult(typeof(SimpleComponent), new { Param1 = 123, Param2 = "Another" });
        Assert.Equal(2, result.Parameters.Count);
        Assert.Equal(123, result.Parameters["Param1"]);
        Assert.Equal("Another", result.Parameters["Param2"]);
    }

    [Fact]
    public async Task CanRenderComponentStatically()
    {
        // Arrange
        var result = new RazorComponentResult<SimpleComponent>();
        var httpContext = GetTestHttpContext();
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        // Act
        await result.ExecuteAsync(httpContext);

        // Assert
        Assert.Equal("<h1>Hello from SimpleComponent</h1>", GetStringContent(responseBody));
        Assert.Equal("text/html; charset=utf-8", httpContext.Response.ContentType);
        Assert.Equal(200, httpContext.Response.StatusCode);
    }

    [Fact]
    public async Task ResponseIncludesStatusCodeAndContentTypeAndHtml()
    {
        // Arrange
        var result = new RazorComponentResult<SimpleComponent>
        {
            StatusCode = 123,
            ContentType = "application/test-content-type",
        };
        var httpContext = GetTestHttpContext();
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        // Act
        await result.ExecuteAsync(httpContext);

        // Assert
        Assert.Equal("<h1>Hello from SimpleComponent</h1>", GetStringContent(responseBody));
        Assert.Equal("application/test-content-type", httpContext.Response.ContentType);
        Assert.Equal(123, httpContext.Response.StatusCode);
    }

    [Fact]
    public async Task PerformsStreamingRendering()
    {
        // Arrange
        var tcs = new TaskCompletionSource();
        var httpContext = GetTestHttpContext();
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        // Act/Assert 1: Emits the initial pre-quiescent output to the response
        var result = new RazorComponentResult(typeof(StreamingAsyncLoadingComponent),
            PropertyHelper.ObjectToDictionary(new { LoadingTask = tcs.Task }).AsReadOnly());
        var completionTask = result.ExecuteAsync(httpContext);
        await WaitForContentWrittenAsync(responseBody);
        Assert.Equal(
            "<!--bl:X-->Loading task status: WaitingForActivation<!--/bl:X-->",
            MaskComponentIds(GetStringContent(responseBody)));

        // Assert 2: Result task remains incomplete for as long as the component's loading operation remains in flight
        // This keeps the HTTP response open
        await Task.Yield();
        Assert.False(completionTask.IsCompleted);

        // Act/Assert 3: When loading completes, it emits a streaming batch update and completes the response
        tcs.SetResult();
        await completionTask;
        Assert.Equal(
            "<!--bl:X-->Loading task status: WaitingForActivation<!--/bl:X--><blazor-ssr><template blazor-component-id=\"X\">Loading task status: RanToCompletion</template><blazor-ssr-end></blazor-ssr-end></blazor-ssr>",
            MaskComponentIds(GetStringContent(responseBody)));
    }

    [Fact]
    public async Task EmitsEachComponentOnlyOncePerStreamingUpdate_WhenAComponentRendersTwice()
    {
        // Arrange
        var tcs = new TaskCompletionSource();
        var httpContext = GetTestHttpContext();
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        // Act/Assert 1: Emits the initial pre-quiescent output to the response
        var result = new RazorComponentResult(typeof(DoubleRenderingStreamingAsyncComponent),
            PropertyHelper.ObjectToDictionary(new { WaitFor = tcs.Task }).AsReadOnly());
        var completionTask = result.ExecuteAsync(httpContext);
        await WaitForContentWrittenAsync(responseBody);
        Assert.Equal(
            "<!--bl:X-->Loading...<!--/bl:X-->",
            MaskComponentIds(GetStringContent(responseBody)));

        // Act/Assert 2: When loading completes, it emits a streaming batch update with only one copy of the final output,
        // despite the RenderBatch containing two diffs from the component
        tcs.SetResult();
        await completionTask;
        Assert.Equal(
            "<!--bl:X-->Loading...<!--/bl:X--><blazor-ssr><template blazor-component-id=\"X\">Loaded</template><blazor-ssr-end></blazor-ssr-end></blazor-ssr>",
            MaskComponentIds(GetStringContent(responseBody)));
    }

    [Fact]
    public async Task EmitsEachComponentOnlyOncePerStreamingUpdate_WhenAnAncestorAlsoUpdated()
    {
        // Since the HTML rendered for each component also includes all its descendants, we don't
        // want to render output for any component that also has an ancestor in the set of updates
        // (as it would then be output twice)

        // Arrange
        var tcs = new TaskCompletionSource();
        var httpContext = GetTestHttpContext();
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        // Act/Assert 1: Emits the initial pre-quiescent output to the response
        var result = new RazorComponentResult(typeof(StreamingComponentWithChild),
            PropertyHelper.ObjectToDictionary(new { LoadingTask = tcs.Task }).AsReadOnly());
        var completionTask = result.ExecuteAsync(httpContext);
        await WaitForContentWrittenAsync(responseBody);
        var expectedInitialHtml = "<!--bl:X-->[LoadingTask: WaitingForActivation]\n<!--bl:X-->[Child render: 1]\n<!--/bl:X--><!--/bl:X-->";
        Assert.Equal(
            expectedInitialHtml,
            MaskComponentIds(GetStringContent(responseBody)));

        // Act/Assert 2: When loading completes, it emits a streaming batch update in which the
        // child is present only within the parent markup, not as a separate entry
        tcs.SetResult();
        await completionTask;
        Assert.Equal(
            $"{expectedInitialHtml}<blazor-ssr><template blazor-component-id=\"X\">[LoadingTask: RanToCompletion]\n<!--bl:X-->[Child render: 2]\n<!--/bl:X--></template><blazor-ssr-end></blazor-ssr-end></blazor-ssr>",
            MaskComponentIds(GetStringContent(responseBody)));
    }

    [Fact]
    public async Task WaitsForQuiescenceIfPreventStreamingRenderingIsTrue()
    {
        // Arrange
        var tcs = new TaskCompletionSource();
        var httpContext = GetTestHttpContext();
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        // Act/Assert: Doesn't complete until loading finishes
        var result = new RazorComponentResult(typeof(StreamingAsyncLoadingComponent),
            PropertyHelper.ObjectToDictionary(new { LoadingTask = tcs.Task }).AsReadOnly())
        {
            PreventStreamingRendering = true
        };
        var completionTask = result.ExecuteAsync(httpContext);
        await Task.Yield();
        Assert.False(completionTask.IsCompleted);

        // Act/Assert: Does complete when loading finishes
        tcs.SetResult();
        await completionTask;
        Assert.Equal(
            "<!--bl:X-->Loading task status: RanToCompletion<!--/bl:X-->",
            MaskComponentIds(GetStringContent(responseBody)));
    }

    [Fact]
    public async Task SupportsLayouts()
    {
        // Arrange
        var httpContext = GetTestHttpContext();
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        // Act
        await new RazorComponentResult(typeof(ComponentWithLayout)).ExecuteAsync(httpContext);

        // Assert
        Assert.Equal($"[TestParentLayout with content: [TestLayout with content: Page\n]\n]\n", GetStringContent(responseBody));
    }

    [Fact]
    public async Task OnNavigationBeforeResponseStarted_Redirects()
    {
        // Arrange
        var httpContext = GetTestHttpContext();

        // Act
        await new RazorComponentResult(typeof(ComponentThatRedirectsSynchronously)).ExecuteAsync(httpContext);

        // Assert
        Assert.Equal("https://test/somewhere/else", httpContext.Response.Headers.Location);
    }

    [Fact]
    public async Task OnNavigationAfterResponseStarted_WithStreamingOff_Throws()
    {
        // Arrange
        var httpContext = GetTestHttpContext();
        var responseMock = new Mock<IHttpResponseFeature>();
        responseMock.Setup(r => r.HasStarted).Returns(true);
        responseMock.Setup(r => r.Headers).Returns(new HeaderDictionary());
        httpContext.Features.Set(responseMock.Object);

        // Act
        var result = new RazorComponentResult(typeof(StreamingComponentThatRedirectsAsynchronously))
        {
            PreventStreamingRendering = true
        };
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => result.ExecuteAsync(httpContext));

        // Assert
        Assert.Contains("A navigation command was attempted during prerendering after the server already started sending the response", ex.Message);
    }

    [Fact]
    public async Task OnNavigationAfterResponseStarted_WithStreamingOn_EmitsCommand()
    {
        // Arrange
        var httpContext = GetTestHttpContext();
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        // Act
        await new RazorComponentResult(typeof(StreamingComponentThatRedirectsAsynchronously)).ExecuteAsync(httpContext);

        // Assert
        var markup = MaskComponentIds(GetStringContent(responseBody));
        Assert.StartsWith(
            "<!--bl:X-->Some output\n<!--/bl:X--><blazor-ssr><template type=\"redirection\">_framework/opaque-redirect?url=",
            markup);
        Assert.EndsWith(
            "</template><blazor-ssr-end></blazor-ssr-end></blazor-ssr>",
            markup);
    }

    [Fact]
    public async Task OnUnhandledExceptionBeforeResponseStarted_Throws()
    {
        // Arrange
        var httpContext = GetTestHttpContext();

        // Act
        var ex = await Assert.ThrowsAsync<InvalidTimeZoneException>(() =>
            new RazorComponentResult(typeof(ComponentThatThrowsSynchronously)).ExecuteAsync(httpContext));

        // Assert
        Assert.Contains("Test message", ex.Message);
    }

    [Fact]
    public async Task OnUnhandledExceptionAfterResponseStarted_WithStreamingOff_Throws()
    {
        // Arrange
        var httpContext = GetTestHttpContext();

        // Act
        var ex = await Assert.ThrowsAsync<InvalidTimeZoneException>(
            () => new RazorComponentResult(typeof(StreamingComponentThatThrowsAsynchronously)) { PreventStreamingRendering = true }
                .ExecuteAsync(httpContext));

        // Assert
        Assert.Contains("Test message", ex.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnUnhandledExceptionAfterResponseStarted_WithStreamingOn_EmitsCommand(bool isDevelopmentEnvironment)
    {
        // Arrange
        var httpContext = GetTestHttpContext(isDevelopmentEnvironment ? Environments.Development : Environments.Production);
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        var expectedResponseExceptionInfo = isDevelopmentEnvironment
            ? "System.InvalidTimeZoneException: Test message with &lt;b&gt;markup&lt;/b&gt;"
            : "There was an unhandled exception on the current request. For more details turn on detailed exceptions by setting &#x27;DetailedErrors: true&#x27; in &#x27;appSettings.Development.json&#x27;";

        // Act
        var ex = await Assert.ThrowsAsync<InvalidTimeZoneException>(
            () => new RazorComponentResult(typeof(StreamingComponentThatThrowsAsynchronously))
                .ExecuteAsync(httpContext));

        // Assert
        Assert.Contains("Test message with <b>markup</b>", ex.Message);
        Assert.Contains(
            $"<!--bl:X-->Some output\n<!--/bl:X--><blazor-ssr><template type=\"error\">{expectedResponseExceptionInfo}",
            MaskComponentIds(GetStringContent(responseBody)));
    }

    [Fact]
    public async Task FirstFlushSectionRecovery_StreamingSiblingDoesNotDeferNestedNonStreamingOutlet()
    {
        var releaseStreaming = new TaskCompletionSource();
        var releaseFallbackStreaming = new TaskCompletionSource();
        var context = GetTestHttpContext();
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "nested-section-recovery"));
        var body = new MemoryStream();
        context.Response.Body = body;
        var completion = new RazorComponentResult(typeof(NonStreamingSectionErrorHost), new
        {
            ReleaseStreaming = releaseStreaming.Task,
            ReleaseFallbackStreaming = releaseFallbackStreaming.Task,
        }).ExecuteAsync(context);
        try
        {
            await WaitForContentWrittenAsync(body);
            Assert.False(completion.IsCompleted);
            Assert.False(releaseStreaming.Task.IsCompleted);
            Assert.False(releaseFallbackStreaming.Task.IsCompleted);
            Assert.Contains("Independent boundary fallback", GetStringContent(body));
            Assert.DoesNotContain("Independent mismatched content", GetStringContent(body));
        }
        finally
        {
            releaseStreaming.TrySetResult();
            releaseFallbackStreaming.TrySetResult();
            await completion.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task StreamingSectionUpdate_UnhandledMismatchPreservesOriginalException()
    {
        var release = new TaskCompletionSource();
        var context = GetTestHttpContext();
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "unhandled-section"));
        var body = new MemoryStream();
        context.Response.Body = body;
        var completion = new RazorComponentResult(typeof(UnhandledStreamingSectionHost), new { Release = release.Task }).ExecuteAsync(context);
        await WaitForContentWrittenAsync(body);

        release.SetResult();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => completion.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Contains("render mode", exception.Message);
        Assert.DoesNotContain("Cannot start a batch", exception.Message);
        Assert.Contains("type=\"error\"", GetStringContent(body));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StreamingSectionUpdate_NonStreamingOutputDefersTemporaryMismatch(bool projected)
    {
        var releaseMismatch = new TaskCompletionSource();
        var releaseCompatible = new TaskCompletionSource();
        var context = GetTestHttpContext();
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "nonstreaming-section"));
        var body = new MemoryStream();
        context.Response.Body = body;
        var completion = new RazorComponentResult(typeof(NonStreamingProviderReplacementHost), new
        {
            ReleaseMismatch = releaseMismatch.Task,
            ReleaseCompatible = releaseCompatible.Task,
            Projected = projected,
        }).ExecuteAsync(context);
        try
        {
            await WaitForContentWrittenAsync(body);
            var renderer = context.RequestServices.GetRequiredService<EndpointHtmlRenderer>();
            await renderer.Dispatcher.InvokeAsync(() => releaseMismatch.SetResult());
            Assert.False(completion.IsCompleted);
            Assert.False(releaseCompatible.Task.IsCompleted);
            Assert.DoesNotContain("Post-flush mismatched content", GetStringContent(body));
            Assert.DoesNotContain("type=\"error\"", GetStringContent(body));
        }
        finally
        {
            releaseMismatch.TrySetResult();
            releaseCompatible.TrySetResult();
            await completion.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Assert.DoesNotContain("type=\"error\"", GetStringContent(body));
    }

    [Fact]
    public async Task StreamingSectionUpdate_FinalMismatchCannotRecoverThroughNonStreamingBoundary()
    {
        var release = new TaskCompletionSource();
        var context = GetTestHttpContext();
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "final-section-validation"));
        var body = new MemoryStream();
        context.Response.Body = body;
        var completion = new RazorComponentResult(typeof(FinalSectionMismatchHost), new { Release = release.Task }).ExecuteAsync(context);
        await WaitForContentWrittenAsync(body);

        release.SetResult();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => completion.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Contains("render mode", exception.Message);
        Assert.Contains("type=\"error\"", GetStringContent(body));
        Assert.DoesNotContain("Hidden fallback", GetStringContent(body));
        Assert.DoesNotContain("Final mismatched content", GetStringContent(body));
    }

    [Fact]
    public async Task FirstFlushSectionRecovery_WaitsForProviderAcrossNonStreamingSiblingCompletion()
    {
        var releaseProvider = new TaskCompletionSource();
        var releaseSibling = new TaskCompletionSource();
        var providerStarted = new TaskCompletionSource();
        var siblingStarted = new TaskCompletionSource();
        var context = GetTestHttpContext();
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "deferred-section-validation"));
        var body = new MemoryStream();
        context.Response.Body = body;
        var completion = new RazorComponentResult(typeof(DeferredSectionRecoveryHost), new
        {
            ReleaseProvider = releaseProvider.Task,
            ReleaseSibling = releaseSibling.Task,
            ProviderStarted = providerStarted,
            SiblingStarted = siblingStarted,
        }).ExecuteAsync(context);
        try
        {
            await providerStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await siblingStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var renderer = context.RequestServices.GetRequiredService<EndpointHtmlRenderer>();
            await renderer.Dispatcher.InvokeAsync(() => releaseSibling.SetResult());
            Assert.False(completion.IsCompleted);
            Assert.Equal(0, body.Length);
            Assert.False(releaseProvider.Task.IsCompleted);

            await renderer.Dispatcher.InvokeAsync(() => releaseProvider.SetResult());
            await completion.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Contains("Compatible recovered content", GetStringContent(body));
            Assert.DoesNotContain("Nested fallback", GetStringContent(body));
            Assert.DoesNotContain("Temporary recovered content", GetStringContent(body));
        }
        finally
        {
            releaseSibling.TrySetResult();
            releaseProvider.TrySetResult();
            await completion.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task StreamingSectionUpdate_ValidatesMismatchBeforeLaterCompatibleProvider()
    {
        var releaseMismatch = new TaskCompletionSource();
        var releaseCompatible = new TaskCompletionSource();
        var context = GetTestHttpContext();
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "streamed-section-validation"));
        var body = new MemoryStream();
        context.Response.Body = body;
        var completion = new RazorComponentResult(typeof(StreamingProviderReplacementHost), new
        {
            ReleaseMismatch = releaseMismatch.Task,
            ReleaseCompatible = releaseCompatible.Task,
        }).ExecuteAsync(context);
        try
        {
            await WaitForContentWrittenAsync(body);
            var renderer = context.RequestServices.GetRequiredService<EndpointHtmlRenderer>();
            await renderer.Dispatcher.InvokeAsync(() => releaseMismatch.SetResult());

            var html = GetStringContent(body);
            Assert.False(completion.IsCompleted);
            Assert.False(releaseCompatible.Task.IsCompleted);
            Assert.Contains("Streamed boundary fallback", html);
            Assert.DoesNotContain("Post-flush mismatched content", html);
            Assert.DoesNotContain("type=\"error\"", html);
        }
        finally
        {
            releaseMismatch.TrySetResult();
            releaseCompatible.TrySetResult();
            await completion.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task StreamingSectionErrorBoundary_AfterInitialFlush_EmitsErrorContentWithoutStreamError()
    {
        var releaseProvider = new TaskCompletionSource();
        var httpContext = GetTestHttpContext();
        httpContext.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "streaming-section"));
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;
        var completion = new RazorComponentResult(typeof(StreamingSectionErrorBoundaryHost), new
        {
            ReleaseProvider = releaseProvider.Task,
        }).ExecuteAsync(httpContext);
        try
        {
            await WaitForContentWrittenAsync(responseBody);
        }
        finally
        {
            releaseProvider.SetResult();
            await completion.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Assert.Contains("Boundary fallback", GetStringContent(responseBody));
        Assert.DoesNotContain("type=\"error\"", GetStringContent(responseBody));
    }

    [Fact]
    public async Task StreamingBatch_UpdatedThenDisposedComponent_EmitsSurvivingUpdateWithoutStreamError()
    {
        Action triggerUpdate = null;
        var releaseProvider = new TaskCompletionSource();
        var httpContext = GetTestHttpContext();
        httpContext.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "streaming-section"));
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;
        var result = new RazorComponentResult(
            typeof(UpdateThenDisposeStreamingHost),
            new { Release = releaseProvider.Task, CaptureUpdate = (Action<Action>)(update => triggerUpdate = update) });
        var completionTask = result.ExecuteAsync(httpContext);
        await WaitForContentWrittenAsync(responseBody);

        try
        {
            var renderer = httpContext.RequestServices.GetRequiredService<EndpointHtmlRenderer>();
            await renderer.Dispatcher.InvokeAsync(triggerUpdate);
            var html = MaskComponentIds(GetStringContent(responseBody));
            Assert.Contains("<template blazor-component-id=\"X\">Surviving update</template>", html);
            Assert.DoesNotContain("type=\"error\"", html);
        }
        finally
        {
            releaseProvider.SetResult();
            await completionTask.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task StreamingSectionUpdate_EmittingAncestorCarriesNonStreamingBoundaryFallback()
    {
        var release = new TaskCompletionSource();
        var context = GetTestHttpContext();
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "section-carried-recovery"));
        var body = new MemoryStream();
        context.Response.Body = body;
        var completion = new RazorComponentResult(typeof(EmittingRecoveryHost), new { Release = release.Task }).ExecuteAsync(context);
        await WaitForContentWrittenAsync(body);
        Assert.Contains("Compatible initial content", GetStringContent(body));
        Assert.DoesNotContain("Carried fallback", GetStringContent(body));

        release.SetResult();
        await completion.WaitAsync(TimeSpan.FromSeconds(10));
        var html = MaskComponentIds(GetStringContent(body));
        Assert.Contains("<template blazor-component-id=\"X\">Ancestor updatedCarried fallback</template>", html);
        Assert.DoesNotContain("Incompatible late content", html);
        Assert.DoesNotContain("type=\"error\"", html);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StreamingSectionUpdate_SkipsBoundaryWhoseReplacementCannotStream(bool streamingAncestor)
    {
        var release = new TaskCompletionSource();
        var context = GetTestHttpContext();
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "section-recovery"));
        var body = new MemoryStream();
        context.Response.Body = body;
        var completion = new RazorComponentResult(
            streamingAncestor ? typeof(StreamingRecoveryHost) : typeof(PostFlushRecoveryHost),
            new { Release = release.Task }).ExecuteAsync(context);
        await WaitForContentWrittenAsync(body);
        Assert.Contains("Compatible initial content", GetStringContent(body));

        release.SetResult();
        if (streamingAncestor)
        {
            await completion.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Contains("<template blazor-component-id=\"X\">Outer fallback</template>", MaskComponentIds(GetStringContent(body)));
            Assert.DoesNotContain("type=\"error\"", GetStringContent(body));
        }
        else
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => completion.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Contains("render mode", exception.Message);
            Assert.Contains("type=\"error\"", GetStringContent(body));
        }

        Assert.DoesNotContain("Inner fallback", GetStringContent(body));
        Assert.DoesNotContain("Incompatible late content", GetStringContent(body));
    }

    [Theory]
    [InlineData("onsubmit")]
    [InlineData("onclick")]
    [InlineData(null)]
    public async Task StreamingSectionUpdate_RetainedBoundaryReplacesNamedFormAtSameLocation(string fallbackEventType)
    {
        var release = new TaskCompletionSource();
        var context = GetTestHttpContext(configureServices: services => services
            .AddSingleton(Mock.Of<IFormValueMapper>())
            .AddSingleton<EndpointHtmlRenderer, RecordingEndpointHtmlRenderer>());
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "section-form-recovery"));
        var body = new MemoryStream();
        context.Response.Body = body;
        var completion = new RazorComponentResult(typeof(FormRecoveryHost), new
        {
            Release = release.Task,
            FallbackEventType = fallbackEventType,
        }).ExecuteAsync(context);
        await WaitForContentWrittenAsync(body);
        Assert.Contains("Compatible initial content", GetStringContent(body));
        Assert.DoesNotContain("<form", GetStringContent(body));

        release.SetResult();
        await completion.WaitAsync(TimeSpan.FromSeconds(10));
        var html = GetStringContent(body);
        Assert.Contains("Boundary form fallback", html);
        Assert.Equal(fallbackEventType == "onsubmit", html.Contains("value=\"[recovery]fallback-form\""));
        Assert.DoesNotContain("superseded-form", html);
        Assert.DoesNotContain("type=\"error\"", html);
        var renderer = (RecordingEndpointHtmlRenderer)context.RequestServices.GetRequiredService<EndpointHtmlRenderer>();
        var recoveryBatch = Assert.Single(renderer.NamedEventBatches);
        var changes = recoveryBatch.Changes;
        var expectedChanges = fallbackEventType is null
            ? new[] { NamedEventChangeType.Added, NamedEventChangeType.Removed }
            : new[] { NamedEventChangeType.Added, NamedEventChangeType.Removed, NamedEventChangeType.Added };
        Assert.Equal(expectedChanges, changes.Select(change => change.ChangeType));
        Assert.All(changes, change =>
        {
            Assert.Equal(changes[0].ComponentId, change.ComponentId);
            Assert.Equal(changes[0].FrameIndex, change.FrameIndex);
        });
        Assert.DoesNotContain(changes[0].ComponentId, recoveryBatch.Disposed);
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            await renderer.DispatchSubmitEventAsync("[recovery]superseded-form", out var supersededMissing);
            Assert.True(supersededMissing);
            await renderer.DispatchSubmitEventAsync("[recovery]fallback-form", out var fallbackMissing);
            Assert.Equal(fallbackEventType != "onsubmit", fallbackMissing);
        });
    }

    [Fact]
    public async Task ProjectedStreamingSection_NonStreamingHost_RecoversBeforeInitialFlush()
    {
        var release = new TaskCompletionSource();
        var context = GetTestHttpContext();
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "projected-section"));
        var body = new MemoryStream();
        context.Response.Body = body;
        var completion = new RazorComponentResult(typeof(ProjectedSectionHost), new { Release = release.Task }).ExecuteAsync(context);
        try
        {
            await WaitForContentWrittenAsync(body);
            Assert.False(completion.IsCompleted);
            Assert.Contains("Boundary fallback", GetStringContent(body));
            Assert.DoesNotContain("Mismatched content", GetStringContent(body));
        }
        finally
        {
            release.SetResult();
            await completion.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Assert.DoesNotContain("type=\"error\"", GetStringContent(body));
    }

    [Fact]
    public async Task StreamingBuiltInSection_LogsMismatchBeforeProviderReplacement()
    {
        var release = new TaskCompletionSource();
        var httpContext = GetTestHttpContext();
        httpContext.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "streaming-title"));
        var sink = new TestSink();
        using var loggerProvider = new TestLoggerProvider(sink);
        httpContext.RequestServices.GetRequiredService<ILoggerFactory>().AddProvider(loggerProvider);
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;
        var completion = new RazorComponentResult(typeof(StreamingTitleReplacement), new { Release = release.Task }).ExecuteAsync(httpContext);
        try
        {
            await WaitForContentWrittenAsync(responseBody);
            Assert.Contains("<title>Interactive title</title>", GetStringContent(responseBody));
            var warning = Assert.Single(sink.Writes, write => write.EventId.Name == "SectionRenderModeMismatch");
            Assert.Equal(LogLevel.Warning, warning.LogLevel);
        }
        finally
        {
            release.SetResult();
            await completion.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Assert.Contains("<title>Static title</title>", GetStringContent(responseBody));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SectionValidation_AwaitsAsyncErrorFallback(bool preventStreaming)
    {
        var releaseFallback = new TaskCompletionSource();
        var fallbackStarted = new TaskCompletionSource();
        var httpContext = GetTestHttpContext();
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;
        var result = new RazorComponentResult(typeof(NonStreamingSectionErrorHost), new
        {
            ReleaseFallback = releaseFallback.Task,
            FallbackStarted = fallbackStarted,
        }) { PreventStreamingRendering = preventStreaming };
        var completion = result.ExecuteAsync(httpContext);
        try
        {
            Assert.Same(fallbackStarted.Task, await Task.WhenAny(fallbackStarted.Task, completion).WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.False(completion.IsCompleted);
        }
        finally
        {
            releaseFallback.SetResult();
        }
        await completion;
        Assert.Contains("Fallback loaded", GetStringContent(responseBody));
        Assert.DoesNotContain("Fallback loading", GetStringContent(responseBody));
        Assert.Contains("Compatible fallback section", GetStringContent(responseBody));
        Assert.DoesNotContain("Temporary fallback section", GetStringContent(responseBody));
    }

    [Fact]
    public async Task SectionValidation_AsyncRecoveryDoesNotSkipIndependentOutlet()
    {
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        var context = GetTestHttpContext();
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "independent-sections"));
        var body = new MemoryStream();
        context.Response.Body = body;
        var completion = new RazorComponentResult(typeof(IndependentSectionErrorHost), new
        {
            Release = release.Task,
            Started = started,
        }).ExecuteAsync(context);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await WaitForContentWrittenAsync(body);
            Assert.False(completion.IsCompleted);
            Assert.Contains("Independent boundary fallback", GetStringContent(body));
            Assert.DoesNotContain("Independent mismatched content", GetStringContent(body));
        }
        finally
        {
            release.TrySetResult();
            await completion.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Assert.Contains("Compatible fallback section", GetStringContent(body));
        Assert.DoesNotContain("type=\"error\"", GetStringContent(body));
    }

    [Fact]
    public async Task NonStreamingSectionValidation_PrecedesInitialFlushWithStreamingSibling()
    {
        var releaseStreaming = new TaskCompletionSource();
        var httpContext = GetTestHttpContext();
        httpContext.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "section-first-flush"));
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;
        var completion = new RazorComponentResult(typeof(NonStreamingSectionErrorHost), new
        {
            ReleaseStreaming = releaseStreaming.Task,
        }).ExecuteAsync(httpContext);
        try
        {
            await WaitForContentWrittenAsync(responseBody);
            Assert.False(completion.IsCompleted);
            Assert.Contains("Boundary fallback", GetStringContent(responseBody));
            Assert.DoesNotContain("Mismatched content", GetStringContent(responseBody));
        }
        finally
        {
            releaseStreaming.SetResult();
            await completion;
        }

        // A streaming outlet, unlike the non-streaming outlet above, must retain its pending validation.
        var streamingContext = GetTestHttpContext();
        streamingContext.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "streaming-section-control"));
        var streamingBody = new MemoryStream();
        streamingContext.Response.Body = streamingBody;
        var releaseStreamingOutlet = new TaskCompletionSource();
        var streamingCompletion = new RazorComponentResult(typeof(StreamingInitialSectionErrorHost), new
        {
            ReleaseStreaming = releaseStreamingOutlet.Task,
        }).ExecuteAsync(streamingContext);
        try
        {
            await WaitForContentWrittenAsync(streamingBody);
            Assert.Contains("Mismatched content", GetStringContent(streamingBody));
            Assert.DoesNotContain("Boundary fallback", GetStringContent(streamingBody));
        }
        finally
        {
            releaseStreamingOutlet.SetResult();
            await streamingCompletion;
        }

        Assert.Contains("Boundary fallback", GetStringContent(streamingBody));
        Assert.DoesNotContain("type=\"error\"", GetStringContent(streamingBody));
    }

    [Fact]
    public async Task StreamingSectionOutlet_NonStreamingErrorBoundary_RecoversBeforeInitialFlush()
    {
        var releaseStreaming = new TaskCompletionSource();
        var httpContext = GetTestHttpContext();
        httpContext.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "mixed-section"));
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;
        var completion = new RazorComponentResult(typeof(NonStreamingSectionErrorHost), new
        {
            ReleaseStreaming = releaseStreaming.Task,
            StreamingOutlet = true,
        }).ExecuteAsync(httpContext);
        try
        {
            await WaitForContentWrittenAsync(responseBody);
            Assert.False(completion.IsCompleted);
            Assert.Contains("Boundary fallback", GetStringContent(responseBody));
            Assert.DoesNotContain("Mismatched content", GetStringContent(responseBody));
        }
        finally
        {
            releaseStreaming.SetResult();
            await completion;
        }
    }

    [Fact]
    public async Task FirstFlushSectionValidation_DoesNotFaultSameScopeErrorResult()
    {
        var releaseStreaming = new TaskCompletionSource();
        var releaseDisposal = new TaskCompletionSource();
        var disposalStarted = new TaskCompletionSource();
        var disposalCompleted = new TaskCompletionSource();
        var httpContext = GetTestHttpContext();
        httpContext.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "first-flush-error"));
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;
        try
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new RazorComponentResult(typeof(FirstFlushSectionErrorHost), new
                {
                    ReleaseStreaming = releaseStreaming.Task,
                    ReleaseDisposal = releaseDisposal.Task,
                    DisposalStarted = disposalStarted,
                    DisposalCompleted = disposalCompleted,
                }).ExecuteAsync(httpContext));
            Assert.Contains("section-one", exception.Message);
            Assert.Equal(0, responseBody.Length);
            await disposalStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

            httpContext.Response.Clear();
            httpContext.Features.Set<IExceptionHandlerFeature>(new ExceptionHandlerFeature { Error = exception });
            await new RazorComponentResult(typeof(PlainErrorEndpoint)).ExecuteAsync(httpContext).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(releaseStreaming.Task.IsCompleted);
            Assert.False(disposalCompleted.Task.IsCompleted);
            Assert.Equal("Error endpoint rendered", GetStringContent(responseBody));

            var renderer = httpContext.RequestServices.GetRequiredService<EndpointHtmlRenderer>();
            var rendererDisposal = renderer.DisposeAsync().AsTask();
            Assert.False(rendererDisposal.IsCompleted);

            var cleanupFailure = new InvalidOperationException("Retired component cleanup failed.");
            releaseDisposal.SetException(cleanupFailure);
            Assert.Same(cleanupFailure, await Assert.ThrowsAsync<InvalidOperationException>(
                () => rendererDisposal.WaitAsync(TimeSpan.FromSeconds(10))));
        }
        finally
        {
            releaseStreaming.TrySetResult();
            releaseDisposal.TrySetResult();
            await disposalCompleted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task FirstFlushSectionValidation_LateInitializerDoesNotFaultPendingErrorResult()
    {
        var releaseStreaming = new TaskCompletionSource();
        var lateInitialized = new TaskCompletionSource();
        var releaseError = new TaskCompletionSource();
        var errorStarted = new TaskCompletionSource();
        var httpContext = GetTestHttpContext();
        httpContext.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "late-section-error"));
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;
        var renderer = httpContext.RequestServices.GetRequiredService<EndpointHtmlRenderer>();
        renderer.SetHttpContext(httpContext);
        var retiredRoot = await renderer.Dispatcher.InvokeAsync(() => renderer.BeginRenderingComponent(
            new LateFirstFlushSectionErrorHost(), ParameterView.FromDictionary(new Dictionary<string, object>
            {
                [nameof(LateFirstFlushSectionErrorHost.ReleaseStreaming)] = releaseStreaming.Task,
                [nameof(LateFirstFlushSectionErrorHost.Initialized)] = lateInitialized,
            })));
        try
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new RazorComponentResult(typeof(PlainErrorEndpoint)).ExecuteAsync(httpContext));
            Assert.Contains("section-one", exception.Message);
            httpContext.Response.Clear();
            httpContext.Features.Set<IExceptionHandlerFeature>(new ExceptionHandlerFeature { Error = exception });
            var completion = new RazorComponentResult(typeof(AsyncErrorEndpoint), new
            {
                Release = releaseError.Task,
                Started = errorStarted,
            }).ExecuteAsync(httpContext);
            Assert.Same(errorStarted.Task, await Task.WhenAny(errorStarted.Task, completion).WaitAsync(TimeSpan.FromSeconds(10)));
            await renderer.Dispatcher.InvokeAsync(() => releaseStreaming.SetResult());
            await lateInitialized.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await retiredRoot.QuiescenceTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(completion.IsCompleted);
            releaseError.SetResult();
            await completion.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("Error endpoint rendered", GetStringContent(responseBody));
        }
        finally
        {
            releaseStreaming.TrySetResult();
            releaseError.TrySetResult();
        }
    }

    [Fact]
    public async Task SectionValidation_HandledRedirectDoesNotFaultNextRoot()
    {
        var httpContext = GetTestHttpContext();
        var renderer = httpContext.RequestServices.GetRequiredService<EndpointHtmlRenderer>();
        await renderer.PrerenderComponentAsync(httpContext, typeof(SectionRedirectHost), null, ParameterView.Empty);
        Assert.Equal(StatusCodes.Status302Found, httpContext.Response.StatusCode);
        Assert.Equal("https://test/redirected", httpContext.Response.Headers.Location);

        var result = await renderer.PrerenderComponentAsync(httpContext, typeof(PlainErrorEndpoint), null, ParameterView.Empty);
        using var writer = new StringWriter();
        await renderer.Dispatcher.InvokeAsync(() => result.WriteTo(writer, System.Text.Encodings.Web.HtmlEncoder.Default));
        Assert.Equal("Error endpoint rendered", writer.ToString());
    }

    [Fact]
    public async Task AbandonedSectionValidation_DoesNotFaultSameScopeErrorEndpoint()
    {
        var httpContext = GetTestHttpContext();
        httpContext.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "error-endpoint"));
        var renderer = httpContext.RequestServices.GetRequiredService<EndpointHtmlRenderer>();
        renderer.SetHttpContext(httpContext);
        var failingComponent = new MultiplePendingSectionValidationHost();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => renderer.Dispatcher.InvokeAsync(
            () => renderer.BeginRenderingComponent(failingComponent, ParameterView.Empty)));
        Assert.Contains("section-one", exception.Message);

        httpContext.Features.Set<IExceptionHandlerFeature>(new ExceptionHandlerFeature { Error = exception });
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;
        await new RazorComponentResult(typeof(SectionErrorEndpoint)).ExecuteAsync(httpContext);

        Assert.Equal("Error endpoint rendered", GetStringContent(responseBody));
    }

    [Fact]
    public async Task StreamingRendering_IsOffByDefault_AndCanBeEnabledForSubtree()
    {
        // Arrange
        var testContext = PrepareVaryStreamingScenariosTests();
        var initialOutputTask = testContext.Renderer.NonStreamingPendingTasksCompletion;

        // Act/Assert: Even if all other blocking tasks complete, we don't produce output until the top-level
        // nonstreaming component completes
        Assert.NotNull(initialOutputTask);
        testContext.WithinNestedNonstreamingRegionTask.SetResult();
        await Task.Yield(); // Just to show it's still not completed after
        Assert.False(initialOutputTask.IsCompleted);

        // Act/Assert: Produce initial output, noting absence of streaming markers at top level
        testContext.TopLevelComponentTask.SetResult();
        await initialOutputTask;
        await WaitForContentWrittenAsync(testContext.ResponseBody);
        var html = MaskComponentIds(GetStringContent(testContext.ResponseBody));
        Assert.StartsWith("[Top level component: Loaded]", html);
        Assert.Contains("[Within streaming region: <!--bl:X-->Loading...<!--/bl:X-->]", html);
        Assert.Contains("[Within nested nonstreaming region: Loaded]", html);
        Assert.DoesNotContain("blazor-ssr", html);

        // Act/Assert: Complete the streaming
        testContext.WithinStreamingRegionTask.SetResult();
        await testContext.Quiescence;
        html = GetStringContent(testContext.ResponseBody);
        Assert.EndsWith(
            "<blazor-ssr><template blazor-component-id=\"X\">Loaded</template><blazor-ssr-end></blazor-ssr-end></blazor-ssr>",
            MaskComponentIds(html));
    }

    [Fact]
    public async Task StreamingRendering_CanBeDisabledForSubtree()
    {
        // Arrange
        var testContext = PrepareVaryStreamingScenariosTests();
        var initialOutputTask = testContext.Renderer.NonStreamingPendingTasksCompletion;

        // Act/Assert: Even if all other nonblocking tasks complete, we don't produce output until
        // the component in the nonstreaming subtree is quiescent
        Assert.NotNull(initialOutputTask);
        testContext.TopLevelComponentTask.SetResult();
        await Task.Yield(); // Just to show it's still not completed after
        Assert.False(initialOutputTask.IsCompleted);

        // Act/Assert: Does produce output when nonstreaming subtree is quiescent
        testContext.WithinNestedNonstreamingRegionTask.SetResult();
        await initialOutputTask;
        await WaitForContentWrittenAsync(testContext.ResponseBody);
        var html = MaskComponentIds(GetStringContent(testContext.ResponseBody));
        Assert.Contains("[Within streaming region: <!--bl:X-->Loading...<!--/bl:X-->]", html);
        Assert.DoesNotContain("blazor-ssr", html);

        // Assert: No boundary markers around nonstreaming components, even if they are nested in a streaming region
        Assert.Contains("[Top level component: Loaded]", html);
        Assert.Contains("[Within nested nonstreaming region: Loaded]", html);

        // Act/Assert: Complete the streaming
        testContext.WithinStreamingRegionTask.SetResult();
        await testContext.Quiescence;
        html = GetStringContent(testContext.ResponseBody);
        Assert.EndsWith(
            "<blazor-ssr><template blazor-component-id=\"X\">Loaded</template><blazor-ssr-end></blazor-ssr-end></blazor-ssr>",
            MaskComponentIds(html));
    }

    // We don't want these tests to be hardcoded for specific component ID numbers, so replace them all with X for assertions
    private static readonly Regex TemplateElementComponentIdRegex = new Regex("blazor-component-id=\"\\d+\"");
    private static readonly Regex OpenBoundaryMarkerRegex = new Regex("<!--bl:\\d+-->");
    private static readonly Regex CloseBoundaryMarkerRegex = new Regex("<!--/bl:\\d+-->");
    private static string MaskComponentIds(string html)
    {
        html = TemplateElementComponentIdRegex.Replace(html, "blazor-component-id=\"X\"");
        html = OpenBoundaryMarkerRegex.Replace(html, "<!--bl:X-->");
        html = CloseBoundaryMarkerRegex.Replace(html, "<!--/bl:X-->");
        return html;
    }

    private VaryStreamingScenariosContext PrepareVaryStreamingScenariosTests()
    {
        var httpContext = GetTestHttpContext();
        var renderer = httpContext.RequestServices.GetRequiredService<EndpointHtmlRenderer>();
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        var topLevelComponentTask = new TaskCompletionSource();
        var withinStreamingRegionTask = new TaskCompletionSource();
        var withinNestedNonstreamingRegionTask = new TaskCompletionSource();
        var parameters = new Dictionary<string, object>
        {
            { nameof(VaryStreamingScenarios.TopLevelComponentTask), topLevelComponentTask.Task },
            { nameof(VaryStreamingScenarios.WithinStreamingRegionTask), withinStreamingRegionTask.Task },
            { nameof(VaryStreamingScenarios.WithinNestedNonstreamingRegionTask), withinNestedNonstreamingRegionTask.Task },
        };

        var result = new RazorComponentResult(typeof(VaryStreamingScenarios), parameters);
        var quiescence = result.ExecuteAsync(httpContext);

        return new(renderer, quiescence, responseBody, topLevelComponentTask, withinStreamingRegionTask, withinNestedNonstreamingRegionTask);
    }

    private record struct VaryStreamingScenariosContext(
        EndpointHtmlRenderer Renderer,
        Task Quiescence,
        MemoryStream ResponseBody,
        TaskCompletionSource TopLevelComponentTask,
        TaskCompletionSource WithinStreamingRegionTask,
        TaskCompletionSource WithinNestedNonstreamingRegionTask);

    private static string GetStringContent(MemoryStream stream)
    {
        stream.Position = 0;
        return new StreamReader(stream).ReadToEnd().Replace("\r\n", "\n");
    }

    public static DefaultHttpContext GetTestHttpContext(string environmentName = null, Action<IServiceCollection> configureServices = null)
    {
        var mockWebHostEnvironment = Mock.Of<IWebHostEnvironment>(
            x => x.EnvironmentName == (environmentName ?? Environments.Production));
        var serviceCollection = new ServiceCollection()
            .AddAntiforgery()
            .AddSingleton(Mock.Of<Microsoft.JSInterop.IJSRuntime>())
            .AddSingleton(new DiagnosticListener("test"))
            .AddSingleton<IWebHostEnvironment>(mockWebHostEnvironment)
            .AddSingleton<IHostEnvironment>(mockWebHostEnvironment)
            .AddSingleton<EndpointHtmlRenderer>()
            .AddSingleton<IComponentPrerenderer>(services => services.GetRequiredService<EndpointHtmlRenderer>())
            .AddSingleton<NavigationManager, FakeNavigationManager>()
            .AddSingleton<ServerComponentSerializer>()
            .AddSingleton<ComponentStatePersistenceManager>()
            .AddSingleton<IDataProtectionProvider, FakeDataProtectionProvider>()
            .AddSingleton<HttpContextFormDataProvider>()
            .AddSingleton<ComponentStatePersistenceManager>()
            .AddSingleton<PersistentComponentState>(sp => sp.GetRequiredService<ComponentStatePersistenceManager>().State)
            .AddSingleton<AntiforgeryStateProvider, EndpointAntiforgeryStateProvider>()
            .AddKeyedSingleton<Func<IComponentRenderMode, IComponentRenderMode, bool>>(
                typeof(SectionOutlet), EndpointHtmlRenderer.AreSectionRenderModesCompatible)
            .AddSingleton<IErrorBoundaryLogger, TestErrorBoundaryLogger>()
            .AddLogging();
        serviceCollection.AddOptions<RazorComponentsServiceOptions>();
        configureServices?.Invoke(serviceCollection);

        var result = new DefaultHttpContext { RequestServices = serviceCollection.BuildServiceProvider() };
        result.Request.Scheme = "https";
        result.Request.Host = new HostString("test");
        return result;
    }

    // Some tests want to observe the output state when some content has been written, but without waiting for
    // the whole streaming task to complete. There isn't any public API that exposes this specific phase, so
    // rather than making the renderer track additional tasks that would only be used in tests, this allows the
    // tests to continue once the first batch of output was written.
    private static async Task WaitForContentWrittenAsync(Stream stream, TimeSpan? timeout = default)
    {
        var timeoutRemaining = timeout.GetValueOrDefault(TimeSpan.FromSeconds(1));
        var pollInterval = TimeSpan.FromMilliseconds(50);
        do
        {
            if (stream.Position > 0)
            {
                return;
            }
            await Task.Delay(pollInterval);
            timeoutRemaining = timeoutRemaining - pollInterval;
        } while (timeoutRemaining.TotalMilliseconds > 0);

        Assert.Fail("Timeout elapsed without content being written");
    }

    class FakeDataProtectionProvider : IDataProtectionProvider
    {
        public IDataProtector CreateProtector(string purpose)
            => new FakeDataProtector();

        class FakeDataProtector : IDataProtector
        {
            public IDataProtector CreateProtector(string purpose) => this;
            public byte[] Protect(byte[] plaintext) => new byte[] { 1, 2, 3 };
            public byte[] Unprotect(byte[] protectedData) => throw new NotImplementedException();
        }
    }

    [StreamRendering(true)]
    private sealed class StreamingSectionErrorBoundaryHost : ComponentBase
    {
        [Parameter] public Task ReleaseProvider { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<StreamingSectionRegion>(0);
            builder.AddComponentParameter(1, nameof(StreamingSectionRegion.ReleaseProvider), ReleaseProvider);
            builder.CloseComponent();
        }
    }

    private class PostFlushRecoveryHost : ComponentBase
    {
        [Parameter] public Task Release { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<ErrorBoundary>(0);
            builder.AddComponentParameter(1, nameof(ErrorBoundary.ErrorContent), (RenderFragment<Exception>)(_ => content => content.AddContent(0, "Outer fallback")));
            builder.AddComponentParameter(2, nameof(ErrorBoundary.ChildContent), (RenderFragment)(outer =>
            {
                outer.OpenComponent<NonStreamingRecoveryBoundary>(0);
                outer.AddComponentParameter(1, nameof(ErrorBoundary.ErrorContent), (RenderFragment<Exception>)(_ => content => content.AddContent(0, "Inner fallback")));
                outer.AddComponentParameter(2, nameof(ErrorBoundary.ChildContent), (RenderFragment)(inner =>
                {
                    inner.OpenComponent<PostFlushSectionChild>(0);
                    inner.AddComponentParameter(1, nameof(PostFlushSectionChild.Release), Release);
                    inner.CloseComponent();
                }));
                outer.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }

    [StreamRendering]
    private sealed class StreamingRecoveryHost : PostFlushRecoveryHost;

    [StreamRendering(false)]
    private sealed class NonStreamingRecoveryBoundary : ErrorBoundary;

    [StreamRendering]
    private sealed class EmittingRecoveryHost : ComponentBase
    {
        [Parameter] public Task Release { get; set; }
        private bool _loaded;

        protected override async Task OnInitializedAsync()
        {
            await Release;
            _loaded = true;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.AddContent(0, _loaded ? "Ancestor updated" : "Ancestor initial");
            builder.OpenComponent<NonStreamingRecoveryBoundary>(1);
            builder.AddComponentParameter(2, nameof(ErrorBoundary.ErrorContent), (RenderFragment<Exception>)(_ =>
                content => content.AddContent(0, "Carried fallback")));
            builder.AddComponentParameter(3, nameof(ErrorBoundary.ChildContent), (RenderFragment)(content =>
                RenderPostFlushSections(content, _loaded)));
            builder.CloseComponent();
        }
    }

    [StreamRendering]
    private sealed class PostFlushSectionChild : ComponentBase
    {
        private bool _loaded;
        [Parameter] public Task Release { get; set; }

        protected override async Task OnInitializedAsync()
        {
            await Release;
            _loaded = true;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder) => RenderPostFlushSections(builder, _loaded);
    }

    private sealed class RecordingEndpointHtmlRenderer(IServiceProvider services, ILoggerFactory loggerFactory)
        : EndpointHtmlRenderer(services, loggerFactory)
    {
        public List<(NamedEventChange[] Changes, int[] Disposed)> NamedEventBatches { get; } = new();

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch)
        {
            if (renderBatch.NamedEventChanges is { Count: > 0 } changes)
            {
                NamedEventBatches.Add((
                    changes.Array.AsSpan(0, changes.Count).ToArray(),
                    renderBatch.DisposedComponentIDs.Array.AsSpan(0, renderBatch.DisposedComponentIDs.Count).ToArray()));
            }

            return base.UpdateDisplayAsync(in renderBatch);
        }
    }

    [StreamRendering]
    private sealed class FormRecoveryHost : ComponentBase
    {
        private bool _loaded;
        [Parameter] public Task Release { get; set; }
        [Parameter] public string FallbackEventType { get; set; }

        protected override async Task OnInitializedAsync()
        {
            await Release;
            _loaded = true;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<FormMappingScope>(0);
            builder.AddComponentParameter(1, nameof(FormMappingScope.Name), "recovery");
            builder.AddComponentParameter(2, nameof(FormMappingScope.ChildContent), (RenderFragment<FormMappingContext>)(_ => content =>
            {
                content.OpenComponent<ErrorBoundary>(0);
                content.AddComponentParameter(1, nameof(ErrorBoundary.ChildContent), (RenderFragment)(child =>
                {
                    if (_loaded)
                    {
                        RenderForm(child, "onsubmit", "superseded-form", "Superseded form");
                    }

                    child.OpenRegion(3);
                    RenderPostFlushSections(child, _loaded);
                    child.CloseRegion();
                }));
                content.AddComponentParameter(2, nameof(ErrorBoundary.ErrorContent), (RenderFragment<Exception>)(_ => error =>
                    RenderForm(error, FallbackEventType, "fallback-form", "Boundary form fallback")));
                content.CloseComponent();
            }));
            builder.CloseComponent();
        }

        private static void RenderForm(RenderTreeBuilder builder, string eventType, string name, string text)
        {
            // Both fragments run in the retained ErrorBoundary, at the same frame location.
            builder.OpenElement(0, "form");
            builder.AddAttribute(1, "onsubmit", (Action)(static () => { }));
            if (eventType is not null)
            {
                builder.AddNamedEvent(eventType, name);
            }

            builder.AddContent(2, text);
            builder.CloseElement();
        }
    }

    private static void RenderPostFlushSections(RenderTreeBuilder builder, bool loaded)
    {
        builder.OpenComponent<SectionContent>(0);
        builder.AddComponentParameter(1, nameof(SectionContent.SectionName), "post-flush-section");
        builder.AddComponentParameter(2, nameof(SectionContent.ChildContent), (RenderFragment)(content => content.AddContent(0, "Compatible initial content")));
        builder.AddComponentRenderMode(RenderMode.InteractiveServer);
        builder.CloseComponent();
        builder.OpenComponent<SectionOutlet>(3);
        builder.AddComponentParameter(4, nameof(SectionOutlet.SectionName), "post-flush-section");
        builder.AddComponentRenderMode(RenderMode.InteractiveServer);
        builder.CloseComponent();
        if (loaded)
        {
            builder.OpenComponent<SectionContent>(5);
            builder.AddComponentParameter(6, nameof(SectionContent.SectionName), "post-flush-section");
            builder.AddComponentParameter(7, nameof(SectionContent.ChildContent), (RenderFragment)(content => content.AddContent(0, "Incompatible late content")));
            builder.CloseComponent();
        }
    }

    private sealed class StreamingSectionRegion : ComponentBase
    {
        private bool _showProvider;

        [Parameter] public Task ReleaseProvider { get; set; }

        protected override async Task OnInitializedAsync()
        {
            await ReleaseProvider;
            _showProvider = true;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<ErrorBoundary>(0);
            builder.AddComponentParameter(1, nameof(ErrorBoundary.ErrorContent), (RenderFragment<Exception>)(_ => content => content.AddContent(0, "Boundary fallback")));
            builder.AddComponentParameter(2, nameof(ErrorBoundary.ChildContent), (RenderFragment)(child =>
            {
                child.OpenComponent<SectionOutlet>(0);
                child.AddComponentParameter(1, nameof(SectionOutlet.SectionName), "streaming-section");
                child.AddComponentRenderMode(RenderMode.InteractiveWebAssembly);
                child.CloseComponent();
            }));
            builder.CloseComponent();
            if (_showProvider)
            {
                builder.OpenComponent<SectionContent>(3);
                builder.AddComponentParameter(4, nameof(SectionContent.SectionName), "streaming-section");
                builder.AddComponentParameter(5, nameof(SectionContent.ChildContent), (RenderFragment)(content => content.AddContent(0, "Mismatched content")));
                builder.AddComponentRenderMode(RenderMode.InteractiveServer);
                builder.CloseComponent();
            }
        }
    }

    private sealed class ProjectedSectionHost : ComponentBase
    {
        [Parameter] public Task Release { get; set; }
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<SectionOutlet>(0);
            builder.AddComponentParameter(1, nameof(SectionOutlet.SectionName), "outer");
            builder.CloseComponent();
            builder.OpenComponent<ProjectedSectionProvider>(2);
            builder.AddComponentParameter(3, nameof(ProjectedSectionProvider.Release), Release);
            builder.CloseComponent();
            builder.OpenComponent<SectionContent>(4);
            builder.AddComponentParameter(5, nameof(SectionContent.SectionName), "inner");
            builder.AddComponentParameter(6, nameof(SectionContent.ChildContent), (RenderFragment)(content => content.AddContent(0, "Mismatched content")));
            builder.CloseComponent();
        }
    }

    [StreamRendering]
    private sealed class ProjectedSectionProvider : ComponentBase
    {
        [Parameter] public Task Release { get; set; }
        protected override Task OnInitializedAsync() => Release;
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<ErrorBoundary>(0);
            builder.AddComponentParameter(1, nameof(ErrorBoundary.ErrorContent), (RenderFragment<Exception>)(_ => content => content.AddContent(0, "Boundary fallback")));
            builder.AddComponentParameter(2, nameof(ErrorBoundary.ChildContent), (RenderFragment)(child =>
            {
                child.OpenComponent<SectionContent>(0);
                child.AddComponentParameter(1, nameof(SectionContent.SectionName), "outer");
                child.AddComponentParameter(2, nameof(SectionContent.ChildContent), (RenderFragment)(content =>
                {
                    content.OpenComponent<SectionOutlet>(0);
                    content.AddComponentParameter(1, nameof(SectionOutlet.SectionName), "inner");
                    content.AddComponentRenderMode(RenderMode.InteractiveWebAssembly);
                    content.CloseComponent();
                }));
                child.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }

    [StreamRendering]
    private sealed class UpdateThenDisposeStreamingHost : ComponentBase
    {
        private bool _removed;
        [Parameter] public Task Release { get; set; }
        [Parameter] public Action<Action> CaptureUpdate { get; set; }
        protected override Task OnInitializedAsync() => Release;
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (_removed)
            {
                builder.AddContent(0, "Surviving update");
                return;
            }

            builder.OpenComponent<UpdateThenDisposeChild>(1);
            builder.AddComponentParameter(2, nameof(UpdateThenDisposeChild.CaptureUpdate), CaptureUpdate);
            builder.AddComponentParameter(3, nameof(UpdateThenDisposeChild.Remove), (Action)(() =>
            {
                _removed = true;
                StateHasChanged();
            }));
            builder.CloseComponent();
        }
    }

    private sealed class UpdateThenDisposeChild : ComponentBase
    {
        private bool _updated;
        [Parameter] public Action<Action> CaptureUpdate { get; set; }
        [Parameter] public Action Remove { get; set; }
        protected override void OnInitialized() => CaptureUpdate(() =>
        {
            _updated = true;
            StateHasChanged();
        });
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.AddContent(0, _updated ? "Updated child" : "Initial child");
            if (_updated)
            {
                // The child's diff is appended before the queued parent render disposes it.
                Remove();
            }
        }
    }

    [StreamRendering]
    private sealed class StreamingTitleReplacement : ComponentBase
    {
        private bool _loaded;
        [Parameter] public Task Release { get; set; }
        protected override async Task OnInitializedAsync()
        {
            await Release;
            _loaded = true;
        }
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<HeadOutlet>(0);
            builder.CloseComponent();
            if (_loaded)
            {
                builder.OpenComponent<PageTitle>(1);
                builder.AddComponentParameter(2, nameof(PageTitle.ChildContent), (RenderFragment)(title => title.AddContent(0, "Static title")));
                builder.CloseComponent();
            }
            else
            {
                builder.OpenComponent<PageTitle>(3);
                builder.AddComponentParameter(4, nameof(PageTitle.ChildContent), (RenderFragment)(title => title.AddContent(0, "Interactive title")));
                builder.AddComponentRenderMode(RenderMode.InteractiveServer);
                builder.CloseComponent();
            }
        }
    }

    [StreamRendering]
    private sealed class FinalSectionMismatchHost : ComponentBase
    {
        [Parameter] public Task Release { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<FinalSectionMismatchOutlet>(0);
            builder.CloseComponent();
            builder.OpenComponent<GatedSectionProvider>(1);
            builder.AddComponentParameter(2, nameof(GatedSectionProvider.Release), Release);
            builder.AddComponentParameter(3, nameof(GatedSectionProvider.Content), "Final mismatched content");
            builder.AddComponentParameter(4, nameof(GatedSectionProvider.NonStreamingContent), true);
            builder.CloseComponent();
        }
    }

    [StreamRendering(false)]
    private sealed class FinalSectionMismatchOutlet : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<ErrorBoundary>(0);
            builder.AddComponentParameter(1, nameof(ErrorBoundary.ErrorContent), (RenderFragment<Exception>)(_ => content => content.AddContent(0, "Hidden fallback")));
            builder.AddComponentParameter(2, nameof(ErrorBoundary.ChildContent), (RenderFragment)(child =>
            {
                child.OpenComponent<SectionOutlet>(0);
                child.AddComponentParameter(1, nameof(SectionOutlet.SectionName), "streamed-section");
                child.AddComponentRenderMode(RenderMode.InteractiveServer);
                child.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }

    private sealed class DeferredSectionRecoveryHost : ComponentBase
    {
        [Parameter] public Task ReleaseProvider { get; set; }
        [Parameter] public Task ReleaseSibling { get; set; }
        [Parameter] public TaskCompletionSource ProviderStarted { get; set; }
        [Parameter] public TaskCompletionSource SiblingStarted { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<ErrorBoundary>(0);
            builder.AddComponentParameter(1, nameof(ErrorBoundary.ChildContent), (RenderFragment)(child =>
            {
                child.OpenComponent<SectionOutlet>(0);
                child.AddComponentParameter(1, nameof(SectionOutlet.SectionName), "initial-section");
                child.AddComponentRenderMode(RenderMode.InteractiveServer);
                child.CloseComponent();
            }));
            builder.AddComponentParameter(2, nameof(ErrorBoundary.ErrorContent), (RenderFragment<Exception>)(_ => fallback =>
            {
                fallback.OpenComponent<DeferredSectionProvider>(0);
                fallback.AddComponentParameter(1, nameof(DeferredSectionProvider.Release), ReleaseProvider);
                fallback.AddComponentParameter(2, nameof(DeferredSectionProvider.Started), ProviderStarted);
                fallback.CloseComponent();
                fallback.OpenComponent<AsyncErrorEndpoint>(3);
                fallback.AddComponentParameter(4, nameof(AsyncErrorEndpoint.Release), ReleaseSibling);
                fallback.AddComponentParameter(5, nameof(AsyncErrorEndpoint.Started), SiblingStarted);
                fallback.CloseComponent();
            }));
            builder.CloseComponent();
            builder.OpenComponent<SectionContent>(3);
            builder.AddComponentParameter(4, nameof(SectionContent.SectionName), "initial-section");
            builder.AddComponentParameter(5, nameof(SectionContent.ChildContent), (RenderFragment)(content => content.AddContent(0, "Initial mismatch")));
            builder.CloseComponent();
        }
    }

    [StreamRendering]
    private sealed class DeferredSectionProvider : ComponentBase
    {
        private bool _loaded;
        [Parameter] public Task Release { get; set; }
        [Parameter] public TaskCompletionSource Started { get; set; }

        protected override async Task OnInitializedAsync()
        {
            Started.SetResult();
            await Release;
            _loaded = true;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<DeferredSectionOutlet>(0);
            builder.CloseComponent();
            builder.OpenComponent<NonStreamingSectionProvider>(1);
            builder.AddComponentParameter(2, nameof(NonStreamingSectionProvider.Content), "Temporary recovered content");
            builder.CloseComponent();
            if (_loaded)
            {
                builder.OpenComponent<NonStreamingSectionProvider>(3);
                builder.AddComponentParameter(4, nameof(NonStreamingSectionProvider.Content), "Compatible recovered content");
                builder.AddComponentRenderMode(RenderMode.InteractiveServer);
                builder.CloseComponent();
            }
        }
    }

    [StreamRendering(false)]
    private sealed class DeferredSectionOutlet : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<ErrorBoundary>(0);
            builder.AddComponentParameter(1, nameof(ErrorBoundary.ErrorContent), (RenderFragment<Exception>)(_ => content => content.AddContent(0, "Nested fallback")));
            builder.AddComponentParameter(2, nameof(ErrorBoundary.ChildContent), (RenderFragment)(child =>
            {
                child.OpenComponent<SectionOutlet>(0);
                child.AddComponentParameter(1, nameof(SectionOutlet.SectionName), "streamed-section");
                child.AddComponentRenderMode(RenderMode.InteractiveServer);
                child.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }

    [StreamRendering]
    private sealed class StreamingProviderReplacementHost : ComponentBase
    {
        [Parameter] public Task ReleaseMismatch { get; set; }
        [Parameter] public Task ReleaseCompatible { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<ErrorBoundary>(0);
            builder.AddComponentParameter(1, nameof(ErrorBoundary.ErrorContent), (RenderFragment<Exception>)(_ => content =>
                content.AddContent(0, "Streamed boundary fallback")));
            builder.AddComponentParameter(2, nameof(ErrorBoundary.ChildContent), (RenderFragment)(child =>
            {
                child.OpenComponent<SectionOutlet>(0);
                child.AddComponentParameter(1, nameof(SectionOutlet.SectionName), "streamed-section");
                child.AddComponentRenderMode(RenderMode.InteractiveServer);
                child.CloseComponent();
            }));
            builder.CloseComponent();
            builder.OpenComponent<GatedSectionProvider>(3);
            builder.AddComponentParameter(4, nameof(GatedSectionProvider.Release), ReleaseMismatch);
            builder.AddComponentParameter(5, nameof(GatedSectionProvider.Content), "Post-flush mismatched content");
            builder.CloseComponent();
            builder.OpenComponent<GatedSectionProvider>(6);
            builder.AddComponentParameter(7, nameof(GatedSectionProvider.Release), ReleaseCompatible);
            builder.AddComponentParameter(8, nameof(GatedSectionProvider.Content), "Compatible streamed content");
            builder.AddComponentRenderMode(RenderMode.InteractiveServer);
            builder.CloseComponent();
        }
    }

    [StreamRendering]
    private sealed class UnhandledStreamingSectionHost : ComponentBase
    {
        [Parameter] public Task Release { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<SectionOutlet>(0);
            builder.AddComponentParameter(1, nameof(SectionOutlet.SectionName), "streamed-section");
            builder.AddComponentRenderMode(RenderMode.InteractiveServer);
            builder.CloseComponent();
            builder.OpenComponent<GatedSectionProvider>(2);
            builder.AddComponentParameter(3, nameof(GatedSectionProvider.Release), Release);
            builder.AddComponentParameter(4, nameof(GatedSectionProvider.Content), "Unhandled mismatched content");
            builder.CloseComponent();
        }
    }

    private sealed class NonStreamingProviderReplacementHost : ComponentBase
    {
        [Parameter] public Task ReleaseMismatch { get; set; }
        [Parameter] public Task ReleaseCompatible { get; set; }
        [Parameter] public bool Projected { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (Projected)
            {
                builder.OpenComponent<SectionOutlet>(0);
                builder.AddComponentParameter(1, nameof(SectionOutlet.SectionName), "outer");
                builder.CloseComponent();
                builder.OpenComponent<SectionContent>(2);
                builder.AddComponentParameter(3, nameof(SectionContent.SectionName), "outer");
                builder.AddComponentParameter(4, nameof(SectionContent.ChildContent), (RenderFragment)AddOutlet);
                builder.CloseComponent();
            }
            else
            {
                AddOutlet(builder);
            }
            builder.OpenComponent<GatedSectionProvider>(5);
            builder.AddComponentParameter(6, nameof(GatedSectionProvider.Release), ReleaseMismatch);
            builder.AddComponentParameter(7, nameof(GatedSectionProvider.Content), "Post-flush mismatched content");
            builder.AddComponentParameter(8, nameof(GatedSectionProvider.NonStreamingContent), true);
            builder.CloseComponent();
            builder.OpenComponent<GatedSectionProvider>(9);
            builder.AddComponentParameter(10, nameof(GatedSectionProvider.Release), ReleaseCompatible);
            builder.AddComponentParameter(11, nameof(GatedSectionProvider.Content), "Compatible streamed content");
            builder.AddComponentParameter(12, nameof(GatedSectionProvider.NonStreamingContent), true);
            builder.AddComponentRenderMode(RenderMode.InteractiveServer);
            builder.CloseComponent();
        }

        private static void AddOutlet(RenderTreeBuilder builder)
        {
            builder.OpenComponent<SectionOutlet>(0);
            builder.AddComponentParameter(1, nameof(SectionOutlet.SectionName), "streamed-section");
            builder.AddComponentRenderMode(RenderMode.InteractiveServer);
            builder.CloseComponent();
        }
    }

    private sealed class NamedSectionForm : ComponentBase
    {
        [Parameter] public string Content { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "form");
            builder.AddNamedEvent("onsubmit", "section-form");
            builder.AddContent(1, Content);
            builder.CloseElement();
        }
    }

    [StreamRendering]
    private sealed class GatedSectionProvider : ComponentBase
    {
        private bool _loaded;
        [Parameter] public Task Release { get; set; }
        [Parameter] public string Content { get; set; }
        [Parameter] public bool NonStreamingContent { get; set; }

        protected override async Task OnInitializedAsync()
        {
            await Release;
            _loaded = true;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            if (_loaded)
            {
                if (NonStreamingContent)
                {
                    builder.OpenComponent<NonStreamingSectionProvider>(0);
                    builder.AddComponentParameter(1, nameof(NonStreamingSectionProvider.Content), Content);
                    builder.CloseComponent();
                    return;
                }

                builder.OpenComponent<SectionContent>(0);
                builder.AddComponentParameter(1, nameof(SectionContent.SectionName), "streamed-section");
                builder.AddComponentParameter(2, nameof(SectionContent.ChildContent), (RenderFragment)(content =>
                {
                    content.OpenComponent<NamedSectionForm>(0);
                    content.AddComponentParameter(1, nameof(NamedSectionForm.Content), Content);
                    content.CloseComponent();
                }));
                builder.CloseComponent();
            }
        }
    }

    [StreamRendering(false)]
    private sealed class NonStreamingSectionProvider : ComponentBase
    {
        [Parameter] public string Content { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<SectionContent>(0);
            builder.AddComponentParameter(1, nameof(SectionContent.SectionName), "streamed-section");
            builder.AddComponentParameter(2, nameof(SectionContent.ChildContent), (RenderFragment)(content => content.AddContent(0, Content)));
            builder.CloseComponent();
        }
    }

    private sealed class IndependentSectionErrorHost : ComponentBase
    {
        [Parameter] public Task Release { get; set; }
        [Parameter] public TaskCompletionSource Started { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<NonStreamingSectionErrorHost>(0);
            builder.AddComponentParameter(1, nameof(NonStreamingSectionErrorHost.ReleaseFallback), Release);
            builder.AddComponentParameter(2, nameof(NonStreamingSectionErrorHost.FallbackStarted), Started);
            builder.AddComponentParameter(3, nameof(NonStreamingSectionErrorHost.StreamingFallback), true);
            builder.CloseComponent();
            builder.OpenComponent<IndependentSectionErrorRegion>(4);
            builder.CloseComponent();
        }
    }

    private sealed class IndependentSectionErrorRegion : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<ErrorBoundary>(4);
            builder.AddComponentParameter(5, nameof(ErrorBoundary.ErrorContent), (RenderFragment<Exception>)(_ => content =>
                content.AddContent(0, "Independent boundary fallback")));
            builder.AddComponentParameter(6, nameof(ErrorBoundary.ChildContent), (RenderFragment)(child =>
            {
                child.OpenComponent<SectionOutlet>(0);
                child.AddComponentParameter(1, nameof(SectionOutlet.SectionName), "independent-section");
                child.AddComponentRenderMode(RenderMode.InteractiveServer);
                child.CloseComponent();
            }));
            builder.CloseComponent();
            builder.OpenComponent<SectionContent>(7);
            builder.AddComponentParameter(8, nameof(SectionContent.SectionName), "independent-section");
            builder.AddComponentParameter(9, nameof(SectionContent.ChildContent), (RenderFragment)(content =>
                content.AddContent(0, "Independent mismatched content")));
            builder.CloseComponent();
        }
    }

    [StreamRendering]
    private sealed class StreamingSectionFallback : ComponentBase
    {
        [Parameter] public Task Release { get; set; }
        [Parameter] public TaskCompletionSource Started { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<AsyncSectionFallback>(0);
            builder.AddComponentParameter(1, nameof(AsyncSectionFallback.Release), Release);
            builder.AddComponentParameter(2, nameof(AsyncSectionFallback.Started), Started);
            builder.CloseComponent();
        }
    }

    private class NonStreamingSectionErrorHost : ComponentBase
    {
        [Parameter] public Task ReleaseFallback { get; set; }
        [Parameter] public TaskCompletionSource FallbackStarted { get; set; }
        [Parameter] public Task ReleaseStreaming { get; set; }
        [Parameter] public Task ReleaseFallbackStreaming { get; set; }
        [Parameter] public bool StreamingOutlet { get; set; }
        [Parameter] public bool StreamingFallback { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<ErrorBoundary>(0);
            builder.AddComponentParameter(1, nameof(ErrorBoundary.ErrorContent), (RenderFragment<Exception>)(_ => content =>
            {
                if (ReleaseFallbackStreaming is not null)
                {
                    content.OpenComponent<IndependentSectionErrorRegion>(4);
                    content.CloseComponent();
                    content.OpenComponent<UnrelatedStreamingSectionSibling>(5);
                    content.AddComponentParameter(6, nameof(UnrelatedStreamingSectionSibling.Release), ReleaseFallbackStreaming);
                    content.CloseComponent();
                }
                else if (ReleaseFallback is null)
                {
                    content.AddContent(0, "Boundary fallback");
                }
                else
                {
                    content.OpenComponent(1, StreamingFallback ? typeof(StreamingSectionFallback) : typeof(AsyncSectionFallback));
                    content.AddComponentParameter(2, nameof(AsyncSectionFallback.Release), ReleaseFallback);
                    content.AddComponentParameter(3, nameof(AsyncSectionFallback.Started), FallbackStarted);
                    content.CloseComponent();
                }
            }));
            builder.AddComponentParameter(2, nameof(ErrorBoundary.ChildContent), (RenderFragment)(child =>
            {
                if (StreamingOutlet)
                {
                    child.OpenComponent<StreamingInitialSectionOutlet>(0);
                    child.CloseComponent();
                }
                else
                {
                    child.OpenComponent<SectionOutlet>(1);
                    child.AddComponentParameter(2, nameof(SectionOutlet.SectionName), "initial-section");
                    child.AddComponentRenderMode(RenderMode.InteractiveServer);
                    child.CloseComponent();
                }
            }));
            builder.CloseComponent();
            builder.OpenComponent<SectionContent>(3);
            builder.AddComponentParameter(4, nameof(SectionContent.SectionName), "initial-section");
            builder.AddComponentParameter(5, nameof(SectionContent.ChildContent), (RenderFragment)(content => content.AddContent(0, "Mismatched content")));
            builder.CloseComponent();
            if (ReleaseStreaming is not null)
            {
                builder.OpenComponent<UnrelatedStreamingSectionSibling>(6);
                builder.AddComponentParameter(7, nameof(UnrelatedStreamingSectionSibling.Release), ReleaseStreaming);
                builder.CloseComponent();
            }
        }
    }

    [StreamRendering]
    private sealed class StreamingInitialSectionErrorHost : NonStreamingSectionErrorHost;

    [StreamRendering]
    private sealed class StreamingInitialSectionOutlet : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<SectionOutlet>(0);
            builder.AddComponentParameter(1, nameof(SectionOutlet.SectionName), "initial-section");
            builder.AddComponentRenderMode(RenderMode.InteractiveServer);
            builder.CloseComponent();
        }
    }

    private sealed class GatedAsyncDisposable : ComponentBase, IAsyncDisposable
    {
        [Parameter] public Task Release { get; set; }
        [Parameter] public TaskCompletionSource Started { get; set; }
        [Parameter] public TaskCompletionSource Completed { get; set; }

        public async ValueTask DisposeAsync()
        {
            Started.SetResult();
            try
            {
                await Release;
            }
            finally
            {
                Completed.SetResult();
            }
        }
    }

    private sealed class FirstFlushSectionErrorHost : ComponentBase
    {
        [Parameter] public Task ReleaseStreaming { get; set; }
        [Parameter] public Task ReleaseDisposal { get; set; }
        [Parameter] public TaskCompletionSource DisposalStarted { get; set; }
        [Parameter] public TaskCompletionSource DisposalCompleted { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<UnrelatedStreamingSectionSibling>(0);
            builder.AddComponentParameter(1, nameof(UnrelatedStreamingSectionSibling.Release), ReleaseStreaming);
            builder.CloseComponent();
            builder.OpenComponent<MultiplePendingSectionValidationHost>(2);
            builder.CloseComponent();
            builder.OpenComponent<GatedAsyncDisposable>(3);
            builder.AddComponentParameter(4, nameof(GatedAsyncDisposable.Release), ReleaseDisposal);
            builder.AddComponentParameter(5, nameof(GatedAsyncDisposable.Started), DisposalStarted);
            builder.AddComponentParameter(6, nameof(GatedAsyncDisposable.Completed), DisposalCompleted);
            builder.CloseComponent();
        }
    }

    private sealed class LateFirstFlushSectionErrorHost : ComponentBase
    {
        [Parameter] public Task ReleaseStreaming { get; set; }
        [Parameter] public TaskCompletionSource Initialized { get; set; }
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<SectionOutlet>(0);
            builder.AddComponentParameter(1, nameof(SectionOutlet.SectionName), "section-one");
            builder.AddComponentRenderMode(RenderMode.InteractiveServer);
            builder.CloseComponent();
            builder.OpenComponent<LateSectionProvider>(2);
            builder.AddComponentParameter(3, nameof(LateSectionProvider.Release), ReleaseStreaming);
            builder.AddComponentParameter(4, nameof(LateSectionProvider.Initialized), Initialized);
            builder.AddComponentRenderMode(RenderMode.InteractiveWebAssembly);
            builder.CloseComponent();
        }
    }

    [StreamRendering]
    private sealed class LateSectionProvider : ComponentBase
    {
        private bool _loaded;
        [Parameter] public Task Release { get; set; }
        [Parameter] public TaskCompletionSource Initialized { get; set; }
        protected override async Task OnInitializedAsync()
        {
            await Release;
            _loaded = true;
            Initialized.SetResult();
        }
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<SectionContent>(0);
            builder.AddComponentParameter(1, nameof(SectionContent.SectionName), "section-one");
            builder.AddComponentParameter(2, nameof(SectionContent.ChildContent), (RenderFragment)(content => content.AddContent(0, _loaded ? "Loaded" : "Loading")));
            builder.CloseComponent();
        }
    }

    private sealed class AsyncErrorEndpoint : ComponentBase
    {
        [Parameter] public Task Release { get; set; }
        [Parameter] public TaskCompletionSource Started { get; set; }
        protected override async Task OnInitializedAsync()
        {
            Started.SetResult();
            await Release;
        }
        protected override void BuildRenderTree(RenderTreeBuilder builder)
            => builder.AddContent(0, "Error endpoint rendered");
    }

    private sealed class AsyncSectionFallback : ComponentBase
    {
        private bool _loaded;
        [Parameter] public Task Release { get; set; }
        [Parameter] public TaskCompletionSource Started { get; set; }

        protected override async Task OnInitializedAsync()
        {
            Started.TrySetResult();
            await Release;
            _loaded = true;
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.AddContent(0, _loaded ? "Fallback loaded" : "Fallback loading");
            builder.OpenComponent<SectionOutlet>(1);
            builder.AddComponentParameter(2, nameof(SectionOutlet.SectionName), "fallback-section");
            builder.AddComponentRenderMode(RenderMode.InteractiveServer);
            builder.CloseComponent();
            builder.OpenComponent<SectionContent>(3);
            builder.AddComponentParameter(4, nameof(SectionContent.SectionName), "fallback-section");
            builder.AddComponentParameter(5, nameof(SectionContent.IsDefaultContent), true);
            builder.AddComponentParameter(6, nameof(SectionContent.ChildContent), (RenderFragment)(content => content.AddContent(0, "Temporary fallback section")));
            builder.CloseComponent();
            if (_loaded)
            {
                builder.OpenComponent<SectionContent>(7);
                builder.AddComponentParameter(8, nameof(SectionContent.SectionName), "fallback-section");
                builder.AddComponentParameter(9, nameof(SectionContent.ChildContent), (RenderFragment)(content => content.AddContent(0, "Compatible fallback section")));
                builder.AddComponentRenderMode(RenderMode.InteractiveServer);
                builder.CloseComponent();
            }
        }
    }

    [StreamRendering]
    private sealed class UnrelatedStreamingSectionSibling : ComponentBase
    {
        [Parameter] public Task Release { get; set; }
        protected override Task OnInitializedAsync() => Release;
        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, "Streaming sibling");
    }

    private sealed class SectionRedirectHost : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<MultiplePendingSectionValidationHost>(0);
            builder.CloseComponent();
            builder.OpenComponent<SectionRedirectWrapper>(1);
            builder.CloseComponent();
        }
    }

    private sealed class SectionRedirectWrapper : ComponentBase
    {
        [Parameter] public int Depth { get; set; } = 5;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            // Render the redirect after the section render-mode boundaries and outlets initialize.
            if (Depth > 0)
            {
                builder.OpenComponent<SectionRedirectWrapper>(0);
                builder.AddComponentParameter(1, nameof(Depth), Depth - 1);
                builder.CloseComponent();
            }
            else
            {
                builder.OpenComponent<RedirectAfterSections>(2);
                builder.CloseComponent();
            }
        }
    }

    private sealed class RedirectAfterSections : ComponentBase
    {
        [Inject] public NavigationManager Navigation { get; set; }
        protected override void OnInitialized() => Navigation.NavigateTo("/redirected");
    }

    private sealed class MultiplePendingSectionValidationHost : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            AddMismatchedSection(builder, 0, "section-one");
            AddMismatchedSection(builder, 10, "section-two");
        }

        private static void AddMismatchedSection(RenderTreeBuilder builder, int sequence, string name)
        {
            builder.OpenComponent<SectionOutlet>(sequence);
            builder.AddComponentParameter(sequence + 1, nameof(SectionOutlet.SectionName), name);
            builder.AddComponentRenderMode(RenderMode.InteractiveServer);
            builder.CloseComponent();
            builder.OpenComponent<SectionContent>(sequence + 2);
            builder.AddComponentParameter(sequence + 3, nameof(SectionContent.SectionName), name);
            builder.AddComponentParameter(sequence + 4, nameof(SectionContent.ChildContent), (RenderFragment)(content => content.AddContent(0, name)));
            builder.AddComponentRenderMode(RenderMode.InteractiveWebAssembly);
            builder.CloseComponent();
        }
    }

    private sealed class PlainErrorEndpoint : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
            => builder.AddContent(0, "Error endpoint rendered");
    }

    private sealed class SectionErrorEndpoint : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<SectionOutlet>(0);
            builder.AddComponentParameter(1, nameof(SectionOutlet.SectionName), "section-one");
            builder.CloseComponent();
            builder.OpenComponent<SectionContent>(2);
            builder.AddComponentParameter(3, nameof(SectionContent.SectionName), "section-one");
            builder.AddComponentParameter(4, nameof(SectionContent.ChildContent), (RenderFragment)(content => content.AddContent(0, "Error endpoint rendered")));
            builder.CloseComponent();
        }
    }

    private sealed class TestErrorBoundaryLogger : IErrorBoundaryLogger
    {
        public ValueTask LogErrorAsync(Exception exception)
            => ValueTask.CompletedTask;
    }

    class FakeNavigationManager : NavigationManager, IHostEnvironmentNavigationManager
    {
        public new void Initialize(string baseUri, string uri)
            => base.Initialize(baseUri, uri);

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            // Equivalent to what RemoteNavigationManager would do
            var absoluteUriString = ToAbsoluteUri(uri).AbsoluteUri;
            throw new NavigationException(absoluteUriString);
        }
    }
}
