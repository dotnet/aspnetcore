// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Localizes validation in the Blazor Web App, as a service override, as the Selenium suite's app did for all its tests:
/// an <see cref="IStringLocalizerFactory"/> with in-memory French and German strings, and request localization that takes
/// the culture from the <c>culture</c> query parameter.
/// </summary>
public sealed class ClientValidationLocalizationAttribute : TestOptionAttribute
{
    private static readonly CultureInfo[] Cultures = [new("en-US"), new("fr"), new("de")];

    private static readonly Dictionary<string, Dictionary<string, string>> Translations = new(StringComparer.Ordinal)
    {
        ["fr"] = new(StringComparer.Ordinal)
        {
            ["Email Address"] = "Adresse e-mail",
            ["Age"] = "Âge",
            ["RequiredKey"] = "Le champ {0} est requis (fr)",
            ["RangeKey"] = "Le champ {0} doit être entre {1} et {2} (fr)",
        },
        ["de"] = new(StringComparer.Ordinal)
        {
            ["Email Address"] = "E-Mail-Adresse",
            ["Age"] = "Alter",
            ["RequiredKey"] = "Das Feld {0} ist erforderlich (de)",
            ["RangeKey"] = "Das Feld {0} muss zwischen {1} und {2} liegen (de)",
        },
    };

    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.App.ConfigureTestServices(Register);
    }

    private static void Register(IServiceCollection services)
    {
        services.AddSingleton<IStringLocalizerFactory, TranslationsLocalizerFactory>();
        services.AddTransient<IStartupFilter, RequestLocalizationStartupFilter>();
    }

    // Runs request localization before the app's pipeline.
    private sealed class RequestLocalizationStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.UseRequestLocalization(options =>
            {
                options.SetDefaultCulture("en-US");
                options.SupportedCultures = Cultures;
                options.SupportedUICultures = Cultures;
            });
            next(app);
        };
    }

    // The same localizer for every resource; it reads the current UI culture when it looks a string up.
    private sealed class TranslationsLocalizerFactory : IStringLocalizerFactory
    {
        private readonly TranslationsLocalizer _localizer = new();

        public IStringLocalizer Create(Type resourceSource) => _localizer;

        public IStringLocalizer Create(string baseName, string location) => _localizer;
    }

    private sealed class TranslationsLocalizer : IStringLocalizer
    {
        public LocalizedString this[string name]
            => Translations.TryGetValue(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, out var strings) && strings.TryGetValue(name, out var value)
                ? new LocalizedString(name, value, resourceNotFound: false)
                : new LocalizedString(name, name, resourceNotFound: true);

        public LocalizedString this[string name, params object[] arguments]
            => this[name] is { ResourceNotFound: false } localized
                ? new LocalizedString(name, string.Format(CultureInfo.CurrentCulture, localized.Value, arguments), resourceNotFound: false)
                : this[name];

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }
}
