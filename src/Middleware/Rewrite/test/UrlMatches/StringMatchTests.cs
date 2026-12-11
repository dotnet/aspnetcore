// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Rewrite.UrlMatches;

namespace Microsoft.AspNetCore.Rewrite.Tests.UrlMatches;

public class StringMatchTests
{
    [Theory]
    [InlineData("hi", (int)StringOperationType.Equal, true, "hi", true)]
    [InlineData("a", (int)StringOperationType.Greater, true, "b", true)]
    [InlineData("a", (int)StringOperationType.GreaterEqual, true, "b", true)]
    [InlineData("b", (int)StringOperationType.Less, true, "a", true)]
    [InlineData("b", (int)StringOperationType.LessEqual, true, "a", true)]
    [InlineData("", (int)StringOperationType.Equal, true, "", true)]
    [InlineData(null, (int)StringOperationType.Equal, true, null, true)]
    [InlineData("hi", (int)StringOperationType.Equal, true, "HI", true)]
    [InlineData("hi", (int)StringOperationType.Equal, false, "HI", false)]
    [InlineData("hi", (int)StringOperationType.Equal, false, "hi", true)]
    [InlineData("hi", (int)StringOperationType.Less, true, "HI", false)]
    [InlineData("hi", (int)StringOperationType.LessEqual, true, "HI", true)]
    [InlineData("hi", (int)StringOperationType.GreaterEqual, true, "HI", true)]
    public void StringMatch_Evaluation_Check_Cases(string value, int operation, bool ignoreCase, string input, bool expectedResult)
    {
        // Arrange
        var context = new RewriteContext
        {
            HttpContext = new DefaultHttpContext(),
        };
        var match = new StringMatch(value, (StringOperationType)operation, ignoreCase);

        // Act
        var result = match.Evaluate(input, context);

        // Assert
        Assert.Equal(expectedResult, result.Success);
    }

    [Theory]
    [InlineData("Hello", (int)StringOperationType.Equal, true, false, "hello", true)]
    [InlineData("Hello", (int)StringOperationType.Equal, true, true, "hello", false)]
    [InlineData("Hello", (int)StringOperationType.Equal, false, false, "hello", false)]
    [InlineData("Hello", (int)StringOperationType.Equal, false, true, "hello", true)]
    [InlineData("a", (int)StringOperationType.Greater, true, false, "B", true)]
    [InlineData("a", (int)StringOperationType.Greater, true, true, "B", false)]
    [InlineData("a", (int)StringOperationType.Greater, false, false, "B", false)]
    [InlineData("a", (int)StringOperationType.Greater, false, true, "B", true)]
    public void StringMatch_Evaluate_IgnoreCaseAndNegate(string value, int operation, bool ignoreCase, bool negate, string input, bool expected)
    {
        // Arrange
        var context = new RewriteContext
        {
            HttpContext = new DefaultHttpContext(),
        };
        var match = new StringMatch(value, (StringOperationType)operation, ignoreCase, negate);

        // Act
        var result = match.Evaluate(input, context);

        // Assert
        Assert.Equal(expected, result.Success);
    }
}
