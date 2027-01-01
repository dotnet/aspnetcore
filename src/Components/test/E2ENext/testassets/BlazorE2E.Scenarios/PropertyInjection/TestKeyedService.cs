// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Extensions.DependencyInjection;

namespace BlazorE2E.Scenarios.PropertyInjection;

public sealed class TestKeyedService
{
    public const string Key1 = "keyed-service-1";

    public object Value { get; private init; }

    public static TestKeyedService Create(object value)
    {
        return new()
        {
            Value = value,
        };
    }

    internal static void Register(IServiceCollection services)
    {
        services.AddKeyedSingleton(Key1, Create("value-1"));
        services.AddKeyedSingleton(TestServiceKey.ServiceB, Create("value-2"));
    }
}

public enum TestServiceKey
{
    ServiceA,
    ServiceB,
}
