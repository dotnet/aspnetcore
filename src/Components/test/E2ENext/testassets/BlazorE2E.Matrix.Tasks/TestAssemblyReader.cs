// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace BlazorE2E.Matrix.Tasks;

// Reads the test matrix's declarations from the compiled test assembly's metadata, without loading the assembly: the
// configurations ([assembly: E2EConfiguration]) and, for every test, its attributes.
internal sealed class TestAssemblyReader : IDisposable
{
    private readonly string _directory;
    private readonly PEReader _peReader;
    private readonly MetadataReader _reader;
    private readonly Dictionary<string, PEReader> _referencedAssemblies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<long, string>> _enumNames = new(StringComparer.Ordinal);

    public TestAssemblyReader(string assemblyPath)
    {
        _directory = Path.GetDirectoryName(Path.GetFullPath(assemblyPath));
        _peReader = new PEReader(File.OpenRead(assemblyPath));
        _reader = _peReader.GetMetadataReader();
    }

    public List<CatalogEntry> ReadConfigurations()
    {
        var entries = new List<CatalogEntry>();
        foreach (var handle in _reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = _reader.GetCustomAttribute(handle);
            if (GetAttributeTypeName(attribute) != "E2EConfigurationAttribute")
            {
                continue;
            }

            var value = attribute.DecodeValue(AttributeTypeProvider.Instance);
            var entry = new CatalogEntry { Name = (string)value.FixedArguments[0].Value };
            foreach (var argument in value.NamedArguments)
            {
                switch (argument.Name)
                {
                    case "HostingModel":
                        entry.HostingModel = GetEnumName(argument.Type, argument.Value);
                        break;
                    case "RenderMode":
                        entry.RenderMode = GetEnumName(argument.Type, argument.Value);
                        break;
                    case "Interactivity":
                        entry.Interactivity = GetEnumName(argument.Type, argument.Value);
                        break;
                    case "Prerender":
                        entry.Prerender = (bool)argument.Value;
                        break;
                    case "AutoVisit":
                        entry.AutoVisit = GetEnumName(argument.Type, argument.Value);
                        break;
                    case "EstimatedSecondsPerTest":
                        entry.EstimatedSecondsPerTest = (double)argument.Value;
                        break;
                    case "RunsAllTests":
                        entry.RunsAllTests = (bool)argument.Value;
                        break;
                }
            }

            entries.Add(entry);
        }

        return entries;
    }

    public List<TestCase> ReadTests()
    {
        var tests = new List<TestCase>();
        foreach (var typeHandle in _reader.TypeDefinitions)
        {
            var type = _reader.GetTypeDefinition(typeHandle);
            if ((type.Attributes & TypeAttributes.Abstract) != 0)
            {
                continue;
            }

            var classAttributes = ReadAttributes(type.GetCustomAttributes());
            if (!classAttributes.Any(attribute => attribute.Name.EndsWith("TestClassAttribute", StringComparison.Ordinal)))
            {
                continue;
            }

            var className = GetFullName(type);
            var seenMethods = new HashSet<string>(StringComparer.Ordinal);

            // MSTest runs the test methods of base classes in the derived test class.
            var current = type;
            while (true)
            {
                foreach (var methodHandle in current.GetMethods())
                {
                    var method = _reader.GetMethodDefinition(methodHandle);
                    var methodName = _reader.GetString(method.Name);
                    if (!seenMethods.Add(methodName))
                    {
                        continue;
                    }

                    var methodAttributes = ReadAttributes(method.GetCustomAttributes());
                    if (!methodAttributes.Any(attribute => attribute.Name.EndsWith("TestMethodAttribute", StringComparison.Ordinal)))
                    {
                        continue;
                    }

                    var dataRows = methodAttributes.Count(attribute => attribute.Name == "DataRowAttribute");
                    tests.Add(new TestCase(className, methodName, Math.Max(1, dataRows), classAttributes, methodAttributes));
                }

                if (current.BaseType.Kind != HandleKind.TypeDefinition)
                {
                    break;
                }

                current = _reader.GetTypeDefinition((TypeDefinitionHandle)current.BaseType);
            }
        }

        return tests;
    }

    public void Dispose()
    {
        _peReader.Dispose();
        foreach (var reader in _referencedAssemblies.Values)
        {
            reader.Dispose();
        }
    }

    // The values of an enum of the test assembly, by name.
    public Dictionary<string, long> ReadEnumValues(string fullName)
        => ReadEnumNames(new AttributeTypeName { FullName = fullName }).ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);

    // The string constants of a type of the test assembly, by name.
    public Dictionary<string, string> ReadStringConstants(string typeFullName)
    {
        foreach (var handle in _reader.TypeDefinitions)
        {
            var type = _reader.GetTypeDefinition(handle);
            if (GetFullName(type) != typeFullName)
            {
                continue;
            }

            var constants = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var fieldHandle in type.GetFields())
            {
                var field = _reader.GetFieldDefinition(fieldHandle);
                if ((field.Attributes & FieldAttributes.Literal) == 0)
                {
                    continue;
                }

                var constant = _reader.GetConstant(field.GetDefaultValue());
                if (constant.TypeCode == ConstantTypeCode.String)
                {
                    constants[_reader.GetString(field.Name)] = _reader.GetBlobReader(constant.Value).ReadConstant(ConstantTypeCode.String) as string;
                }
            }

            return constants;
        }

        throw new InvalidOperationException($"Type '{typeFullName}' wasn't found in the test assembly.");
    }

    private List<AttributeInfo> ReadAttributes(CustomAttributeHandleCollection handles)
    {
        var attributes = new List<AttributeInfo>();
        foreach (var handle in handles)
        {
            var attribute = _reader.GetCustomAttribute(handle);
            var name = GetAttributeTypeName(attribute);
            if (name is null)
            {
                continue;
            }

            var dimensions = 0;
            if (name == "DependsOnConfigurationAttribute")
            {
                var value = attribute.DecodeValue(AttributeTypeProvider.Instance);
                dimensions = Convert.ToInt32(value.FixedArguments[0].Value, CultureInfo.InvariantCulture);
            }

            attributes.Add(new AttributeInfo(name, dimensions));
        }

        return attributes;
    }

    private string GetAttributeTypeName(CustomAttribute attribute)
    {
        switch (attribute.Constructor.Kind)
        {
            case HandleKind.MethodDefinition:
                var definition = _reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor);
                return _reader.GetString(_reader.GetTypeDefinition(definition.GetDeclaringType()).Name);
            case HandleKind.MemberReference:
                var reference = _reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
                return reference.Parent.Kind switch
                {
                    HandleKind.TypeReference => _reader.GetString(_reader.GetTypeReference((TypeReferenceHandle)reference.Parent).Name),
                    HandleKind.TypeDefinition => _reader.GetString(_reader.GetTypeDefinition((TypeDefinitionHandle)reference.Parent).Name),
                    _ => null,
                };
            default:
                return null;
        }
    }

    private string GetFullName(TypeDefinition type)
    {
        var name = _reader.GetString(type.Name);
        var ns = _reader.GetString(type.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    // Enum values in attribute arguments are stored as numbers, so their names come from the enum's definition, in this
    // assembly or in a referenced assembly next to it.
    private string GetEnumName(AttributeTypeName type, object value)
    {
        var key = type.AssemblyName + "|" + type.FullName;
        if (!_enumNames.TryGetValue(key, out var names))
        {
            names = ReadEnumNames(type);
            _enumNames[key] = names;
        }

        var number = Convert.ToInt64(value, CultureInfo.InvariantCulture);
        return names.TryGetValue(number, out var name)
            ? name
            : throw new InvalidOperationException($"Enum '{type.FullName}' has no member with the value {number}.");
    }

    private Dictionary<long, string> ReadEnumNames(AttributeTypeName type)
    {
        var reader = _reader;
        if (type.AssemblyName is not null && !string.Equals(type.AssemblyName, _reader.GetString(_reader.GetAssemblyDefinition().Name), StringComparison.OrdinalIgnoreCase))
        {
            if (!_referencedAssemblies.TryGetValue(type.AssemblyName, out var peReader))
            {
                var path = Path.Combine(_directory, type.AssemblyName + ".dll");
                peReader = new PEReader(File.OpenRead(path));
                _referencedAssemblies[type.AssemblyName] = peReader;
            }

            reader = peReader.GetMetadataReader();
        }

        foreach (var handle in reader.TypeDefinitions)
        {
            var definition = reader.GetTypeDefinition(handle);
            var ns = reader.GetString(definition.Namespace);
            var name = reader.GetString(definition.Name);
            if ((ns.Length == 0 ? name : ns + "." + name) != type.FullName)
            {
                continue;
            }

            var names = new Dictionary<long, string>();
            foreach (var fieldHandle in definition.GetFields())
            {
                var field = reader.GetFieldDefinition(fieldHandle);
                if ((field.Attributes & FieldAttributes.Literal) == 0)
                {
                    continue;
                }

                var constant = reader.GetConstant(field.GetDefaultValue());
                var blob = reader.GetBlobReader(constant.Value);
                long number = constant.TypeCode switch
                {
                    ConstantTypeCode.Byte => blob.ReadByte(),
                    ConstantTypeCode.Int16 => blob.ReadInt16(),
                    ConstantTypeCode.Int32 => blob.ReadInt32(),
                    ConstantTypeCode.Int64 => blob.ReadInt64(),
                    _ => throw new InvalidOperationException($"Enum '{type.FullName}' has an unsupported underlying type."),
                };
                names[number] = reader.GetString(field.Name);
            }

            return names;
        }

        throw new InvalidOperationException($"Enum '{type.FullName}' wasn't found in '{type.AssemblyName ?? "the test assembly"}'.");
    }
}

internal sealed class AttributeInfo(string name, int dimensions)
{
    public string Name { get; } = name;

    // The DependsOnConfigurationAttribute flags, or 0.
    public int Dimensions { get; } = dimensions;
}

internal sealed class TestCase(string className, string methodName, int cases, IReadOnlyList<AttributeInfo> classAttributes, IReadOnlyList<AttributeInfo> methodAttributes)
{
    public string ClassName { get; } = className;

    public string MethodName { get; } = methodName;

    // The number of test cases: the method's data rows, or 1. Rows from [DynamicData] exist only at run time, so such a
    // method counts as 1 and the estimates are a little low.
    public int Cases { get; } = cases;

    public IReadOnlyList<AttributeInfo> Attributes { get; } = classAttributes.Concat(methodAttributes).ToList();

    public int Dimensions => Attributes.Aggregate(0, (dimensions, attribute) => dimensions | attribute.Dimensions);
}

internal sealed class AttributeTypeName
{
    public string FullName { get; set; }

    // The assembly that defines the type, or null for the test assembly.
    public string AssemblyName { get; set; }
}

internal sealed class AttributeTypeProvider : ICustomAttributeTypeProvider<AttributeTypeName>
{
    public static readonly AttributeTypeProvider Instance = new();

    public AttributeTypeName GetPrimitiveType(PrimitiveTypeCode typeCode) => new() { FullName = "System." + typeCode };

    public AttributeTypeName GetSystemType() => new() { FullName = "System.Type" };

    public AttributeTypeName GetSZArrayType(AttributeTypeName elementType) => new() { FullName = elementType.FullName + "[]" };

    public AttributeTypeName GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        var definition = reader.GetTypeDefinition(handle);
        return new() { FullName = Join(reader.GetString(definition.Namespace), reader.GetString(definition.Name)) };
    }

    public AttributeTypeName GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        var reference = reader.GetTypeReference(handle);
        string assemblyName = null;
        if (reference.ResolutionScope.Kind == HandleKind.AssemblyReference)
        {
            assemblyName = reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)reference.ResolutionScope).Name);
        }

        return new() { FullName = Join(reader.GetString(reference.Namespace), reader.GetString(reference.Name)), AssemblyName = assemblyName };
    }

    public AttributeTypeName GetTypeFromSerializedName(string name)
    {
        var parts = name.Split(',');
        return new() { FullName = parts[0].Trim(), AssemblyName = parts.Length > 1 ? parts[1].Trim() : null };
    }

    // The test matrix's enums are all int-based.
    public PrimitiveTypeCode GetUnderlyingEnumType(AttributeTypeName type) => PrimitiveTypeCode.Int32;

    public bool IsSystemType(AttributeTypeName type) => type.FullName == "System.Type";

    private static string Join(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;
}
