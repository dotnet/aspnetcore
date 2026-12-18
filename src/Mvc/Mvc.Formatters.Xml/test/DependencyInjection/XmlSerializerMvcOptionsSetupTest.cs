// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Logging.Abstractions;

namespace Microsoft.Extensions.DependencyInjection;

public class XmlSerializerMvcOptionsSetupTest
{
    [Theory]
    [InlineData(typeof(System.Xml.Linq.XElement))]
    [InlineData(typeof(System.Xml.XmlDocument))]
    public void SuppressesChildValidationForXmlTypes(Type modelType)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMvcCore().AddXmlSerializerFormatters();
        using var provider = services.BuildServiceProvider();
        var metadataProvider = provider.GetRequiredService<IModelMetadataProvider>();

        Assert.False(metadataProvider.GetMetadataForType(modelType).ValidateChildren);
        Assert.True(metadataProvider.GetMetadataForType(typeof(List<string>)).ValidateChildren);
    }

    [Fact]
    public void AddsFormatterMapping()
    {
        // Arrange
        var optionsSetup = new XmlSerializerMvcOptionsSetup(NullLoggerFactory.Instance);
        var options = new MvcOptions();

        // Act
        optionsSetup.Configure(options);

        // Assert
        var mappedContentType = options.FormatterMappings.GetMediaTypeMappingForFormat("xml");
        Assert.Equal("application/xml", mappedContentType);
    }

    [Fact]
    public void DoesNotOverrideExistingMapping()
    {
        // Arrange
        var optionsSetup = new XmlSerializerMvcOptionsSetup(NullLoggerFactory.Instance);
        var options = new MvcOptions();
        options.FormatterMappings.SetMediaTypeMappingForFormat("xml", "text/xml");

        // Act
        optionsSetup.Configure(options);

        // Assert
        var mappedContentType = options.FormatterMappings.GetMediaTypeMappingForFormat("xml");
        Assert.Equal("text/xml", mappedContentType);
    }

    [Fact]
    public void AddsInputFormatter()
    {
        // Arrange
        var optionsSetup = new XmlSerializerMvcOptionsSetup(NullLoggerFactory.Instance);
        var options = new MvcOptions();

        // Act
        optionsSetup.Configure(options);

        // Assert
        Assert.IsType<XmlSerializerInputFormatter>(Assert.Single(options.InputFormatters));
    }

    [Fact]
    public void AddsOutputFormatter()
    {
        // Arrange
        var optionsSetup = new XmlSerializerMvcOptionsSetup(NullLoggerFactory.Instance);
        var options = new MvcOptions();

        // Act
        optionsSetup.Configure(options);

        // Assert
        Assert.IsType<XmlSerializerOutputFormatter>(Assert.Single(options.OutputFormatters));
    }
}
