// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Globalization;
using Microsoft.AspNetCore.Components;

public class PointConverter : TypeConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext? c, Type t) => t == typeof(string);
    public override bool CanConvertTo(ITypeDescriptorContext? c, Type? t) => t == typeof(string);
    public override object? ConvertFrom(ITypeDescriptorContext? c, CultureInfo? cu, object v)
        => v is string s && int.TryParse(s, out var i) ? new Point { X = i } : throw new FormatException();
    public override object? ConvertTo(ITypeDescriptorContext? c, CultureInfo? cu, object? v, Type t) => "P" + ((Point)v!).X;
}
[TypeConverter(typeof(PointConverter))] public struct Point { public int X; }
public struct NoConverter { public int X; }
public enum Color { Red, Green }

public static class P
{
    static int fails;
    static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok)
        {
            fails++;
        }
    }
    static bool Parse<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All)] T>(object? o, out T v) => BindConverter.TryConvertTo<T>(o, CultureInfo.InvariantCulture, out v!);
    public static int Main()
    {
        Check("int ok", Parse<int>("42", out var i) && i == 42);
        Check("fmt int", (string?)BindConverter.FormatValue(42, CultureInfo.InvariantCulture) == "42");
        Check("int[] ok", Parse<int[]>(new[] { "1", "2" }, out var ia) && ia.SequenceEqual(new[] { 1, 2 }));
        Check("int[] bad", !Parse<int[]>(new[] { "1", "x" }, out _));
        Check("Color[] ok", Parse<Color[]>(new[] { "Red", "Green" }, out var ca) && ca.SequenceEqual(new[] { Color.Red, Color.Green }));
        Check("Color[] bad", !Parse<Color[]>(new[] { "Blue" }, out _));
        Check("Color?[] ok", Parse<Color?[]>(new[] { "Green", "" }, out var na) && na[0] == Color.Green && na[1] is null);
        Check("Color[] numeric defined", Parse<Color[]>(new[] { "1" }, out var cn) && cn[0] == Color.Green);
        Check("Color[] numeric undefined", !Parse<Color[]>(new[] { "7" }, out _));
        Check("Color?[] bad", !Parse<Color?[]>(new[] { "Blue" }, out _));
        Check("Point[] ok", Parse<Point[]>(new[] { "1", "2" }, out var pa) && pa.Length == 2 && pa[1].X == 2);
        Check("Point[] bad", !Parse<Point[]>(new[] { "1", "zz" }, out _));
        Check("fmt int[]", (string?)BindConverter.FormatValue(new[] { 1, 2 }, CultureInfo.InvariantCulture) == "[\"1\", \"2\"]");
        Check("fmt Color[]", (string?)BindConverter.FormatValue(new[] { Color.Red }, CultureInfo.InvariantCulture) == "[\"Red\"]");
        Check("fmt Point[]", (string?)BindConverter.FormatValue(new[] { new Point { X = 3 } }, CultureInfo.InvariantCulture) == "[\"P3\"]");
        Check("fmt Color?[]", (string?)BindConverter.FormatValue(new Color?[] { Color.Green, null }, CultureInfo.InvariantCulture) == "[\"Green\", \"\"]");
        Check("fmt empty", (string?)BindConverter.FormatValue(new int[0], CultureInfo.InvariantCulture) == "[]");
        Check("fmt double[] culture", (string?)BindConverter.FormatValue(new[] { 1.5 }, new CultureInfo("de-DE")) == "[\"1,5\"]");
        Check("NoConverter[] fmt (base TypeConverter converts to string)", BindConverter.FormatValue(new[] { new NoConverter() }) is string);
        try { Parse<NoConverter[]>(new[] { "1" }, out _); Check("NoConverter[] parse throws", false); }
        catch (Exception e) when (e is InvalidOperationException || e is System.Reflection.TargetInvocationException { InnerException: InvalidOperationException }) { Check("NoConverter[] parse throws InvalidOperation (maybe wrapped)", true); }
        try { Parse<NoConverter>("1", out _); Check("NoConverter parse throws", false); }
        catch (InvalidOperationException) { Check("NoConverter parse throws InvalidOperation", true); }
        return fails;
    }
}
