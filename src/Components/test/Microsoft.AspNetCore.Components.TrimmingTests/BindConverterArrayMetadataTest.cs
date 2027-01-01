// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.AspNetCore.Components;

public class PointConverter : TypeConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) => sourceType == typeof(string);
    public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType) => destinationType == typeof(string);
    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value)
        => value is string s && int.TryParse(s, out var i) ? new Point { X = i } : throw new FormatException();
    public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType)
        => "P" + ((Point)value!).X;
}

[TypeConverter(typeof(PointConverter))]
public struct Point
{
    public int X;
}

public static class Program
{
    private static int _failures;

    private static void Check(string name, bool isOk)
    {
        Console.WriteLine((isOk ? "PASS " : "FAIL ") + name);
        if (!isOk)
        {
            _failures++;
        }
    }

    private static bool Parse<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T>(object? input, out T value)
        => BindConverter.TryConvertTo<T>(input, CultureInfo.InvariantCulture, out value!);

    public static int Main()
    {
        Check("int[] ok", Parse<int[]>(new[] { "1", "2" }, out var ints) && ints.Length == 2 && ints[1] == 2);
        Check("int[] format ok", string.Equals((string?)BindConverter.FormatValue(new[] { 1, 2 }, CultureInfo.InvariantCulture), "[\"1\", \"2\"]", StringComparison.Ordinal));
        Check("Point[] ok", Parse<Point[]>(new[] { "1", "2" }, out var parsed) && parsed.Length == 2 && parsed[1].X == 2);
        Check("Point[] bad", !Parse<Point[]>(new[] { "1", "zz" }, out _));
        Check("Point[] format ok", string.Equals((string?)BindConverter.FormatValue(new[] { new Point { X = 3 } }, CultureInfo.InvariantCulture), "[\"P3\"]", StringComparison.Ordinal));
        Check("Point[] format empty", string.Equals((string?)BindConverter.FormatValue(Array.Empty<Point>(), CultureInfo.InvariantCulture), "[]", StringComparison.Ordinal));

        return _failures == 0 ? 100 : _failures;
    }
}
