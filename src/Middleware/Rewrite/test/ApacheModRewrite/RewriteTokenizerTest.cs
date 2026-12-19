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

    [Theory]
    [InlineData(@"^/(\d+)$", @"^/(\d+)$")]
    [InlineData(@"^/(\w+)\s(\S+)$", @"^/(\w+)\s(\S+)$")]
    [InlineData(@"^/(\\d+)$", @"^/(\d+)$")]
    [InlineData(@"^/a\ b$", "^/a b$")]
    public void Tokenize_RewriteRulePattern_KeepsRegexEscapes(string pattern, string expected)
    {
        var tokens = Tokenizer.Tokenize($"RewriteRule {pattern} /target");

        Assert.Equal(expected, tokens[1]);
    }

    [Theory]
    [InlineData(@"RewriteCond %{REQUEST_URI} ^/(\d+)$", @"^/(\d+)$")]
    [InlineData(@"RewriteCond %{REQUEST_URI} !^/(\d+)$", @"!^/(\d+)$")]
    [InlineData(@"RewriteCond %{QUERY_STRING} !!=\d+", @"!!=\d+")]
    public void Tokenize_RewriteCondRegex_KeepsRegexEscapes(string rule, string expected)
    {
        var tokens = Tokenizer.Tokenize(rule);

        Assert.Equal(expected, tokens[2]);
    }

    [Theory]
    [InlineData(@"RewriteRule ^/old$ /foo\.bar", "/foo.bar")]
    [InlineData(@"RewriteRule ^/old$ /foo\x2Ebar", "/foo.bar")]
    [InlineData(@"RewriteCond %{REQUEST_URI} =/foo\.bar", "=/foo.bar")]
    [InlineData(@"RewriteCond %{QUERY_STRING} !=foo\.bar", "!=foo.bar")]
    public void Tokenize_NonRegexOperands_KeepLegacyUnescaping(string rule, string expected)
    {
        var tokens = Tokenizer.Tokenize(rule);

        Assert.Equal(expected, tokens[2]);
    }
}
