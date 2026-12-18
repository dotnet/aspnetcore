// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

namespace Microsoft.AspNetCore.Mvc.ModelBinding;

/// <summary>
/// This is a container for prefix values. It normalizes all the values into dotted-form and stores them
/// in an array. All queries for prefixes are also normalized to dotted-form. Small collections
/// are searched without sorting; larger collections are sorted for binary search.
/// </summary>
public class PrefixContainer
{
    // At or below this size, values are left unsorted and searched linearly; that is cheaper than sorting them up front.
    private const int LinearSearchThreshold = 8;

    private readonly ICollection<string> _originalValues;
    private readonly string[] _snapshot;

    /// <summary>
    /// Initializes a new instance of <see cref="PrefixContainer"/>.
    /// </summary>
    /// <param name="values">The values for the container.</param>
    public PrefixContainer(ICollection<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        _originalValues = values;

        if (_originalValues.Count == 0)
        {
            _snapshot = Array.Empty<string>();
        }
        else
        {
            _snapshot = new string[_originalValues.Count];
            _originalValues.CopyTo(_snapshot, 0);

            if (_snapshot.Length > LinearSearchThreshold)
            {
                Array.Sort(_snapshot, StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    /// <summary>
    /// Checks if a prefix is in the container.
    /// </summary>
    /// <param name="prefix">The prefix to check.</param>
    /// <returns>True if the prefix is present.</returns>
    public bool ContainsPrefix(string prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);

        if (_snapshot.Length == 0)
        {
            return false;
        }

        if (prefix.Length == 0)
        {
            return true; // Empty prefix matches all elements.
        }

        if (_snapshot.Length <= LinearSearchThreshold)
        {
            return ContainsPrefixUnsorted(prefix);
        }

        return BinarySearch(prefix) > -1;
    }

    private bool ContainsPrefixUnsorted(string prefix)
    {
        foreach (var candidate in _snapshot)
        {
            if (candidate is not null && candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                if (candidate.Length == prefix.Length)
                {
                    // Exact match
                    return true;
                }

                var c = candidate[prefix.Length];
                if (c == '.' || c == '[')
                {
                    // Match, followed by delimiter
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Gets the keys from a prefix.
    /// </summary>
    /// <remarks>
    /// Given "foo.bar", "foo.hello", "something.other", foo[abc].baz and asking for prefix "foo" will return:
    /// - "bar"/"foo.bar"
    /// - "hello"/"foo.hello"
    /// - "abc"/"foo[abc]"
    /// </remarks>
    /// <param name="prefix">The prefix to enumerate.</param>
    /// <returns>The keys for the prefix.</returns>
    public IDictionary<string, string> GetKeysFromPrefix(string prefix)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in _originalValues)
        {
            if (entry != null)
            {
                if (entry.Length == prefix.Length)
                {
                    // No key in this entry
                    continue;
                }

                if (prefix.Length == 0)
                {
                    GetKeyFromEmptyPrefix(entry, result);
                }
                else if (entry.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    GetKeyFromNonEmptyPrefix(prefix, entry, result);
                }
            }
        }

        return result;
    }

    private static void GetKeyFromEmptyPrefix(string entry, IDictionary<string, string> results)
    {
        string key;
        string fullName;
        var delimiterPosition = entry.AsSpan().IndexOfAny('[', '.');

        if (delimiterPosition == 0 && entry[0] == '[')
        {
            // Handle an entry such as "[key]".
            var bracketPosition = entry.IndexOf(']', 1);
            if (bracketPosition == -1)
            {
                // Malformed for dictionary.
                return;
            }

            key = entry.Substring(1, bracketPosition - 1);
            fullName = entry.Substring(0, bracketPosition + 1);
        }
        else
        {
            // Handle an entry such as "key", "key.property" and "key[index]".
            key = delimiterPosition == -1 ? entry : entry.Substring(0, delimiterPosition);
            fullName = key;
        }

        if (!results.ContainsKey(key))
        {
            results.Add(key, fullName);
        }
    }

    private static void GetKeyFromNonEmptyPrefix(string prefix, string entry, IDictionary<string, string> results)
    {
        string key;
        string fullName;
        var keyPosition = prefix.Length + 1;

        switch (entry[prefix.Length])
        {
            case '.':
                // Handle an entry such as "prefix.key", "prefix.key.property" and "prefix.key[index]".
                var delimiterPosition = entry.AsSpan(keyPosition).IndexOfAny('[', '.');
                if (delimiterPosition < 0)
                {
                    // Neither '.' nor '[' found later in the name. Use rest of the string.
                    key = entry.Substring(keyPosition);
                    fullName = entry;
                }
                else
                {
                    key = entry.Substring(keyPosition, delimiterPosition);
                    fullName = entry.Substring(0, delimiterPosition + keyPosition);
                }
                break;

            case '[':
                // Handle an entry such as "prefix[key]".
                var bracketPosition = entry.IndexOf(']', keyPosition);
                if (bracketPosition == -1)
                {
                    // Malformed for dictionary
                    return;
                }

                key = entry.Substring(keyPosition, bracketPosition - keyPosition);
                fullName = entry.Substring(0, bracketPosition + 1);
                break;

            default:
                // Ignore an entry such as "prefixA".
                return;
        }

        if (!results.ContainsKey(key))
        {
            results.Add(key, fullName);
        }
    }

    // This is tightly coupled to the definition at ModelStateDictionary.StartsWithPrefix
    private int BinarySearch(string prefix)
    {
        var start = 0;
        var end = _snapshot.Length - 1;

        while (start <= end)
        {
            var pivot = start + ((end - start) / 2);
            var candidate = _snapshot[pivot];
            var compare = StringComparer.OrdinalIgnoreCase.Compare(prefix, candidate);
            if (compare == 0)
            {
                return pivot;
            }

            if (compare > 0)
            {
                start = pivot + 1;
            }
            else
            {
                end = pivot - 1;
            }
        }

        return LinearSearch(prefix, start, _snapshot.Length - 1);
    }

    private int LinearSearch(string prefix, int start, int end)
    {
        for (; start <= end; start++)
        {
            var candidate = _snapshot[start];
            if (candidate is null || !candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            if (candidate.Length == prefix.Length)
            {
                return start;
            }

            var c = candidate[prefix.Length];
            if (c == '.' || c == '[')
            {
                return start;
            }
        }

        return ~start;
    }
}
