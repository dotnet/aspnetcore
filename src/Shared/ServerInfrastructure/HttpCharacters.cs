// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Text;

namespace Microsoft.AspNetCore.Http;

internal static class HttpCharacters
{
    // ALPHA and DIGIT https://tools.ietf.org/html/rfc5234#appendix-B.1
    private const string AlphaNumeric = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    // Authority https://tools.ietf.org/html/rfc3986#section-3.2
    // Examples:
    // microsoft.com
    // hostname:8080
    // [::]:8080
    // [fe80::]
    // 127.0.0.1
    // user@host.com
    // user:password@host.com
    private static readonly SearchValues<byte> _allowedAuthorityBytes = SearchValues.Create(":.-[]@0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz"u8);

    // Matches Http.Sys
    // Matches RFC 3986 except "*" / "+" / "," / ";" / "=" and "%" HEXDIG HEXDIG which are not allowed by Http.Sys
    private static readonly SearchValues<char> _allowedHostChars = SearchValues.Create("!$&'()-._~" + AlphaNumeric);

    // tchar https://tools.ietf.org/html/rfc7230#appendix-B
    private static readonly SearchValues<char> _allowedTokenChars = SearchValues.Create("!#$%&'*+-.^_`|~" + AlphaNumeric);
    private static readonly SearchValues<byte> _allowedTokenBytes = SearchValues.Create("!#$%&'*+-.^_`|~0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz"u8);

    // field-value https://tools.ietf.org/html/rfc7230#section-3.2
    // HTAB, [VCHAR, SP]
    private static readonly SearchValues<char> _allowedFieldChars = SearchValues.Create("\t !\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~" + AlphaNumeric);

    // CTL characters (RFC 5234 appendix B.1: %x00-1F / %x7F) excluding HTAB (0x09).
    private const string ControlCharsExceptHtab =
        "\u0000\u0001\u0002\u0003\u0004\u0005\u0006\u0007\u0008\u000A\u000B\u000C\u000D\u000E\u000F\u0010" +
        "\u0011\u0012\u0013\u0014\u0015\u0016\u0017\u0018\u0019\u001A\u001B\u001C\u001D\u001E\u001F\u007F";

    private const string Htab = "\u0009";
    private const string Sp = "\u0020";

    // Values are [0x00, 0x1F] without 0x09 (HTAB) and with 0x7F.
    private static readonly SearchValues<char> _invalidFieldChars = SearchValues.Create(ControlCharsExceptHtab);
    private static readonly SearchValues<byte> _invalidFieldBytes = SearchValues.Create(Encoding.ASCII.GetBytes(ControlCharsExceptHtab));

    // The query component of a request target is a URI component, so it follows the URI generic syntax grammar:
    //   HTTP/2  ":path" = absolute-path [ "?" query ]  - https://www.rfc-editor.org/rfc/rfc9113#section-8.3.1
    //   HTTP/3  ":path" = path-absolute [ "?" query ]  - https://www.rfc-editor.org/rfc/rfc9114#section-4.3.1
    //   query   = *( pchar / "/" / "?" )               - https://www.rfc-editor.org/rfc/rfc3986#section-3.4
    //   pchar   = unreserved / pct-encoded / sub-delims / ":" / "@"
    //
    // Rejected values are CTL ([0x00, 0x1F] and 0x7F, including 0x09 HTAB) and 0x20 (SP).
    // Everything else is allowed, which is laxer than RFC 3986: < > " \ ^ ` { | } and non-ASCII are
    // not valid query characters but are accepted for compatibility with existing clients.
    private static readonly SearchValues<char> _invalidQueryChars = SearchValues.Create(ControlCharsExceptHtab + Htab + Sp);

    public static bool ContainsInvalidAuthorityChar(ReadOnlySpan<byte> span) => span.ContainsAnyExcept(_allowedAuthorityBytes);

    public static int IndexOfInvalidHostChar(ReadOnlySpan<char> span) => span.IndexOfAnyExcept(_allowedHostChars);

    public static int IndexOfInvalidTokenChar(ReadOnlySpan<char> span) => span.IndexOfAnyExcept(_allowedTokenChars);

    public static int IndexOfInvalidTokenChar(ReadOnlySpan<byte> span) => span.IndexOfAnyExcept(_allowedTokenBytes);

    public static bool IsValidTokenByte(byte b) => _allowedTokenBytes.Contains(b);

    // Follows field-value rules in https://tools.ietf.org/html/rfc7230#section-3.2
    // Disallows characters > 0x7E.
    public static int IndexOfInvalidFieldValueChar(ReadOnlySpan<char> span) => span.IndexOfAnyExcept(_allowedFieldChars);

    // Follows field-value rules for chars <= 0x7F. Allows extended characters > 0x7F.
    public static int IndexOfInvalidFieldValueCharExtended(ReadOnlySpan<char> span) => span.IndexOfAny(_invalidFieldChars);

    // Follows field-value rules in https://www.rfc-editor.org/rfc/rfc9110#section-5.5: disallows CTL characters
    // other than HTAB and leading or trailing whitespace (SP or HTAB). Allows obs-text (> 0x7F).
    public static bool IsValidFieldValue(ReadOnlySpan<byte> span)
        => span.IsEmpty
        || (!IsWhitespace(span[0]) && !IsWhitespace(span[^1]) && !span.ContainsAny(_invalidFieldBytes));

    private static bool IsWhitespace(byte b) => b is (byte)' ' or (byte)'\t';

    // Rejects CTL ([0x00, 0x1F] and 0x7F, including 0x09 HTAB) and 0x20 (SP).
    public static bool ContainsInvalidQueryChar(ReadOnlySpan<char> span) => span.ContainsAny(_invalidQueryChars);
}
