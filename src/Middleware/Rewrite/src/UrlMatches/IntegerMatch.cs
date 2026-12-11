// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;

namespace Microsoft.AspNetCore.Rewrite.UrlMatches;

internal sealed class IntegerMatch : UrlMatch
{
    private readonly int _value;
    private readonly IntegerOperationType _operation;
    public IntegerMatch(int value, IntegerOperationType operation, bool negate = false)
    {
        _value = value;
        _operation = operation;
        Negate = negate;
    }

    public IntegerMatch(string value, IntegerOperationType operation, bool negate = false)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _value))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        if (operation < IntegerOperationType.Equal || operation > IntegerOperationType.NotEqual)
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        _operation = operation;
        Negate = negate;
    }

    public override MatchResults Evaluate(string input, RewriteContext context)
    {
        bool matched;
        if (!int.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var inputValue))
        {
            matched = false;
        }
        else
        {
            switch (_operation)
            {
                case IntegerOperationType.Equal:
                    matched = inputValue == _value;
                    break;
                case IntegerOperationType.Greater:
                    matched = inputValue > _value;
                    break;
                case IntegerOperationType.GreaterEqual:
                    matched = inputValue >= _value;
                    break;
                case IntegerOperationType.Less:
                    matched = inputValue < _value;
                    break;
                case IntegerOperationType.LessEqual:
                    matched = inputValue <= _value;
                    break;
                case IntegerOperationType.NotEqual:
                    matched = inputValue != _value;
                    break;
                default:
                    Debug.Fail("This is never reached.");
                    throw new InvalidOperationException(); // Will never be thrown
            }
        }

        return matched != Negate ? MatchResults.EmptySuccess : MatchResults.EmptyFailure;
    }
}
