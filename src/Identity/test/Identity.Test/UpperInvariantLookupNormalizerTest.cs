// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.InternalTesting;
using Microsoft.DotNet.RemoteExecutor;

namespace Microsoft.AspNetCore.Identity.Test;

public class UpperInvariantLookupNormalizerTest
{
    private const string AllowArbitraryLengthSwitch = "Microsoft.AspNetCore.Identity.InsecureAllowArbitraryLengthNormalization";

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("Identity123", "IDENTITY123")]
    [InlineData("i@example.com", "I@EXAMPLE.COM")]
    [InlineData("caf\u00E9", "CAF\u00C9")]
    [InlineData("cafe\u0301", "CAF\u00C9")]
    [InlineData("\u212B", "\u00C5")]
    public void Normalize_ReturnsCanonicalInvariantUppercase(string input, string expected)
    {
        using var culture = new CultureReplacer("tr-TR");
        var normalizer = new UpperInvariantLookupNormalizer();

        Assert.Equal(expected, normalizer.NormalizeName(input));
        Assert.Equal(expected, normalizer.NormalizeEmail(input));
    }

    [Theory]
    [InlineData(254, "\u00E9", "\u00C9")]
    [InlineData(255, "\u00E9", "\u00C9")]
    [InlineData(254, "e\u0301", "\u00C9")]
    public void Normalize_AllowsUnicodeWithinLengthLimit(int prefixLength, string suffix, string expectedSuffix)
    {
        var normalizer = new UpperInvariantLookupNormalizer();
        var input = new string('a', prefixLength) + suffix;
        var expected = new string('A', prefixLength) + expectedSuffix;

        Assert.Equal(expected, normalizer.NormalizeName(input));
        Assert.Equal(expected, normalizer.NormalizeEmail(input));
    }

    [Theory]
    [InlineData('a', 'A')]
    [InlineData('\u007F', '\u007F')]
    public void Normalize_AllowsLongAscii(char lastCharacter, char expectedLastCharacter)
    {
        var normalizer = new UpperInvariantLookupNormalizer();
        var input = new string('a', 1024) + lastCharacter;
        var expected = new string('A', 1024) + expectedLastCharacter;

        Assert.Equal(expected, normalizer.NormalizeName(input));
        Assert.Equal(expected, normalizer.NormalizeEmail(input));
    }

    [ConditionalTheory]
    [RemoteExecutionSupported]
    [InlineData(null)]
    [InlineData(false)]
    public void Normalize_RejectsLongUnicodeWhenSwitchIsUnsetOrFalse(bool? allowArbitraryLength)
    {
        var options = new RemoteInvokeOptions();
        if (allowArbitraryLength is not null)
        {
            options.RuntimeConfigurationOptions.Add(AllowArbitraryLengthSwitch, allowArbitraryLength.Value.ToString());
        }

        using var remoteHandle = RemoteExecutor.Invoke(static () =>
        {
            var normalizer = new UpperInvariantLookupNormalizer();
            var inputs = new[]
            {
                new string('a', 256) + "\u00E9",
                new string('a', 255) + "e\u0301",
                new string('\u00C9', 257),
            };

            foreach (var input in inputs)
            {
                Assert.Equal(257, input.Length);

                var nameException = Assert.Throws<InvalidOperationException>(() => normalizer.NormalizeName(input));
                var emailException = Assert.Throws<InvalidOperationException>(() => normalizer.NormalizeEmail(input));

                Assert.Contains("Consider enabling the " + AllowArbitraryLengthSwitch, nameException.Message);
                Assert.Contains("or write your own ILookupNormalizer implementation.", nameException.Message);
                Assert.Equal(nameException.Message, emailException.Message);
            }
        }, options);
    }

    [ConditionalFact]
    [RemoteExecutionSupported]
    public void Normalize_AllowsLongUnicodeWhenSwitchIsTrue()
    {
        var options = new RemoteInvokeOptions();
        options.RuntimeConfigurationOptions.Add(AllowArbitraryLengthSwitch, true.ToString());

        using var remoteHandle = RemoteExecutor.Invoke(static () =>
        {
            var normalizer = new UpperInvariantLookupNormalizer();
            var input = new string('a', 255) + "e\u0301";
            var expected = new string('A', 255) + "\u00C9";
            Assert.Equal(257, input.Length);

            Assert.Equal(expected, normalizer.NormalizeName(input));
            Assert.Equal(expected, normalizer.NormalizeEmail(input));
        }, options);
    }
}
