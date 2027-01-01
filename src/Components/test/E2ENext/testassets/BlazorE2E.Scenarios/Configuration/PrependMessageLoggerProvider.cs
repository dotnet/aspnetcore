// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace BlazorE2E.Scenarios.Configuration;

/// <summary>
/// A custom logger of a WebAssembly app, which writes each message to the browser's console with a prefix. Its alias lets
/// the app's configuration set its levels (<c>Logging:PrependMessage:LogLevel</c>). From the Selenium suite's
/// BasicTestApp, which wrote through the framework's internal console logger.
/// </summary>
[ProviderAlias("PrependMessage")]
internal sealed class PrependMessageLoggerProvider(string message, IJSInProcessRuntime js) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new PrependMessageLogger(message, js);

    public void Dispose()
    {
    }

    private sealed class PrependMessageLogger(string message, IJSInProcessRuntime js) : ILogger
    {
        public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel is not LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var text = $"[{message}] {formatter(state, exception)}";
            if (exception is not null)
            {
                text += Environment.NewLine + exception;
            }

            var consoleMethod = logLevel switch
            {
                LogLevel.Trace or LogLevel.Debug => "console.debug",
                LogLevel.Information => "console.info",
                LogLevel.Warning => "console.warn",
                _ => "console.error",
            };
            js.InvokeVoid(consoleMethod, text);
        }
    }
}
