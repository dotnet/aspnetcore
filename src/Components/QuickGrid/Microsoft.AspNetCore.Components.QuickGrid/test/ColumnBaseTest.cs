// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.QuickGrid.Tests;

public class ColumnBaseTest
{
    [Fact]
    public void DerivedColumnCanDeclareFooterTemplate()
    {
        var column = new CustomColumn();
        RenderFragment customFooter = builder => builder.AddContent(0, "custom");
        RenderFragment columnFooter = builder => builder.AddContent(0, "column");
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object>
        {
            [nameof(CustomColumn.FooterTemplate)] = customFooter,
            [nameof(CustomColumn.ColumnFooterTemplate)] = columnFooter,
        });

        parameters.SetParameterProperties(column);

        Assert.Same(customFooter, column.FooterTemplate);
        Assert.Same(columnFooter, column.ColumnFooterTemplate);
    }

    private class CustomColumn : TemplateColumn<int>
    {
        [Parameter] public RenderFragment FooterTemplate { get; set; }
    }
}
