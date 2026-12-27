// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.JsonPatch.SystemTextJson.Converters;
using Microsoft.AspNetCore.JsonPatch.SystemTextJson.Exceptions;
using Microsoft.AspNetCore.JsonPatch.SystemTextJson.Operations;
using Xunit;

namespace Microsoft.AspNetCore.JsonPatch.SystemTextJson;

public class JsonPatchDocumentTest
{
    [Fact]
    public void ApplyToObjectWithErrorCallback_DoesNotApplyOperationsAfterTheFirstError()
    {
        // Arrange
        var targetObject = new SimpleObject { StringProperty = "before" };
        var patchDocument = new JsonPatchDocument();
        // The first operation fails: the target value does not match.
        patchDocument.Operations.Add(new Operation("test", "/StringProperty", "", "not-the-value"));
        // The second operation must not run once the first one has reported an error.
        patchDocument.Operations.Add(new Operation("replace", "/StringProperty", "", "after"));

        var errors = new List<JsonPatchError>();

        // Act
        patchDocument.ApplyTo(targetObject, error => errors.Add(error));

        // Assert
        Assert.Single(errors);
        Assert.Equal("before", targetObject.StringProperty);
    }

    [Fact]
    public void ApplyToTypedObjectWithErrorCallback_DoesNotApplyOperationsAfterTheFirstError()
    {
        // Arrange
        var targetObject = new SimpleObject { StringProperty = "before" };
        var patchDocument = new JsonPatchDocument<SimpleObject>();
        patchDocument.Operations.Add(new Operation<SimpleObject>("test", "/StringProperty", "", "not-the-value"));
        patchDocument.Operations.Add(new Operation<SimpleObject>("replace", "/StringProperty", "", "after"));

        var errors = new List<JsonPatchError>();

        // Act
        patchDocument.ApplyTo(targetObject, error => errors.Add(error));

        // Assert
        Assert.Single(errors);
        Assert.Equal("before", targetObject.StringProperty);
    }

    [Fact]
    public void ApplyToObjectWithErrorCallback_ReportsOnlyTheFirstError()
    {
        // Arrange
        var targetObject = new SimpleObject { StringProperty = "before" };
        var patchDocument = new JsonPatchDocument();
        patchDocument.Operations.Add(new Operation("test", "/StringProperty", "", "not-the-value"));
        patchDocument.Operations.Add(new Operation("test", "/StringProperty", "", "also-not-the-value"));

        var errors = new List<JsonPatchError>();

        // Act
        patchDocument.ApplyTo(targetObject, error => errors.Add(error));

        // Assert
        Assert.Single(errors);
    }

    [Fact]
    public void DoubleSlashAtBeginningShouldParseCorrectly()
    {
        // Arrange
        var patchDocument = new JsonPatchDocument();
        var targetObject = new JsonObject { [""] = new JsonObject() };

        // Act
        patchDocument.Add("//NewInt", 1);
        patchDocument.ApplyTo(targetObject);

        // Assert
        var operation = Assert.Single(patchDocument.Operations);
        Assert.Equal("add", operation.op);
        Assert.Equal("//NewInt", operation.path);
        Assert.Equal(1, operation.value);
        Assert.Equal(1, targetObject[""]["NewInt"].GetValue<int>());
    }

    [Fact]
    public void DoubleSlashAtEndShouldParseCorrectly()
    {
        // Arrange
        var patchDocument = new JsonPatchDocument();
        var targetObject = new JsonObject { ["NewInt"] = new JsonObject { [""] = new JsonObject() } };

        // Act
        patchDocument.Add("NewInt//", 1);
        patchDocument.ApplyTo(targetObject);

        // Assert
        var operation = Assert.Single(patchDocument.Operations);
        Assert.Equal("add", operation.op);
        Assert.Equal("/NewInt//", operation.path);
        Assert.Equal(1, operation.value);
        Assert.Equal(1, targetObject["NewInt"][""][""].GetValue<int>());
    }

    [Fact]
    public void SingleSlashShouldReferToEmptyStringKey()
    {
        // Arrange
        // Per RFC 6901, "/" references the member with the empty string ("") as its key,
        // which is distinct from an empty path that references the whole document.
        var patchDocument = new JsonPatchDocument();
        var targetObject = new JsonObject { [""] = 0 };

        // Act
        patchDocument.Replace("/", 1);
        patchDocument.ApplyTo(targetObject);

        // Assert
        var operation = Assert.Single(patchDocument.Operations);
        Assert.Equal("replace", operation.op);
        Assert.Equal("/", operation.path);
        Assert.Equal(1, operation.value);
        Assert.Equal(1, targetObject[""].GetValue<int>());
    }

    [Fact]
    public void SingleSlashShouldAddEmptyStringKey()
    {
        // Arrange
        var patchDocument = new JsonPatchDocument();
        var targetObject = new JsonObject();

        // Act
        patchDocument.Add("/", 1);
        patchDocument.ApplyTo(targetObject);

        // Assert
        var operation = Assert.Single(patchDocument.Operations);
        Assert.Equal("add", operation.op);
        Assert.Equal("/", operation.path);
        Assert.Equal(1, operation.value);
        Assert.Equal(1, targetObject[""].GetValue<int>());
    }

    [Fact]
    public void EmptyStringPathIsPreservedAndDistinctFromSingleSlash()
    {
        // Arrange
        // Per RFC 6901, an empty string references the whole document and must never be
        // normalized to "/", which references the member with the empty string key.
        var patchDocument = new JsonPatchDocument();

        // Act
        patchDocument.Add("", 1);
        patchDocument.Add("/", 2);

        // Assert
        Assert.Collection(patchDocument.Operations,
            operation =>
            {
                Assert.Equal("add", operation.op);
                Assert.Equal("", operation.path);
                Assert.Equal(1, operation.value);
            },
            operation =>
            {
                Assert.Equal("add", operation.op);
                Assert.Equal("/", operation.path);
                Assert.Equal(2, operation.value);
            });
    }

    [Fact]
    public void NonGenericPatchDocToGenericMustSerialize()
    {
        // Arrange
        var targetObject = new SimpleObject()
        {
            StringProperty = "A",
            AnotherStringProperty = "B"
        };

        var patchDocument = new JsonPatchDocument();
        patchDocument.Copy("StringProperty", "AnotherStringProperty");

        var serialized = JsonSerializer.Serialize(patchDocument);
        var deserialized = JsonSerializer.Deserialize<JsonPatchDocument<SimpleObject>>(serialized);

        // Act
        deserialized.ApplyTo(targetObject);

        // Assert
        Assert.Equal("A", targetObject.AnotherStringProperty);
    }

    public class Employee
    {
        public int EmployeeId { get; set; }
        public string Name { get; set; }
    }

    public class SalariedEmployee : Employee
    {
        public decimal AnnualSalary { get; set; }
    }

    public class Organization
    {
        public List<Employee> Employees { get; } = new();
    }

    [Fact]
    public void ListWithGenericTypeWorkForSpecificChildren()
    {
        //Arrange
        var org = new Organization();
        // Populate Employees with two employees
        org.Employees.Add(new SalariedEmployee { EmployeeId = 2, Name = "Jane", AnnualSalary = 50000 });
        org.Employees.Add(new Employee { EmployeeId = 1, Name = "John" });

        var doc = new JsonPatchDocument<Organization>();
        doc.Operations.Add(new Operations.Operation<Organization>("add", "/Employees/0/AnnualSalary", "", 100));

        // Act
        doc.ApplyTo(org);

        // Assert
        Assert.Equal(100, (org.Employees[0] as SalariedEmployee).AnnualSalary);
    }

    [Fact]
    public void GenericPatchDocToNonGenericMustSerialize()
    {
        // Arrange
        var targetObject = new SimpleObject()
        {
            StringProperty = "A",
            AnotherStringProperty = "B"
        };

        var patchDocTyped = new JsonPatchDocument<SimpleObject>();
        patchDocTyped.Copy(o => o.StringProperty, o => o.AnotherStringProperty);

        var patchDocUntyped = new JsonPatchDocument();
        patchDocUntyped.Copy("StringProperty", "AnotherStringProperty");

        var serializedTyped = JsonSerializer.Serialize(patchDocTyped);
        var serializedUntyped = JsonSerializer.Serialize(patchDocUntyped);
        var deserialized = JsonSerializer.Deserialize<JsonPatchDocument>(serializedTyped);

        // Act
        deserialized.ApplyTo(targetObject);

        // Assert
        Assert.Equal("A", targetObject.AnotherStringProperty);
    }

    [Fact]
    public void Deserialization_Successful_ForValidJsonPatchDocument()
    {
        // Arrange
        var doc = new SimpleObject()
        {
            StringProperty = "A",
            DecimalValue = 10,
            DoubleValue = 10,
            FloatValue = 10,
            IntegerValue = 10
        };

        var patchDocument = new JsonPatchDocument<SimpleObject>();
        patchDocument.Replace(o => o.StringProperty, "B");
        patchDocument.Replace(o => o.DecimalValue, 12);
        patchDocument.Replace(o => o.DoubleValue, 12);
        patchDocument.Replace(o => o.FloatValue, 12);
        patchDocument.Replace(o => o.IntegerValue, 12);

        // default: no envelope
        var serialized = JsonSerializer.Serialize(patchDocument);

        // Act
        var deserialized = JsonSerializer.Deserialize<JsonPatchDocument<SimpleObject>>(serialized);

        // Assert
        Assert.IsType<JsonPatchDocument<SimpleObject>>(deserialized);
    }

    [Fact]
    public void Deserialization_Fails_ForInvalidJsonPatchDocument()
    {
        // Arrange
        var serialized = "{\"Operations\": [{ \"op\": \"replace\", \"path\": \"/title\", \"value\": \"New Title\"}]}";

        // Act
        var exception = Assert.Throws<JsonException>(() =>
        {
            var deserialized
                = JsonSerializer.Deserialize<JsonPatchDocument>(serialized);
        });

        // Assert
        Assert.Equal("The JSON patch document was malformed and could not be parsed.", exception.Message);
    }

    [Fact]
    public void Deserialization_Fails_ForInvalidTypedJsonPatchDocument()
    {
        // Arrange
        var serialized = "{\"Operations\": [{ \"op\": \"replace\", \"path\": \"/title\", \"value\": \"New Title\"}]}";

        // Act
        var exception = Assert.Throws<JsonException>(() =>
        {
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            options.Converters.Add(new JsonConverterForJsonPatchDocumentOfT<SimpleObject>());
            var deserialized
                = JsonSerializer.Deserialize<JsonPatchDocument<SimpleObject>>(serialized, options);
        });

        // Assert
        Assert.Equal("The JSON patch document was malformed and could not be parsed.", exception.Message);
    }

    [Fact]
    public void Deserialization_RespectsNamingPolicy()
    {
        // Arrange
        var childToAdd = new SimpleObject
        {
            GuidValue = Guid.NewGuid(),
            StringProperty = "some test data"
        };

        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault;

        var json = GeneratePatchDocumentJson(childToAdd, options);

        var getTestObject = () => new SimpleObject() { SimpleObjectList = new() };

        //Act
        var docSuccess = DeserializePatchDocumentWithNamingPolicy(json, JsonNamingPolicy.CamelCase);
        var docFail = DeserializePatchDocumentWithNamingPolicy(json, JsonNamingPolicy.KebabCaseLower);

        // Assert

        // The following call should succeed
        docSuccess.ApplyTo(getTestObject());

        // The following call should fail
        Assert.Throws<JsonPatchException>(() =>
        {
            docFail.ApplyTo(getTestObject());
        });
    }

    private static JsonPatchDocument<SimpleObject> DeserializePatchDocumentWithNamingPolicy(string json, JsonNamingPolicy policy)
    {
        var compatibleSerializerOption = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        compatibleSerializerOption.PropertyNamingPolicy = policy;
        var docSuccess = JsonSerializer.Deserialize<JsonPatchDocument<SimpleObject>>(json, compatibleSerializerOption);
        return docSuccess;
    }

    private string GeneratePatchDocumentJson(SimpleObject toAdd, JsonSerializerOptions jsonSerializerOptions)
    {
        var document = new JsonPatchDocument<SimpleObject>();
        var operation = new Operation<SimpleObject>
        {
            op = "add",
            path = "/simpleObjectList/-",
            value = toAdd
        };
        document.Operations.Add(operation);

        return JsonSerializer.Serialize<JsonPatchDocument<SimpleObject>>(document, jsonSerializerOptions);
    }

    [Fact]
    public void Serialization_ShouldExcludeFrom_WhenNullAndNotMoveOrCopy()
    {
        // Arrange
        JsonPatchDocument patchDocument = new();
        patchDocument.Add("/a/b/c", "foo");
        patchDocument.Remove("/x/y/z");
        patchDocument.Replace("/d/e", "bar");
        patchDocument.Test("/f/e", "t1");
        patchDocument.Replace("/a/b/c", null);

        var json = JsonSerializer.Serialize(patchDocument);

        // Assert
        var expectedJson = """
        [{"value":"foo","path":"/a/b/c","op":"add"},{"path":"/x/y/z","op":"remove"},
        {"value":"bar","path":"/d/e","op":"replace"},{ "value":"t1","path":"/f/e","op":"test"},
        {"value":null,"path":"/a/b/c","op":"replace"}]
        """;

        // Act
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expectedJson), JsonNode.Parse(json)));
    }
}
