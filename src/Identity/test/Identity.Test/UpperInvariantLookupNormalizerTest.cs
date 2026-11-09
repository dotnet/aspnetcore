// Copyright (c) .NET Foundation. All rights reserved.
// Licensed under the Apache License, Version 2.0. See License.txt in the project root for license information.

using System;
using System.Globalization;
using Xunit;

namespace Microsoft.AspNetCore.Identity.Test
{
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
            var originalCulture = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            try
            {
                var normalizer = new UpperInvariantLookupNormalizer();

                Assert.Equal(expected, normalizer.Normalize(input));
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        [Theory]
        [InlineData(255, "\u00E9", "\u00C9")]
        [InlineData(254, "e\u0301", "\u00C9")]
        public void Normalize_AllowsUnicodeAtLengthLimit(int prefixLength, string suffix, string expectedSuffix)
        {
            var normalizer = new UpperInvariantLookupNormalizer();
            var input = new string('a', prefixLength) + suffix;
            var expected = new string('A', prefixLength) + expectedSuffix;
            Assert.Equal(256, input.Length);

            Assert.Equal(expected, normalizer.Normalize(input));
        }

        [Theory]
        [InlineData('a', 'A')]
        [InlineData('\u007F', '\u007F')]
        public void Normalize_AllowsLongAscii(char lastCharacter, char expectedLastCharacter)
        {
            var normalizer = new UpperInvariantLookupNormalizer();
            var input = new string('a', 1024) + lastCharacter;
            var expected = new string('A', 1024) + expectedLastCharacter;

            Assert.Equal(expected, normalizer.Normalize(input));
        }

        [Theory]
        [InlineData(null)]
        [InlineData(false)]
        public void Normalize_RejectsLongUnicodeWhenSwitchIsUnsetOrFalse(bool? allowArbitraryLength)
        {
            var previousValue = UpperInvariantLookupNormalizer.AllowArbitraryLengthForTesting.Value;
            UpperInvariantLookupNormalizer.AllowArbitraryLengthForTesting.Value = allowArbitraryLength;
            try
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

                    var exception = Assert.Throws<InvalidOperationException>(() => normalizer.Normalize(input));

                    Assert.Contains("Consider enabling the " + AllowArbitraryLengthSwitch, exception.Message);
                    Assert.Contains("or write your own ILookupNormalizer implementation.", exception.Message);
                }
            }
            finally
            {
                UpperInvariantLookupNormalizer.AllowArbitraryLengthForTesting.Value = previousValue;
            }
        }

        [Fact]
        public void Normalize_AllowsLongUnicodeWhenSwitchIsTrue()
        {
            var previousValue = UpperInvariantLookupNormalizer.AllowArbitraryLengthForTesting.Value;
            UpperInvariantLookupNormalizer.AllowArbitraryLengthForTesting.Value = true;
            try
            {
                var normalizer = new UpperInvariantLookupNormalizer();
                var input = new string('a', 255) + "e\u0301";
                var expected = new string('A', 255) + "\u00C9";
                Assert.Equal(257, input.Length);

                Assert.Equal(expected, normalizer.Normalize(input));
            }
            finally
            {
                UpperInvariantLookupNormalizer.AllowArbitraryLengthForTesting.Value = previousValue;
            }
        }
    }
}
