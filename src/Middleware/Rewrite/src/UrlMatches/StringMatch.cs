// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;

namespace Microsoft.AspNetCore.Rewrite.UrlMatches;

internal sealed class StringMatch : UrlMatch
{
    private readonly string _value;
    private readonly StringOperationType _operation;
    private readonly StringComparison _stringComparison;

    public StringMatch(string value, StringOperationType operation, bool ignoreCase, bool negate = false)
    {
        _value = value;
        if (operation < StringOperationType.Equal || operation > StringOperationType.LessEqual)
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        _operation = operation;
        _stringComparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        Negate = negate;
    }

    public override MatchResults Evaluate(string input, RewriteContext context)
    {
        bool matched;
        switch (_operation)
        {
            case StringOperationType.Equal:
                matched = string.Compare(input, _value, _stringComparison) == 0;
                break;
            case StringOperationType.Greater:
                matched = string.Compare(input, _value, _stringComparison) > 0;
                break;
            case StringOperationType.GreaterEqual:
                matched = string.Compare(input, _value, _stringComparison) >= 0;
                break;
            case StringOperationType.Less:
                matched = string.Compare(input, _value, _stringComparison) < 0;
                break;
            case StringOperationType.LessEqual:
                matched = string.Compare(input, _value, _stringComparison) <= 0;
                break;
            default:
                Debug.Fail("This is never reached.");
                throw new InvalidOperationException(); // Will never be thrown
        }

        return matched != Negate ? MatchResults.EmptySuccess : MatchResults.EmptyFailure;
    }
}
