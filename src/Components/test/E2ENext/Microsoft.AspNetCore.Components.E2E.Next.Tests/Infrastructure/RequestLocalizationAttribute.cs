// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Takes the culture of each request of the Blazor Web App from the request (the <c>culture</c> and <c>ui-culture</c>
/// query parameters, the culture cookie, or the browser's languages), with request localization as a service override.
/// The cultures are en-US, the default, fr-FR, and es-ES.
/// </summary>
public sealed class RequestLocalizationAttribute : TestOptionAttribute
{
    private static readonly string[] Cultures = ["en-US", "fr-FR", "es-ES"];

    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.App.ConfigureTestServices(static services => services.AddTransient<IStartupFilter, RequestLocalizationStartupFilter>());
    }

    // Runs request localization before the app's pipeline.
    private sealed class RequestLocalizationStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.UseRequestLocalization(options =>
            {
                options.AddSupportedCultures(Cultures);
                options.AddSupportedUICultures(Cultures);
                options.SetDefaultCulture(Cultures[0]);
            });
            next(app);
        };
    }
}
