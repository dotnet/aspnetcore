// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Web;
using Components.TestServer.RazorComponents;
using Components.TestServer.RazorComponents.Pages.Forms;
using Components.TestServer.RazorComponents.Pages.PersistentState;
using Components.TestServer.RazorComponents.Pages.Redirections;
using Components.TestServer.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using TestContentPackage;
using TestContentPackage.Services;

namespace TestServer;

public class RazorComponentEndpointsStartup<TRootComponent>
{
    public RazorComponentEndpointsStartup(IConfiguration configuration)
    {
        Configuration = configuration;
    }

    public IConfiguration Configuration { get; }

    // This method gets called by the runtime. Use this method to add services to the container.
    public void ConfigureServices(IServiceCollection services)
    {
        var enableUrlNavigation = !Configuration.GetValue<bool>("DisableUrlDrivenNavigation");
        TestFeatureSwitches.SetUrlBasedQuickGridNavigationAndSorting(enableUrlNavigation);

        if (Configuration.GetValue<bool>("EnableCultureTesting"))
        {
            services.AddControllers();
        }
        services.AddSingleton<IStringLocalizerFactory>(
            new TestStringLocalizerFactory(ClientValidationLocalizationData.Translations));
        services.AddSingleton<ExternalNavigationTarget>();
        services.AddValidation(options =>
            options.Resolvers.Add(new BasicTestApp.FormsTest.AsyncValidationResolver()));

        // Increase 10 MB hub message limit (default 32 KB)
        if (Configuration.GetValue<bool>("AllowLargeHubMessages"))
        {
            services.Configure<Microsoft.AspNetCore.SignalR.HubOptions>(o =>
            {
                o.MaximumReceiveMessageSize = 10 * 1024 * 1024;
            });
        }

        var razorComponentsBuilder = services.AddRazorComponents(options =>
        {
            options.MaxFormMappingErrorCount = 10;
            options.MaxFormMappingRecursionDepth = 5;
            options.MaxFormMappingCollectionSize = 100;
        })
            .RegisterPersistentService<InteractiveServerService>(RenderMode.InteractiveServer)
            .RegisterPersistentService<InteractiveAutoService>(RenderMode.InteractiveAuto)
            .RegisterPersistentService<InteractiveWebAssemblyService>(RenderMode.InteractiveWebAssembly)
            .AddInteractiveServerComponents(options =>
            {
                if (Configuration.GetValue<bool>("DisableReconnectionCache"))
                {
                    // This disables the reconnection cache, which forces the server to persist the circuit state.
                    options.DisconnectedCircuitMaxRetained = 0;
                    options.DetailedErrors = true;
                }
                if (Configuration.GetValue<bool>("DisableCircuitPersistence"))
                {
                    // This disables the circuit persistence.
                    // In combination with DisableReconnectionCache this means that a disconnected client will always
                    // be rejected on reconnection/resume attempts.
                    options.PersistedCircuitInMemoryMaxRetained = 0;
                    options.DetailedErrors = true;
                }
                var retentionPeriod = Configuration.GetValue<int?>("PersistedCircuitRetentionPeriod");
                if (retentionPeriod.HasValue)
                {
                    // This sets both in-memory and distributed persisted circuit retention periods to the specified value in milliseconds.
                    // This setting can be used to test expiration of persisted circuit state, including client-held state in case of graceful pause.
                    options.PersistedCircuitInMemoryRetentionPeriod = TimeSpan.FromMilliseconds(retentionPeriod.Value);
                    options.PersistedCircuitDistributedRetentionPeriod = TimeSpan.FromMilliseconds(retentionPeriod.Value);
                }
                options.RootComponents.RegisterForJavaScript<TestContentPackage.PersistentComponents.ComponentWithPersistentState>("dynamic-js-root-counter");
            })
            .AddAuthenticationStateSerialization(options =>
            {
                bool.TryParse(Configuration["SerializeAllClaims"], out var serializeAllClaims);
                options.SerializeAllClaims = serializeAllClaims;
            });

        if (Configuration.GetValue<bool>("EnforceServerCultureOnClient"))
        {
            Configuration["Components:UseCultureFromServer"] = "true";
        }
        else
        {
            Configuration["Components:UseCultureFromServer"] = "false";
        }

        razorComponentsBuilder.AddInteractiveWebAssemblyComponents();

        if (Configuration.GetValue<bool>("UseHybridCache"))
        {
            services.AddHybridCache();
        }

        services.AddScoped<InteractiveWebAssemblyService>();
        services.AddScoped<InteractiveServerService>();
        services.AddScoped<InteractiveAutoService>();

        // Register custom serializer for E2E testing of persistent component state serialization extensibility
        services.AddSingleton<PersistentComponentStateSerializer<int>, CustomIntSerializer>();

        services.AddHttpContextAccessor();
        services.AddAuthentication(AuthorizeRedirectAuthenticationHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, AuthorizeRedirectAuthenticationHandler>(
                AuthorizeRedirectAuthenticationHandler.SchemeName,
                _ => { });
        services.AddAuthorization();
        services.AddSingleton<AsyncOperationService>();
        services.AddCascadingAuthenticationState();
        services.AddSingleton<WebSocketCompressionConfiguration>();

        var circuitContextAccessor = new TestCircuitContextAccessor();
        services.AddSingleton<CircuitHandler>(circuitContextAccessor);
        services.AddSingleton(circuitContextAccessor);

        services.AddScoped<PauseTrackingHandler>();
        services.AddScoped<CircuitHandler>(sp => sp.GetRequiredService<PauseTrackingHandler>());

        services.AddSingleton<AutoPauseTestStreamGate>();
    }

    // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
    public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
    {
        var enUs = new CultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentCulture = enUs;
        CultureInfo.DefaultThreadCurrentUICulture = enUs;

        if (env.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
        }

        app.Map("/subdir", app =>
        {
            app.Map("/reexecution", reexecutionApp =>
            {
                app.Map("/trigger-404", app =>
                {
                    app.Run(async context =>
                    {
                        context.Response.StatusCode = 404;
                        await context.Response.WriteAsync("Triggered a 404 status code.");
                    });
                });
                reexecutionApp.UseStatusCodePagesWithReExecute("/not-found-reexecute", createScopeForStatusCodePages: true);
                reexecutionApp.UseRouting();
                reexecutionApp.UseAuthentication();
                reexecutionApp.UseAuthorization();
                reexecutionApp.UseAntiforgery();
                ConfigureEndpoints(reexecutionApp, env);
            });
            app.Map("/interactive-reexecution", reexecutionApp =>
            {
                reexecutionApp.UseStatusCodePagesWithReExecute("/not-found-reexecute-interactive", createScopeForStatusCodePages: true);
                reexecutionApp.UseRouting();
                reexecutionApp.UseAuthentication();
                reexecutionApp.UseAuthorization();
                reexecutionApp.UseAntiforgery();
                ConfigureEndpoints(reexecutionApp, env);
            });

            ConfigureSubdirPipeline(app, env);
        });

        app.Map("/outside-base", outsideBaseApp =>
        {
            ConfigureSubdirPipeline(outsideBaseApp, env);
        });
    }

    private void ConfigureSubdirPipeline(IApplicationBuilder app, IWebHostEnvironment env)
    {

        if (Configuration.GetValue<bool>("EnableCultureTesting"))
        {
            app.UseRequestLocalization(options =>
            {
                options.AddSupportedCultures("en-US", "fr-FR", "es-ES");
                options.AddSupportedUICultures("en-US", "fr-FR", "es-ES");
                options.RequestCultureProviders.Clear();
                options.RequestCultureProviders.Add(new CookieRequestCultureProvider());
                options.SetDefaultCulture("en-US");
            });
        }
        else
        {
            app.UseRequestLocalization(options =>
            {
                options.RequestCultureProviders.Clear();
                options.SetDefaultCulture("en-US");
            });
        }

        if (!env.IsDevelopment())
        {
            app.UseExceptionHandler("/Error", createScopeForErrors: true);
        }

        app.UseWebSockets();
        app.UseRouting();
        UseFakeAuthState(app);
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();

        app.UseRequestLocalization(new RequestLocalizationOptions
        {
            DefaultRequestCulture = new RequestCulture("en-US"),
            SupportedCultures = [new CultureInfo("en-US"), new CultureInfo("es-ES"), new CultureInfo("fr"), new CultureInfo("fr-FR"), new CultureInfo("de")],
            SupportedUICultures = [new CultureInfo("en-US"), new CultureInfo("es-ES"), new CultureInfo("fr"), new CultureInfo("fr-FR"), new CultureInfo("de")],
        });

        app.Use((ctx, nxt) =>
        {
            if (ctx.Request.Query.ContainsKey("add-csp"))
            {
                ctx.Response.Headers.Add("Content-Security-Policy", "script-src 'self' 'unsafe-inline'");
            }
            return nxt();
        });
        app.Use(async (context, next) =>
        {
            if (context.Request.Path != "/nav/streaming-redirect-destination"
                || !context.Request.Headers.Accept.ToString().Contains("blazor-enhanced-nav"))
            {
                await next();
                return;
            }

            var originalBody = context.Response.Body;
            var originalBodyFeature = context.Features.Get<IHttpResponseBodyFeature>()!;
            var operations = context.RequestServices.GetRequiredService<AsyncOperationService>();
            await using var buffer = new BufferedStreamingResponseStream(async cancellationToken =>
            {
                await originalBodyFeature.StartAsync(cancellationToken);
                operations.Complete(context.Request.Query["operation"].ToString());
            });
            context.Response.Body = buffer;
            try
            {
                await next();
            }
            catch (InvalidOperationException exception) when (exception.Message == "Streaming redirect error")
            {
                context.RequestServices.GetRequiredService<ILogger<RazorComponentEndpointsStartup<TRootComponent>>>()
                    .LogInformation("Expected streaming test error: {Message}", exception.Message);
            }
            finally
            {
                context.Response.Body = originalBody;
            }

            // Model a buffering proxy: deliver the initial document and the real renderer's error frame together.
            buffer.Position = 0;
            await buffer.CopyToAsync(originalBody, context.RequestAborted);
        });
        ConfigureEndpoints(app, env);
    }

    private sealed class BufferedStreamingResponseStream(Func<CancellationToken, Task> startResponse) : MemoryStream
    {
        public override Task FlushAsync(CancellationToken cancellationToken) => startResponse(cancellationToken);

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await startResponse(cancellationToken);
            await base.WriteAsync(buffer, cancellationToken);
        }
    }

    private void ConfigureEndpoints(IApplicationBuilder app, IWebHostEnvironment env)
    {
        _ = app.UseEndpoints(endpoints =>
        {
            if (Configuration.GetValue<bool>("EnableCultureTesting"))
            {
                endpoints.MapControllers();
            }

            var contentRootStaticAssetsPath = Path.Combine(env.ContentRootPath, "Components.TestServer.staticwebassets.endpoints.json");
            if (File.Exists(contentRootStaticAssetsPath))
            {
                endpoints.MapStaticAssets(contentRootStaticAssetsPath);
            }
            else
            {
                endpoints.MapStaticAssets();
            }

            _ = endpoints.MapRazorComponents<TRootComponent>()
                .AddAdditionalAssemblies(Assembly.Load("TestContentPackage"))
                .AddAdditionalAssemblies(Assembly.Load("Components.WasmMinimal"))
                .AddInteractiveServerRenderMode(options =>
                {
                    var config = app.ApplicationServices.GetRequiredService<WebSocketCompressionConfiguration>();
                    options.DisableWebSocketCompression = config.IsCompressionDisabled;

                    options.ContentSecurityFrameAncestorsPolicy = config.CspPolicy;

                    options.ConfigureWebSocketAcceptContext = config.ConfigureWebSocketAcceptContext;
                })
                .AddInteractiveWebAssemblyRenderMode(options => options.PathPrefix = "/WasmMinimal")
                .WithBrowserOptions(config =>
                {
                    config.LogLevel = Configuration.GetValue<Microsoft.Extensions.Logging.LogLevel?>("BrowserConfigurationLogLevel");
                    config.StaticServer.PreserveDom = Configuration.GetValue<bool?>("BrowserConfigurationPreserveDom");
                    if (Configuration.GetValue<double?>("BrowserConfigurationCircuitInactivityTimeoutMs") is { } inactivityTimeout)
                    {
                        config.StaticServer.CircuitInactivityTimeout = TimeSpan.FromMilliseconds(inactivityTimeout);
                    }
                    config.InteractiveServer.ReconnectionMaxRetries = Configuration.GetValue<int?>("BrowserConfigurationReconnectionMaxRetries");
                    if (Configuration.GetValue<double?>("BrowserConfigurationReconnectionRetryIntervalMs") is { } retryInterval)
                    {
                        config.InteractiveServer.ReconnectionRetryInterval = TimeSpan.FromMilliseconds(retryInterval);
                    }
                    config.InteractiveWebAssembly.ApplicationCulture = Configuration["BrowserConfigurationApplicationCulture"];
                    if (config.InteractiveWebAssembly.ApplicationCulture is not null)
                    {
                        config.InteractiveWebAssembly.EnvironmentVariables["BROWSER_CONFIGURATION_USE_APPLICATION_CULTURE"] = "true";
                    }
                    var environmentName = Configuration["BrowserConfigurationEnvironmentName"];
                    if (environmentName is not null)
                    {
                        config.InteractiveWebAssembly.EnvironmentName = environmentName;
                    }
                    config.InteractiveWebAssembly.EnvironmentVariables["MY_TEST_VAR"] = "test-value-from-server";
                    config.InteractiveWebAssembly.EnvironmentVariables["ANOTHER_TEST_VAR"] = "another-test-value";
                    if (string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_E2E_OUT_OF_PROCESS_RENDERER"), "true", StringComparison.OrdinalIgnoreCase)
                        || Configuration.GetValue<bool>("EnableOutOfProcessRenderer"))
                    {
                        config.InteractiveWebAssembly.EnvironmentVariables["__BLAZOR_WEBASSEMBLY_OUT_OF_PROCESS_RENDERER"] = "true";
                    }
                });

            NotEnabledStreamingRenderingComponent.MapEndpoints(endpoints);
            StreamingRenderingForm.MapEndpoints(endpoints);
            InteractiveStreamingRenderingComponent.MapEndpoints(endpoints);

            MapEnhancedNavigationEndpoints(endpoints);
            endpoints.MapAutoPauseTestEndpoints();
        });
    }

    internal static void UseFakeAuthState(IApplicationBuilder app)
    {
        app.Use((HttpContext context, Func<Task> next) =>
        {
            // Completely insecure fake auth system with no password for tests. Do not do anything like this in real apps.
            // It accepts a query parameter 'username' and then sets or deletes a cookie to hold that, and supplies a principal
            // using this username (taken either from the cookie or query param).
            string GetQueryOrDefault(string queryKey, string defaultValue) =>
                context.Request.Query.TryGetValue(queryKey, out var value) ? value : defaultValue;

            const string cookieKey = "fake_username";
            var username = GetQueryOrDefault("username", context.Request.Cookies[cookieKey]);

            if (context.Request.Query.ContainsKey("username"))
            {
                if (string.IsNullOrEmpty(username))
                {
                    context.Response.Cookies.Delete(cookieKey);
                }
                else
                {
                    // Expires when browser is closed, so tests won't interfere with each other
                    context.Response.Cookies.Append(cookieKey, username);
                }
            }

            var nameClaimType = GetQueryOrDefault("nameClaimType", ClaimTypes.Name);
            var roleClaimType = GetQueryOrDefault("roleClaimType", ClaimTypes.Role);

            if (!string.IsNullOrEmpty(username))
            {
                var claims = new List<Claim>
                {
                    new Claim(nameClaimType, username),
                    new Claim(roleClaimType, "test-role-1"),
                    new Claim(roleClaimType, "test-role-2"),
                    new Claim("test-claim", "Test claim value"),
                };

                context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "FakeAuthenticationType", nameClaimType, roleClaimType));
            }

            return next();
        });
    }

    private static void MapEnhancedNavigationEndpoints(IEndpointRouteBuilder endpoints)
    {
        // Used when testing that enhanced nav can show non-HTML responses (which it does by doing a full navigation)
        endpoints.Map("/nav/non-html-response", () => "Hello, this is plain text");

        // Used when testing that enhanced nav displays content even if the response is an error status code
        endpoints.Map("/nav/give-404-with-content", async (HttpResponse response) =>
        {
            response.StatusCode = 404;
            response.ContentType = "text/html";
            await response.WriteAsync("<h1>404</h1><p>Sorry, there's nothing here! This is a custom server-generated 404 message.</p>");
        });

        // Used when testing that enhanced nav includes "Accept: text/html"
        endpoints.Map("/nav/list-headers", async (HttpRequest request, HttpResponse response) =>
        {
            // We have to accept enanced nav explicitly since the test is checking what headers are sent for enhanced nav requests
            // Otherwise, the client will retry as a non-enhanced-nav request and the UI won't show the enhanced nav headers
            response.Headers.Add("blazor-enhanced-nav", "allow");

            response.ContentType = "text/html";
            await response.WriteAsync("<ul id='all-headers'>");
            foreach (var header in request.Headers)
            {
                await response.WriteAsync($"<li>{HttpUtility.HtmlEncode(header.Key)}: {HttpUtility.HtmlEncode(header.Value)}</li>");
            }
            await response.WriteAsync("</ul>");
        });

        // Used in the redirection to non-Blazor endpoints tests
        endpoints.MapGet("redirect/nonblazor/get", PerformRedirection);
        endpoints.MapPost("redirect/nonblazor/post", PerformRedirection);

        endpoints.Map("/redirect/outside-base", (HttpRequest request, HttpResponse response) =>
        {
            var returnUrl = $"{request.PathBase}{request.Path}";
            response.Redirect($"/outside-base/account/login?ReturnUrl={Uri.EscapeDataString(returnUrl)}");
            return Task.CompletedTask;
        });

        endpoints.MapPost("/redirect/outside-base-post", (HttpResponse response, int statusCode) =>
        {
            response.StatusCode = statusCode;
            response.Headers.Location = "/outside-base/redirect/post-result";
        });

        endpoints.MapPost("/redirect/post-result", async (HttpRequest request, HttpResponse response) =>
        {
            var form = await request.ReadFormAsync();
            response.Headers["blazor-enhanced-nav"] = "allow";
            response.ContentType = "text/html";
            await response.WriteAsync($"<html><head><base href='{request.PathBase}/' /></head><body><h1 id='post-result'>{HttpUtility.HtmlEncode(form["message"])}</h1></body></html>");
        });

        endpoints.MapGet("/redirect/streaming", (HttpRequest request, HttpResponse response, bool outsideBase, string operation) =>
        {
            var pathBase = outsideBase ? "/outside-base" : request.PathBase.ToString();
            response.Redirect($"{pathBase}/nav/streaming-redirect-destination?operation={Uri.EscapeDataString(operation)}");
        });

        endpoints.MapGet("globally-interactive/startup-redirect", (HttpContext context) =>
        {
            context.Response.Redirect($"{context.Request.PathBase}/globally-interactive/startup/Counter");
        });

        // Used when testing enhanced navigation to non-Blazor endpoints
        endpoints.Map("/nav/non-blazor-html-response", async (HttpResponse response) =>
        {
            response.ContentType = "text/html";
            await response.WriteAsync("<html><body><h1>This is a non-Blazor endpoint</h1><p>That's all</p></body></html>");
        });

        endpoints.MapPost("api/antiforgery-form", (
            [FromForm] string value,
            [FromForm(Name = "__RequestVerificationToken")] string? inFormCsrfToken,
            [FromHeader(Name = "RequestVerificationToken")] string? inHeaderCsrfToken) =>
        {
            // We shouldn't get this far without a valid CSRF token, but we'll double check it's there.
            if (string.IsNullOrEmpty(inFormCsrfToken) && string.IsNullOrEmpty(inHeaderCsrfToken))
            {
                throw new InvalidOperationException("Invalid POST to api/antiforgery-form!");
            }

            return TypedResults.Text($"<p id='pass'>Hello {value}!</p>", "text/html");
        });

        endpoints.Map("/forms/endpoint-that-never-finishes-rendering", (HttpResponse response, CancellationToken token) =>
        {
            return Task.Delay(Timeout.Infinite, token);
        });

        endpoints.Map("/test-formaction", () => "Formaction url");

        static Task PerformRedirection(
            HttpRequest request,
            HttpResponse response,
            ExternalNavigationTarget externalNavigationTarget)
        {
            response.Redirect(request.Query["external"] == "true"
                ? externalNavigationTarget.Uri.AbsoluteUri
                : $"{request.PathBase}/nav/scroll-to-hash#some-content");
            return Task.CompletedTask;
        }
    }

    private sealed class AuthorizeRedirectAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "AuthorizeRedirect";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
            => Task.FromResult(AuthenticateResult.NoResult());

        protected override Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            var returnUrl = $"{Request.PathBase}{Request.Path}{Request.QueryString}";
            Response.Redirect($"{Request.PathBase}/account/login?ReturnUrl={Uri.EscapeDataString(returnUrl)}");

            return Task.CompletedTask;
        }
    }
}
