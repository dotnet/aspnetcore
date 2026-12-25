// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PackageConsumer.Tests;

[UITest]
public partial class PackageConsumerUITest : UITest
{
    [TestMethod]
    public void PackageConsumerCompiles()
    {
        new ServerStartOptions().ConfigureServices(UseConsumerServices);
    }

    public static void UseConsumerServices(IServiceCollection services)
    {
    }
}
