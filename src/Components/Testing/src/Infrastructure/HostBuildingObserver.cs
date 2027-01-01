// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.Hosting;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

// Applies TestHarness.ConfigureHost to each host that the process builds, through the "HostBuilding" event of the
// "Microsoft.Extensions.Hosting" DiagnosticListener, which every host builder raises when the app builds the host, after
// the app has registered its services. WebApplicationFactory uses the same event.
//
// Only HostingEventObserver.OnNext uses the hosting types, and it runs only when a host is built. A process that gets the
// startup hook but builds no host, such as the dotnet run command that starts an app, doesn't load the hosting assemblies.
internal sealed class HostBuildingObserver : IObserver<DiagnosticListener>
{
    private readonly Assembly _testAssembly;

    internal HostBuildingObserver(Assembly testAssembly)
    {
        _testAssembly = testAssembly;
    }

    public void OnNext(DiagnosticListener listener)
    {
        if (listener.Name == "Microsoft.Extensions.Hosting")
        {
            listener.Subscribe(new HostingEventObserver(_testAssembly));
        }
    }

    public void OnError(Exception error) { }

    public void OnCompleted() { }

    private sealed class HostingEventObserver : IObserver<KeyValuePair<string, object?>>
    {
        private readonly Assembly _testAssembly;

        internal HostingEventObserver(Assembly testAssembly)
        {
            _testAssembly = testAssembly;
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (value.Key == "HostBuilding" && value.Value is IHostBuilder hostBuilder)
            {
                hostBuilder.ConfigureServices((context, services) => TestHarness.ConfigureHost(context, services, _testAssembly));
            }
        }

        public void OnError(Exception error) { }

        public void OnCompleted() { }
    }
}
