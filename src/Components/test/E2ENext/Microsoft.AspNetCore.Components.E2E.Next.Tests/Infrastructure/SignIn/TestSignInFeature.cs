// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

// Lets tests sign browser contexts in as users of the apps (see TestSignInExtensions): it adds the test sign-in to every
// app that the test starts, as a service override that applies only to apps that use authentication.
internal sealed class TestSignInFeature : TestFeature
{
    public override void OnAppStarting(ITestFeatureHost test, AppStartOptions options)
        => options.ConfigureTestServices(AddToApp);

    // Runs in the app's process.
    internal static void AddToApp(IServiceCollection services)
    {
        if (TestSignIn.IsUsedBy(services))
        {
            TestSignIn.AddTo(services);
        }
    }
}
