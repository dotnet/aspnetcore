// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

public class ValidationStateDictionaryTest
{
    [Fact]
    public void EmptyDictionary_ReadOperations_WithoutBackingDictionary()
    {
        // Only members that do not create the backing dictionary are used here.
        var dictionary = new ValidationStateDictionary();
        var model = new object();

        Assert.True(dictionary.Count == 0);
        Assert.False(dictionary.ContainsKey(model));
        Assert.False(dictionary.TryGetValue(model, out var entry));
        Assert.Null(entry);
        Assert.Null(dictionary[model]);
        dictionary.Clear();
        Assert.True(dictionary.Count == 0);
        Assert.False(dictionary.ContainsKey(model));
    }

    [Fact]
    public void EmptyDictionary_ReadOperations()
    {
        var dictionary = new ValidationStateDictionary();
        var model = new object();

        Assert.Empty(dictionary);
        Assert.False(dictionary.IsReadOnly);
        Assert.False(dictionary.Remove(model));
        Assert.Empty(dictionary.Keys);
        Assert.Empty(dictionary.Values);
        Assert.False(dictionary.ContainsKey(model));
        Assert.Null(dictionary[model]);
        dictionary.Clear();
        Assert.True(dictionary.Count == 0);
    }

    [Fact]
    public void EmptyDictionary_CollectionOperations_DoNotAllocate()
    {
        var dictionary = new ValidationStateDictionary();
        var key = new object();
        var item = new KeyValuePair<object, ValidationStateEntry>(key, new ValidationStateEntry());
        var array = new KeyValuePair<object, ValidationStateEntry>[1];

        var before = GC.GetAllocatedBytesForCurrentThread();
        var isReadOnly = dictionary.IsReadOnly;
        var contains = dictionary.Contains(item);
        var removedItem = dictionary.Remove(item);
        var removedKey = dictionary.Remove(key);
        dictionary.CopyTo(array, 1);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.False(isReadOnly);
        Assert.False(contains);
        Assert.False(removedItem);
        Assert.False(removedKey);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void EmptyDictionary_CollectionOperations_ValidateArguments()
    {
        var dictionary = new ValidationStateDictionary();
        var item = new KeyValuePair<object, ValidationStateEntry>(null, new ValidationStateEntry());
        var array = new KeyValuePair<object, ValidationStateEntry>[1];

        Assert.Throws<ArgumentNullException>("key", () => dictionary.Contains(item));
        Assert.Throws<ArgumentNullException>("key", () => dictionary.Remove(item));
        Assert.Throws<ArgumentNullException>("key", () => dictionary.Remove(null));
        Assert.Throws<ArgumentNullException>("array", () => dictionary.CopyTo(null, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => dictionary.CopyTo(array, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => dictionary.CopyTo(array, 2));
    }

    [Fact]
    public void EmptyDictionary_NullKey_Throws()
    {
        var dictionary = new ValidationStateDictionary();

        // Before any entry is added, the backing dictionary does not exist yet.
        Assert.Throws<ArgumentNullException>("key", () => dictionary.ContainsKey(null));
        Assert.Throws<ArgumentNullException>("key", () => dictionary.TryGetValue(null, out _));
        Assert.Throws<ArgumentNullException>("key", () => dictionary[null]);

        dictionary.Add(new object(), new ValidationStateEntry());
        Assert.Throws<ArgumentNullException>("key", () => dictionary.ContainsKey(null));
        Assert.Throws<ArgumentNullException>("key", () => dictionary.TryGetValue(null, out _));
        Assert.Throws<ArgumentNullException>("key", () => dictionary[null]);
    }

    [Fact]
    public void KeysAndValues_ReflectEntriesAddedLater()
    {
        var dictionary = new ValidationStateDictionary();
        var keys = dictionary.Keys;
        var values = dictionary.Values;
        var model = new object();
        var entry = new ValidationStateEntry();

        dictionary[model] = entry;

        Assert.Same(model, Assert.Single(keys));
        Assert.Same(entry, Assert.Single(values));
        Assert.Same(entry, dictionary[model]);
        Assert.True(dictionary.ContainsKey(model));
        Assert.True(dictionary.Count == 1);
    }

    [Fact]
    public void UsesReferenceEquality()
    {
        var dictionary = new ValidationStateDictionary();
        var model = "value";
        var equalModel = new string("value".AsSpan());
        var entry = new ValidationStateEntry();

        dictionary.Add(model, entry);

        Assert.True(dictionary.ContainsKey(model));
        Assert.False(dictionary.ContainsKey(equalModel));
    }
}
