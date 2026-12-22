// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Rewrite.PatternSegments;

namespace Microsoft.AspNetCore.Rewrite.Tests.PatternSegments;

public class DateTimeSegmentTests
{
    [Theory]
    [InlineData("TIME_YEAR")]
    [InlineData("TIME_MON")]
    [InlineData("TIME_DAY")]
    [InlineData("TIME_HOUR")]
    [InlineData("TIME_MIN")]
    [InlineData("TIME_SEC")]
    [InlineData("TIME_WDAY")]
    [InlineData("TIME")]
    public void DateTime_AssertDoesntThrowOnCheckOfSegment(string input)
    {
        // Arrange
        var segment = new DateTimeSegment(input);

        // Act
        var results = segment.Evaluate(null, null, null);

        // TODO testing dates is hard, could use moq
        // currently just assert that the segment doesn't throw.
    }

    [Theory]
    [InlineData("TIME_YEAR", "2026")]
    [InlineData("TIME_MON", "01")]
    [InlineData("TIME_DAY", "02")]
    [InlineData("TIME_HOUR", "03")]
    [InlineData("TIME_MIN", "04")]
    [InlineData("TIME_SEC", "05")]
    [InlineData("TIME_WDAY", "5")]
    [InlineData("TIME", "20260102030405")]
    public void DateTime_UsesApacheFormat(string input, string expected)
    {
        var segment = new DateTimeSegment(input);

        var result = segment.Evaluate(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("foo", "Unsupported segment: 'foo'")]
    [InlineData("wow", "Unsupported segment: 'wow'")]
    public void DateTime_AssertThrowsOnInvalidInput(string input, string expected)
    {
        // Act And Assert
        var ex = Assert.Throws<FormatException>(() => new DateTimeSegment(input));
        Assert.Equal(expected, ex.Message);
    }
}
