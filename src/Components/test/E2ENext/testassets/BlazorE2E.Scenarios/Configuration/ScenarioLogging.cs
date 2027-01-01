// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;

namespace BlazorE2E.Scenarios.Configuration;

/// <summary>
/// The logging of the WebAssembly apps: the <c>Logging</c> section of the app's configuration (its <c>appsettings.json</c>),
/// and the custom logger of <c>WebAssemblyLoggingTest</c>, for the tests that ask for it with the
/// <c>scenarios.customLogger</c> option of <c>Blazor.start</c>. The other tests don't get its copy of every warning and
/// error.
/// </summary>
public static class ScenarioLogging
{
    public static ILoggingBuilder AddScenarioLogging(this ILoggingBuilder logging, IConfiguration configuration)
    {
        logging.AddConfiguration(configuration.GetSection("Logging"));
        logging.Services.AddSingleton<ILoggerProvider>(services =>
        {
            var js = (IJSInProcessRuntime)services.GetRequiredService<IJSRuntime>();
            return js.Invoke<bool>("isScenarioCustomLoggerRequested")
                ? new PrependMessageLoggerProvider(configuration["Logging:PrependMessage:Message"], js)
                : NullLoggerProvider.Instance;
        });

        return logging;
    }
}
