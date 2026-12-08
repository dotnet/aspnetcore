// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using TestApp.Services;

namespace TestApp.E2E.Tests.ServiceOverrides;

// Weather service that returns its forecasts when the test releases the "weather-data" lock.
sealed class LockableWeatherService(TestSessionContext test) : IWeatherService
{
    public const string LockName = "weather-data";

    public async Task<WeatherForecast[]> GetForecastsAsync()
    {
        await test.WaitForLockAsync(LockName);

        return
        [
            new()
            {
                Date = new DateOnly(2025, 7, 1),
                TemperatureC = 25,
                Summary = "TestSunny"
            },
            new()
            {
                Date = new DateOnly(2025, 7, 2),
                TemperatureC = 18,
                Summary = "TestCloudy"
            }
        ];
    }
}