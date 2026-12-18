// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace Microsoft.AspNetCore.Hosting;

internal sealed class HostingApplicationDiagnostics
{
    // internal so it can be used in tests
    internal const string ActivityName = "Microsoft.AspNetCore.Hosting.HttpRequestIn";
    private const string ActivityStartKey = ActivityName + ".Start";
    private const string ActivityStopKey = ActivityName + ".Stop";

    private const string DeprecatedDiagnosticsBeginRequestKey = "Microsoft.AspNetCore.Hosting.BeginRequest";
    private const string DeprecatedDiagnosticsEndRequestKey = "Microsoft.AspNetCore.Hosting.EndRequest";
    private const string DiagnosticsUnhandledExceptionKey = "Microsoft.AspNetCore.Hosting.UnhandledException";

    private const string RequestUnhandledKey = "__RequestUnhandled";

    private readonly ActivitySource _activitySource;
    private readonly DiagnosticListener _diagnosticListener;
    private readonly DistributedContextPropagator _propagator;
    private readonly HostingEventSource _eventSource;
    private readonly HostingMetrics _metrics;
    private readonly ILogger _logger;

    // Internal for testing purposes only
    internal bool SuppressActivityOpenTelemetryData { get; set; }

    // Internal for testing purposes only
    internal bool SuppressActivityUrlQuery { get; set; }

    public HostingApplicationDiagnostics(
        ILogger logger,
        DiagnosticListener diagnosticListener,
        ActivitySource activitySource,
        DistributedContextPropagator propagator,
        HostingEventSource eventSource,
        HostingMetrics metrics)
    {
        _logger = logger;
        _diagnosticListener = diagnosticListener;
        _activitySource = activitySource;
        _propagator = propagator;
        _eventSource = eventSource;
        _metrics = metrics;

        SuppressActivityOpenTelemetryData = GetSuppressActivityOpenTelemetryData();
        SuppressActivityUrlQuery = GetSuppressActivityUrlQuery();
    }

    private static bool GetSuppressActivityOpenTelemetryData()
    {
        // Default to false if the switch isn't set.
        if (!AppContext.TryGetSwitch("Microsoft.AspNetCore.Hosting.SuppressActivityOpenTelemetryData", out var enabled))
        {
            return false;
        }

        return enabled;
    }

    private static bool GetSuppressActivityUrlQuery()
    {
        // Default to false if the switch isn't set.
        if (!AppContext.TryGetSwitch("Microsoft.AspNetCore.Hosting.SuppressActivityUrlQuery", out var enabled))
        {
            return false;
        }

        return enabled;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void BeginRequest(HttpContext httpContext, HostingApplication.Context context)
    {
        long startTimestamp = 0;

        try
        {
            if (_metrics.IsEnabled())
            {
                context.MetricsTagsFeature ??= new HttpMetricsTagsFeature();
                httpContext.Features.Set<IHttpMetricsTagsFeature>(context.MetricsTagsFeature);

                context.MetricsTagsFeature.Method = httpContext.Request.Method;
                context.MetricsTagsFeature.Protocol = httpContext.Request.Protocol;
                context.MetricsTagsFeature.Scheme = httpContext.Request.Scheme;

                startTimestamp = Stopwatch.GetTimestamp();

                // To keep the hot path short we defer logging in this function to non-inlines
                RecordRequestStartMetrics(context.MetricsTagsFeature.Scheme, context.MetricsTagsFeature.Method);
                context.MetricsEnabled = true;
            }

            if (_eventSource.IsEnabled())
            {
                if (startTimestamp == 0)
                {
                    startTimestamp = Stopwatch.GetTimestamp();
                }

                // To keep the hot path short we defer logging in this function to non-inlines
                RecordRequestStartEventLog(httpContext);
                context.EventLogEnabled = true;
            }

            var diagnosticListenerEnabled = _diagnosticListener.IsEnabled();
            var diagnosticListenerActivityCreationEnabled = (diagnosticListenerEnabled && _diagnosticListener.IsEnabled(ActivityName, httpContext));
            var loggingEnabled = _logger.IsEnabled(LogLevel.Critical);

            if (ActivityCreator.IsActivityCreated(_activitySource, loggingEnabled || diagnosticListenerActivityCreationEnabled))
            {
                context.Activity = StartActivity(httpContext, loggingEnabled || diagnosticListenerActivityCreationEnabled, out var hasDiagnosticListener);
                context.HasDiagnosticListener = hasDiagnosticListener;

                if (context.Activity != null)
                {
                    httpContext.Features.Set<IHttpActivityFeature>(context.HttpActivityFeature);
                }
            }

            if (diagnosticListenerEnabled)
            {
                if (_diagnosticListener.IsEnabled(DeprecatedDiagnosticsBeginRequestKey))
                {
                    if (startTimestamp == 0)
                    {
                        startTimestamp = Stopwatch.GetTimestamp();
                    }

                    RecordBeginRequestDiagnostics(httpContext, startTimestamp);
                }
            }

            // To avoid allocation, return a null scope if the logger is not on at least to some degree.
            if (loggingEnabled)
            {
                // Scope may be relevant for a different level of logging, so we always create it
                // see: https://github.com/aspnet/Hosting/pull/944
                // Scope can be null if logging is not on.
                context.Scope = Log.RequestScope(_logger, httpContext);

                if (_logger.IsEnabled(LogLevel.Information))
                {
                    if (startTimestamp == 0)
                    {
                        startTimestamp = Stopwatch.GetTimestamp();
                    }

                    // Non-inline
                    LogRequestStarting(context);
                }
            }
            context.StartTimestamp = startTimestamp;
        }
        catch (Exception ex)
        {
            CleanupBeginRequest(httpContext, context, ex);
            throw;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void CleanupBeginRequest(HttpContext httpContext, HostingApplication.Context context, Exception exception)
    {
        List<Exception>? cleanupExceptions = null;

        if (context.MetricsEnabled)
        {
            Debug.Assert(context.MetricsTagsFeature != null, "MetricsTagsFeature should be set if MetricsEnabled is true.");

            try
            {
                _metrics.DecrementActiveRequests(context.MetricsTagsFeature.Scheme!, context.MetricsTagsFeature.Method!);
            }
            catch (Exception ex)
            {
                cleanupExceptions ??= [exception];
                cleanupExceptions.Add(ex);
            }
        }

        if (context.Activity is { } activity)
        {
            try
            {
                StopActivity(httpContext, activity, exception, context.HasDiagnosticListener);
            }
            catch (Exception ex)
            {
                cleanupExceptions ??= [exception];
                cleanupExceptions.Add(ex);
            }
        }

        if (context.EventLogEnabled)
        {
            try
            {
                _eventSource.RequestStop();
            }
            catch (Exception ex)
            {
                cleanupExceptions ??= [exception];
                cleanupExceptions.Add(ex);
            }
        }

        if (context.Scope is { } scope)
        {
            try
            {
                scope.Dispose();
            }
            catch (Exception ex)
            {
                cleanupExceptions ??= [exception];
                cleanupExceptions.Add(ex);
            }
        }

        context.Reset();

        if (cleanupExceptions is not null)
        {
            throw new AggregateException(cleanupExceptions);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RequestEnd(HttpContext httpContext, Exception? exception, HostingApplication.Context context)
    {
        // Local cache items resolved multiple items, in order of use so they are primed in cpu pipeline when used
        var startTimestamp = context.StartTimestamp;
        long currentTimestamp = 0;

        try
        {
            // startTimestamp has a value if:
            // - Information logging was enabled at for this request (and calculated time will be wildly wrong)
            //   Is used as proxy to reduce calls to virtual: _logger.IsEnabled(LogLevel.Information)
            // - EventLog or metrics was enabled
            if (startTimestamp != 0)
            {
                currentTimestamp = Stopwatch.GetTimestamp();
                var reachedPipelineEnd = TryGetItem(httpContext, RequestUnhandledKey, out _);

                try
                {
                    // Non-inline
                    LogRequestFinished(context, startTimestamp, currentTimestamp);
                }
                finally
                {
                    if (context.MetricsEnabled)
                    {
                        Debug.Assert(context.MetricsTagsFeature != null, "MetricsTagsFeature should be set if MetricsEnabled is true.");

                        var endpoint = GetOriginalEndpoint(httpContext);
                        var disableHttpRequestDurationMetric = endpoint?.Metadata.GetMetadata<IDisableHttpMetricsMetadata>() != null || context.MetricsTagsFeature.MetricsDisabled;
                        var route = endpoint?.Metadata.GetMetadata<IRouteDiagnosticsMetadata>()?.Route;

                        _metrics.RequestEnd(
                            context.MetricsTagsFeature.Protocol!,
                            context.MetricsTagsFeature.Scheme!,
                            context.MetricsTagsFeature.Method!,
                            route,
                            httpContext.Response.StatusCode,
                            reachedPipelineEnd,
                            exception,
                            context.MetricsTagsFeature.TagsList,
                            startTimestamp,
                            currentTimestamp,
                            disableHttpRequestDurationMetric);
                    }
                }

                if (reachedPipelineEnd)
                {
                    LogRequestUnhandled(context);
                }
            }

            if (_diagnosticListener.IsEnabled())
            {
                if (currentTimestamp == 0)
                {
                    currentTimestamp = Stopwatch.GetTimestamp();
                }

                if (exception == null)
                {
                    // No exception was thrown, request was successful
                    if (_diagnosticListener.IsEnabled(DeprecatedDiagnosticsEndRequestKey))
                    {
                        // Diagnostics is enabled for EndRequest, but it may not be for BeginRequest
                        // so call GetTimestamp if currentTimestamp is zero (from above)
                        RecordEndRequestDiagnostics(httpContext, currentTimestamp);
                    }
                }
                else
                {
                    // Exception was thrown from request
                    if (_diagnosticListener.IsEnabled(DiagnosticsUnhandledExceptionKey))
                    {
                        // Diagnostics is enabled for UnhandledException, but it may not be for BeginRequest
                        // so call GetTimestamp if currentTimestamp is zero (from above)
                        RecordUnhandledExceptionDiagnostics(httpContext, currentTimestamp, exception);
                    }
                }
            }
        }
        finally
        {
            var activity = context.Activity;
            // Always stop activity if it was started.
            // The HTTP activity must be stopped after the HTTP request duration metric is recorded.
            // This order means the activity is ongoing while the metric is recorded and libraries like OTEL
            // can capture the activity as a metric exemplar.
            try
            {
                if (activity is not null)
                {
                    StopActivity(httpContext, activity, exception, context.HasDiagnosticListener);
                }

                if (context.EventLogEnabled)
                {
                    if (exception != null)
                    {
                        // Non-inline
                        _eventSource.UnhandledException();
                    }

                    // Count 500 as failed requests
                    if (httpContext.Response.StatusCode >= 500)
                    {
                        _eventSource.RequestFailed();
                    }
                }
            }
            finally
            {
                // Logging Scope is finished with
                context.Scope?.Dispose();
            }
        }
    }

    private static Endpoint? GetOriginalEndpoint(HttpContext httpContext)
    {
        // Same as HttpExtensions.GetOriginalEndpoint, but avoids allocating HttpContext.Items.
        var endpoint = httpContext.GetEndpoint();
        if (endpoint == null && TryGetItem(httpContext, HttpExtensions.OriginalEndpointKey, out var e) && e is Endpoint originalEndpoint)
        {
            endpoint = originalEndpoint;
        }
        return endpoint;
    }

    private static bool TryGetItem(HttpContext httpContext, object key, out object? value)
    {
        if (httpContext.GetType() == typeof(DefaultHttpContext))
        {
            // DefaultHttpContext.Items is backed by IItemsFeature and creates it on first access.
            // Read the feature directly so a request that never used Items doesn't allocate it here.
            if (httpContext.Features.Get<IItemsFeature>() is not { } itemsFeature)
            {
                value = null;
                return false;
            }

            return itemsFeature.Items.TryGetValue(key, out value);
        }

        return httpContext.Items.TryGetValue(key, out value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ContextDisposed(HostingApplication.Context context)
    {
        if (context.EventLogEnabled)
        {
            _eventSource.RequestStop();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void LogRequestStarting(HostingApplication.Context context)
    {
        // IsEnabled is checked in the caller, so if we are here just log
        var startLog = new HostingRequestStartingLog(context.HttpContext!);
        context.StartLog = startLog;

        _logger.Log(
            logLevel: LogLevel.Information,
            eventId: LoggerEventIds.RequestStarting,
            state: startLog,
            exception: null,
            formatter: HostingRequestStartingLog.Callback);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void LogRequestFinished(HostingApplication.Context context, long startTimestamp, long currentTimestamp)
    {
        // IsEnabled isn't checked in the caller, startTimestamp > 0 is used as a fast proxy check
        // but that may be because diagnostics are enabled, which also uses startTimestamp,
        // so check if we logged the start event
        if (context.StartLog != null)
        {
            var elapsed = Stopwatch.GetElapsedTime(startTimestamp, currentTimestamp);

            _logger.Log(
                logLevel: LogLevel.Information,
                eventId: LoggerEventIds.RequestFinished,
                state: new HostingRequestFinishedLog(context, elapsed),
                exception: null,
                formatter: HostingRequestFinishedLog.Callback);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void LogRequestUnhandled(HostingApplication.Context context)
    {
        _logger.Log(
            logLevel: LogLevel.Information,
            eventId: LoggerEventIds.RequestUnhandled,
            state: new HostingRequestUnhandledLog(context.HttpContext!),
            exception: null,
            formatter: HostingRequestUnhandledLog.Callback);
    }

    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026",
        Justification = "The values being passed into Write have the commonly used properties being preserved with DynamicDependency.")]
    private static void WriteDiagnosticEvent<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TValue>(
        DiagnosticSource diagnosticSource, string name, TValue value)
    {
        diagnosticSource.Write(name, value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void RecordBeginRequestDiagnostics(HttpContext httpContext, long startTimestamp)
    {
        WriteDiagnosticEvent(
            _diagnosticListener,
            DeprecatedDiagnosticsBeginRequestKey,
            new DeprecatedRequestData(httpContext, startTimestamp));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void RecordEndRequestDiagnostics(HttpContext httpContext, long currentTimestamp)
    {
        WriteDiagnosticEvent(
            _diagnosticListener,
            DeprecatedDiagnosticsEndRequestKey,
            new DeprecatedRequestData(httpContext, currentTimestamp));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void RecordUnhandledExceptionDiagnostics(HttpContext httpContext, long currentTimestamp, Exception exception)
    {
        WriteDiagnosticEvent(
            _diagnosticListener,
            DiagnosticsUnhandledExceptionKey,
            new UnhandledExceptionData(httpContext, currentTimestamp, exception));
    }

    private sealed class DeprecatedRequestData
    {
        // Common properties. Properties not in this list could be trimmed.
        [DynamicDependency(nameof(HttpContext.Request), typeof(HttpContext))]
        [DynamicDependency(nameof(HttpContext.Response), typeof(HttpContext))]
        [DynamicDependency(nameof(HttpRequest.Path), typeof(HttpRequest))]
        [DynamicDependency(nameof(HttpRequest.Method), typeof(HttpRequest))]
        [DynamicDependency(nameof(HttpResponse.StatusCode), typeof(HttpResponse))]
        internal DeprecatedRequestData(HttpContext httpContext, long timestamp)
        {
            this.httpContext = httpContext;
            this.timestamp = timestamp;
        }

        // Compatibility with anonymous object property names
        public HttpContext httpContext { get; }
        public long timestamp { get; }

        public override string ToString() => $"{{ {nameof(httpContext)} = {httpContext}, {nameof(timestamp)} = {timestamp} }}";
    }

    private sealed class UnhandledExceptionData
    {
        // Common properties. Properties not in this list could be trimmed.
        [DynamicDependency(nameof(HttpContext.Request), typeof(HttpContext))]
        [DynamicDependency(nameof(HttpContext.Response), typeof(HttpContext))]
        [DynamicDependency(nameof(HttpRequest.Path), typeof(HttpRequest))]
        [DynamicDependency(nameof(HttpRequest.Method), typeof(HttpRequest))]
        [DynamicDependency(nameof(HttpResponse.StatusCode), typeof(HttpResponse))]
        internal UnhandledExceptionData(HttpContext httpContext, long timestamp, Exception exception)
        {
            this.httpContext = httpContext;
            this.timestamp = timestamp;
            this.exception = exception;
        }

        // Compatibility with anonymous object property names
        public HttpContext httpContext { get; }
        public long timestamp { get; }
        public Exception exception { get; }

        public override string ToString() => $"{{ {nameof(httpContext)} = {httpContext}, {nameof(timestamp)} = {timestamp}, {nameof(exception)} = {exception} }}";
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void RecordRequestStartEventLog(HttpContext httpContext)
    {
        _eventSource.RequestStart(httpContext.Request.Method, httpContext.Request.Path);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void RecordRequestStartMetrics(string scheme, string method)
    {
        _metrics.RequestStart(scheme, method);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private Activity? StartActivity(HttpContext httpContext, bool diagnosticsOrLoggingEnabled, out bool hasDiagnosticListener)
    {
        // StartActivity is only called if an Activity is already verified to be created.
        Debug.Assert(ActivityCreator.IsActivityCreated(_activitySource, diagnosticsOrLoggingEnabled),
            "Activity should only be created if diagnostics or logging is enabled.");

        hasDiagnosticListener = false;

        var initializeTags = !SuppressActivityOpenTelemetryData
            ? CreateInitializeActivityTags(httpContext)
            : (TagList?)null;

        var headers = httpContext.Request.Headers;
        var activity = ActivityCreator.CreateFromRemote(
            _activitySource,
            _propagator,
            headers,
            static (object? carrier, string fieldName, out string? fieldValue, out IEnumerable<string>? fieldValues) =>
            {
                fieldValues = default;
                var headers = (IHeaderDictionary)carrier!;
                fieldValue = headers[fieldName];
            },
            ActivityName,
            ActivityKind.Server,
            tags: initializeTags,
            links: null,
            diagnosticsOrLoggingEnabled);
        if (activity is null)
        {
            return null;
        }

        if (!SuppressActivityOpenTelemetryData)
        {
            // Set the initial display name to just the HTTP method.
            // It will be updated to include the route if one is matched.
            activity.DisplayName = HostingTelemetryHelpers.GetActivityDisplayName(httpContext.Request.Method);
        }

        _diagnosticListener.OnActivityImport(activity, httpContext);

        try
        {
            if (_diagnosticListener.IsEnabled(ActivityStartKey))
            {
                hasDiagnosticListener = true;
                StartActivity(activity, httpContext);
            }
            else
            {
                activity.Start();
            }
        }
        catch
        {
            if (!activity.IsStopped)
            {
                activity.Stop();
            }
            throw;
        }

        return activity;
    }

    private TagList CreateInitializeActivityTags(HttpContext httpContext)
    {
        // The tags here are set when the activity is created. They can be used in sampling decisions.
        // Most values in semantic conventions that are present at creation are specified:
        // https://github.com/open-telemetry/semantic-conventions/blob/27735ccca3746d7bb7fa061dfb73d93bcbae2b6e/docs/http/http-spans.md#L581-L592
        // Missing values recommended by the spec are:
        // - http.request.header.<key> (opt-in)
        // - client.port (opt-in)
        // - network.protocol.name (only required if not "http", which is never the case here)
        //
        // Note that these tags are added even if Activity.IsAllDataRequested is false, as they may be used in sampling decisions.

        var request = httpContext.Request;
        var creationTags = new TagList();

        if (httpContext.Connection.RemoteIpAddress is { } remoteIpAddress)
        {
            var remoteIpAddressString = remoteIpAddress.ToString();
            creationTags.Add(HostingTelemetryHelpers.AttributeClientAddress, remoteIpAddressString);
            creationTags.Add(HostingTelemetryHelpers.AttributeNetworkPeerAddress, remoteIpAddressString);

            if (httpContext.Connection.RemotePort is { } remotePort && remotePort > 0)
            {
                creationTags.Add(HostingTelemetryHelpers.AttributeNetworkPeerPort, remotePort);
            }
        }

        if (request.Host.HasValue)
        {
            creationTags.Add(HostingTelemetryHelpers.AttributeServerAddress, request.Host.Host);

            if (HostingTelemetryHelpers.TryGetServerPort(request.Host, request.Scheme, out var port))
            {
                creationTags.Add(HostingTelemetryHelpers.AttributeServerPort, port);
            }
        }

        HostingTelemetryHelpers.SetActivityHttpMethodTags(ref creationTags, request.Method);

        if (request.Headers.TryGetValue(HeaderNames.UserAgent, out var values))
        {
            var userAgent = values.Count > 0 ? values[0] : null;
            if (!string.IsNullOrEmpty(userAgent))
            {
                creationTags.Add(HostingTelemetryHelpers.AttributeUserAgentOriginal, userAgent);
            }
        }

        creationTags.Add(HostingTelemetryHelpers.AttributeUrlScheme, request.Scheme);

        var path = (request.PathBase.HasValue || request.Path.HasValue) ? (request.PathBase + request.Path).ToString() : "/";
        creationTags.Add(HostingTelemetryHelpers.AttributeUrlPath, path);

        if (!SuppressActivityUrlQuery && request.QueryString.Value is { Length: > 0 } queryString)
        {
            creationTags.Add(HostingTelemetryHelpers.AttributeUrlQuery, HostingTelemetryHelpers.GetRedactedQueryString(queryString));
        }

        return creationTags;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void StopActivity(HttpContext httpContext, Activity activity, Exception? exception, bool hasDiagnosticListener)
    {
        try
        {
            if (!SuppressActivityOpenTelemetryData && activity.IsAllDataRequested)
            {
                SetActivityEndTags(httpContext, activity, exception);
            }
        }
        finally
        {
            if (hasDiagnosticListener)
            {
                StopActivity(activity, httpContext);
            }
            else
            {
                activity.Stop();
            }
        }
    }

    private static void SetActivityEndTags(HttpContext httpContext, Activity activity, Exception? exception)
    {
        var response = httpContext.Response;

        activity.SetTag(HostingTelemetryHelpers.AttributeHttpResponseStatusCode, HostingTelemetryHelpers.GetBoxedStatusCode(response.StatusCode));

        if (HostingTelemetryHelpers.TryGetHttpVersion(httpContext.Request.Protocol, out var httpVersion))
        {
            activity.SetTag(HostingTelemetryHelpers.AttributeNetworkProtocolVersion, httpVersion);
        }

        var endpoint = GetOriginalEndpoint(httpContext);
        var route = endpoint?.Metadata.GetMetadata<IRouteDiagnosticsMetadata>()?.Route;
        if (route is not null)
        {
            var resolvedRoute = RouteDiagnosticsHelpers.ResolveHttpRoute(route);
            activity.SetTag(HostingTelemetryHelpers.AttributeHttpRoute, resolvedRoute);
            activity.DisplayName = HostingTelemetryHelpers.GetActivityDisplayName(httpContext.Request.Method, resolvedRoute);
        }

        if (exception != null)
        {
            activity.SetTag(HostingTelemetryHelpers.AttributeErrorType, exception.GetType().FullName);
            activity.SetStatus(ActivityStatusCode.Error);
        }
        else if (HostingTelemetryHelpers.IsErrorStatusCode(response.StatusCode))
        {
            activity.SetTag(HostingTelemetryHelpers.AttributeErrorType, response.StatusCode.ToString(CultureInfo.InvariantCulture));
            activity.SetStatus(ActivityStatusCode.Error);
        }

        if (httpContext.Connection.RemoteIpAddress is { } remoteIpAddress)
        {
            var remoteIpAddressString = remoteIpAddress.ToString();

            // `client.address` is set again (see CreateInitializeActivityTags) in case of
            // other middleware rewriting it (like ForwardedHeadersMiddleware)
            activity.SetTag(HostingTelemetryHelpers.AttributeClientAddress, remoteIpAddressString);
        }
    }

    // These are versions of DiagnosticSource.Start/StopActivity that don't allocate strings per call (see https://github.com/dotnet/corefx/issues/37055)
    // DynamicDependency matches the properties selected in:
    // https://github.com/dotnet/diagnostics/blob/7cc6fbef613cdfe5ff64393120d59d7a15e98bd6/src/Microsoft.Diagnostics.Monitoring.EventPipe/Configuration/HttpRequestSourceConfiguration.cs#L20-L33
    [DynamicDependency(nameof(HttpContext.Request), typeof(HttpContext))]
    [DynamicDependency(nameof(HttpRequest.Scheme), typeof(HttpRequest))]
    [DynamicDependency(nameof(HttpRequest.Host), typeof(HttpRequest))]
    [DynamicDependency(nameof(HttpRequest.PathBase), typeof(HttpRequest))]
    [DynamicDependency(nameof(HttpRequest.QueryString), typeof(HttpRequest))]
    [DynamicDependency(nameof(HttpRequest.Path), typeof(HttpRequest))]
    [DynamicDependency(nameof(HttpRequest.Method), typeof(HttpRequest))]
    [DynamicDependency(nameof(HttpRequest.Headers), typeof(HttpRequest))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(QueryString))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(HostString))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(PathString))]
    // OpenTelemetry gets the context from the context using the DefaultHttpContext.HttpContext property.
    [DynamicDependency(nameof(DefaultHttpContext.HttpContext), typeof(DefaultHttpContext))]
    private Activity StartActivity(Activity activity, HttpContext httpContext)
    {
        activity.Start();
        WriteDiagnosticEvent(_diagnosticListener, ActivityStartKey, httpContext);
        return activity;
    }

    // DynamicDependency matches the properties selected in:
    // https://github.com/dotnet/diagnostics/blob/7cc6fbef613cdfe5ff64393120d59d7a15e98bd6/src/Microsoft.Diagnostics.Monitoring.EventPipe/Configuration/HttpRequestSourceConfiguration.cs#L35-L38
    [DynamicDependency(nameof(HttpContext.Response), typeof(HttpContext))]
    [DynamicDependency(nameof(HttpResponse.StatusCode), typeof(HttpResponse))]
    [DynamicDependency(nameof(HttpResponse.Headers), typeof(HttpResponse))]
    // OpenTelemetry gets the context from the context using the DefaultHttpContext.HttpContext property.
    [DynamicDependency(nameof(DefaultHttpContext.HttpContext), typeof(DefaultHttpContext))]
    private void StopActivity(Activity activity, HttpContext httpContext)
    {
        // Stop sets the end time if it was unset, but we want it set before we issue the write
        // so we do it now.
        if (activity.Duration == TimeSpan.Zero)
        {
            activity.SetEndTime(DateTime.UtcNow);
        }
        try
        {
            WriteDiagnosticEvent(_diagnosticListener, ActivityStopKey, httpContext);
        }
        finally
        {
            activity.Stop();    // Resets Activity.Current (we want this after the Write)
        }
    }

    private static class Log
    {
        public static IDisposable? RequestScope(ILogger logger, HttpContext httpContext)
        {
            return logger.BeginScope(new HostingLogScope(httpContext));
        }

        private sealed class HostingLogScope : IReadOnlyList<KeyValuePair<string, object>>
        {
            private readonly string _path;
            private readonly string _traceIdentifier;

            private string? _cachedToString;

            public int Count => 2;

            public KeyValuePair<string, object> this[int index]
            {
                get
                {
                    if (index == 0)
                    {
                        return new KeyValuePair<string, object>("RequestId", _traceIdentifier);
                    }
                    else if (index == 1)
                    {
                        return new KeyValuePair<string, object>("RequestPath", _path);
                    }

                    throw new ArgumentOutOfRangeException(nameof(index));
                }
            }

            public HostingLogScope(HttpContext httpContext)
            {
                _traceIdentifier = httpContext.TraceIdentifier;
                _path = (httpContext.Request.PathBase.HasValue
                         ? httpContext.Request.PathBase + httpContext.Request.Path
                         : httpContext.Request.Path).ToString();
            }

            public override string ToString()
            {
                if (_cachedToString == null)
                {
                    _cachedToString = string.Format(
                        CultureInfo.InvariantCulture,
                        "RequestPath:{0} RequestId:{1}",
                        _path,
                        _traceIdentifier);
                }

                return _cachedToString;
            }

            public IEnumerator<KeyValuePair<string, object>> GetEnumerator()
            {
                for (var i = 0; i < Count; ++i)
                {
                    yield return this[i];
                }
            }

            IEnumerator IEnumerable.GetEnumerator()
            {
                return GetEnumerator();
            }
        }
    }
}
