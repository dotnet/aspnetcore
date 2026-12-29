// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using Microsoft.AspNetCore.Hosting;
using Moq;
using Xunit;

namespace Microsoft.AspNetCore.Server.HttpSys;

public class WebHostBuilderHttpSysExtensionsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UseHttpSysThrowsWithoutConfiguringHost(bool configureOptions)
    {
        var hostBuilder = new Mock<IWebHostBuilder>(MockBehavior.Strict);
        var callbackInvoked = false;

        var exception = Assert.Throws<PlatformNotSupportedException>(() =>
        {
            if (configureOptions)
            {
                hostBuilder.Object.UseHttpSys(_ => callbackInvoked = true);
            }
            else
            {
                hostBuilder.Object.UseHttpSys();
            }
        });

        Assert.Equal("HTTP.sys is unavailable in this .NET build.", exception.Message);
        Assert.False(callbackInvoked);
        hostBuilder.VerifyNoOtherCalls();
    }
}
