// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Rewrite.ApacheModRewrite;

namespace Microsoft.AspNetCore.Rewrite.Tests.ModRewrite;

public class RewriteTokenizerTest
{
    [Fact]
    public void Tokenize_RewriteCondtion()
    {
        var testString = "RewriteCond %{HTTPS} !-f";
        var tokens = Tokenizer.Tokenize(testString);

        var expected = new List<string>();
        expected.Add("RewriteCond");
        expected.Add("%{HTTPS}");
        expected.Add("!-f");
        Assert.Equal(expected, tokens);
    }

    [Fact]
    public void Tokenize_CheckEscapedSpaceIgnored()
    {
        var testString = @"RewriteCond %{HTTPS}\ what !-f";
        var tokens = Tokenizer.Tokenize(testString);

        var expected = new List<string>();
        expected.Add("RewriteCond");
        expected.Add(@"%{HTTPS} what");
        expected.Add("!-f");
        Assert.Equal(expected, tokens);
    }

    [Fact]
    public void Tokenize_CheckWhiteSpaceDirectlyFollowedByEscapeCharacter_CorrectSplit()
    {
        var testString = @"RewriteCond %{HTTPS} \ what !-f";
        var tokens = Tokenizer.Tokenize(testString);

        var expected = new List<string>();
        expected.Add(@"RewriteCond");
        expected.Add(@"%{HTTPS}");
        expected.Add(@" what");
        expected.Add(@"!-f");
        Assert.Equal(expected, tokens);
    }

    [Fact]
    public void Tokenize_CheckWhiteSpaceAtEndOfString_CorrectSplit()
    {
        var testString = @"RewriteCond %{HTTPS} \ what !-f    ";
        var tokens = Tokenizer.Tokenize(testString);

        var expected = new List<string>();
        expected.Add(@"RewriteCond");
        expected.Add(@"%{HTTPS}");
        expected.Add(@" what");
        expected.Add(@"!-f");
        Assert.Equal(expected, tokens);
    }

    [Fact]
    public void Tokenize_CheckQuotesAreProperlyRemovedFromString()
    {
        var testString = "RewriteCond \"%{HTTPS}\" \"\\ what\" \"!-f\"    ";
        var tokens = Tokenizer.Tokenize(testString);

        var expected = new List<string>();
        expected.Add(@"RewriteCond");
        expected.Add(@"%{HTTPS}");
        expected.Add(@" what");
        expected.Add(@"!-f");
        Assert.Equal(expected, tokens);
    }

    [Fact]
    public void Tokenize_AssertFormatExceptionWhenEscapeCharacterIsAtEndOfString()
    {
        var ex = Assert.Throws<FormatException>(() => Tokenizer.Tokenize("\\"));
        Assert.Equal(@"Invalid escaper character in string: \", ex.Message);
    }

    [Fact]
    public void Tokenize_AssertFormatExceptionWhenUnevenNumberOfQuotes()
    {
        var ex = Assert.Throws<FormatException>(() => Tokenizer.Tokenize("\""));
        Assert.Equal("Mismatched number of quotes: \"", ex.Message);
    }

    [Fact]
    public void Tokenize_PreservesRegexShorthandCharacterClasses()
    {
        var testString = @"RewriteRule ^/(\d+)$ /item.aspx?id=$1 [L]";
        var tokens = Tokenizer.Tokenize(testString);

        Assert.Equal(
            new[] { "RewriteRule", @"^/(\d+)$", "/item.aspx?id=$1", "[L]" },
            tokens);
    }

    [Fact]
    public void Tokenize_PreservesRegexShorthandInPatternAndUnescapesSubstitution()
    {
        var testString = @"RewriteRule ^/(\d+)$ /foo\.bar [L]";
        var tokens = Tokenizer.Tokenize(testString);

        Assert.Equal(
            new[] { "RewriteRule", @"^/(\d+)$", "/foo.bar", "[L]" },
            tokens);
    }

    [Theory]
    [InlineData(@"RewriteRule ^/(\d+)$ /item/$1 [L]", @"^/(\d+)$", "/item/$1")]
    [InlineData(@"RewriteRule ^/(\\d+)$ /item/$1 [L]", @"^/(\d+)$", "/item/$1")]
    [InlineData(@"RewriteRule ^/old$ /foo\.bar", @"^/old$", "/foo.bar")]
    [InlineData(@"RewriteRule ^/old$ /foo\x2Ebar", @"^/old$", "/foo.bar")]
    public void Tokenize_RewriteRule_HandlesRegexAndSubstitutionEscapes(
        string rule,
        string expectedPattern,
        string expectedSubstitution)
    {
        var tokens = Tokenizer.Tokenize(rule);

        Assert.NotNull(tokens);
        Assert.Equal(expectedPattern, tokens[1]);
        Assert.Equal(expectedSubstitution, tokens[2]);
    }

    [Fact]
    public void Tokenize_RewriteCond_PreservesLegacyUnescapingForLiteralComparison()
    {
        var rule = @"RewriteCond %{REQUEST_URI} =/foo\.bar";
        var tokens = Tokenizer.Tokenize(rule);

        Assert.NotNull(tokens);
        Assert.Equal("=/foo.bar", tokens[2]);
    }
}
