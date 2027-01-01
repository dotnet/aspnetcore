// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Net.Http;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;

public partial class OpenApiSchemaServiceTests : OpenApiDocumentServiceTestBase
{
    [Fact]
    public async Task SchemaDescriptions_HandlesSchemaReferences()
    {
        // Arrange
        var builder = CreateBuilder();

        // Act
        builder.MapPost("/", (DescribedReferencesDto dto) => { });

        // Assert
        await VerifyOpenApiDocument(builder, document =>
        {
            var operation = document.Paths["/"].Operations[HttpMethod.Post];
            var requestBody = operation.RequestBody;

            Assert.NotNull(requestBody);
            var content = Assert.Single(requestBody.Content);
            Assert.Equal("application/json", content.Key);
            Assert.NotNull(content.Value.Schema);
            var schema = content.Value.Schema;
            Assert.Equal(JsonSchemaType.Object, schema.Type);
            Assert.Collection(schema.Properties,
                property =>
                {
                    Assert.Equal("child1", property.Key);
                    var reference = Assert.IsType<OpenApiSchemaReference>(property.Value);
                    Assert.Equal("Property: DescribedReferencesDto.Child1", reference.Reference.Description);
                },
                property =>
                {
                    Assert.Equal("child2", property.Key);
                    var reference = Assert.IsType<OpenApiSchemaReference>(property.Value);
                    Assert.Equal("Property: DescribedReferencesDto.Child2", reference.Reference.Description);
                },
                property =>
                {
                    Assert.Equal("childNoDescription", property.Key);
                    var reference = Assert.IsType<OpenApiSchemaReference>(property.Value);
                    Assert.Null(reference.Reference.Description);
                });

            var referencedSchema = document.Components.Schemas["DescribedChildDto"];
            Assert.Equal("Class: DescribedChildDto", referencedSchema.Description);
        });

    }

    [Description("Class: DescribedReferencesDto")]
    public class DescribedReferencesDto
    {
        [Description("Property: DescribedReferencesDto.Child1")]
        public DescribedChildDto Child1 { get; set; }

        [Description("Property: DescribedReferencesDto.Child2")]
        public DescribedChildDto Child2 { get; set; }

        public DescribedChildDto ChildNoDescription { get; set; }
    }

    [Description("Class: DescribedChildDto")]
    public class DescribedChildDto
    {
        [Description("Property: DescribedChildDto.ChildValue")]
        public string ChildValue { get; set; }
    }

    [Fact]
    public async Task SchemaDescriptions_HandlesInlinedSchemas()
    {
        // Arrange
        var builder = CreateBuilder();

        var options = new OpenApiOptions();
        var originalCreateSchemaReferenceId = options.CreateSchemaReferenceId;
        options.CreateSchemaReferenceId = (x) => x.Type == typeof(DescribedInlinedDto) ? null : originalCreateSchemaReferenceId(x);

        // Act
        builder.MapPost("/", (DescribedInlinedSchemasDto dto) => { });

        // Assert
        await VerifyOpenApiDocument(builder, options, document =>
        {
            var operation = document.Paths["/"].Operations[HttpMethod.Post];
            var requestBody = operation.RequestBody;

            Assert.NotNull(requestBody);
            var content = Assert.Single(requestBody.Content);
            Assert.Equal("application/json", content.Key);
            Assert.NotNull(content.Value.Schema);
            var schema = content.Value.Schema;
            Assert.Equal(JsonSchemaType.Object, schema.Type);
            Assert.Collection(schema.Properties,
                property =>
                {
                    Assert.Equal("inlined1", property.Key);
                    var inlinedSchema = Assert.IsType<OpenApiSchema>(property.Value);
                    Assert.Equal("Property: DescribedInlinedSchemasDto.Inlined1", inlinedSchema.Description);
                },
                property =>
                {
                    Assert.Equal("inlined2", property.Key);
                    var inlinedSchema = Assert.IsType<OpenApiSchema>(property.Value);
                    Assert.Equal("Property: DescribedInlinedSchemasDto.Inlined2", inlinedSchema.Description);
                },
                property =>
                {
                    Assert.Equal("inlinedNoDescription", property.Key);
                    var inlinedSchema = Assert.IsType<OpenApiSchema>(property.Value);
                    Assert.Equal("Class: DescribedInlinedDto", inlinedSchema.Description);
                });
        });
    }

    [Description("Class: DescribedInlinedSchemasDto")]
    public class DescribedInlinedSchemasDto
    {
        [Description("Property: DescribedInlinedSchemasDto.Inlined1")]
        public DescribedInlinedDto Inlined1 { get; set; }

        [Description("Property: DescribedInlinedSchemasDto.Inlined2")]
        public DescribedInlinedDto Inlined2 { get; set; }

        public DescribedInlinedDto InlinedNoDescription { get; set; }
    }

    [Description("Class: DescribedInlinedDto")]
    public class DescribedInlinedDto
    {
        [Description("Property: DescribedInlinedDto.ChildValue")]
        public string ChildValue { get; set; }
    }

    [Fact]
    public async Task SchemaDescriptions_HandlesDerivedDescriptionAttributes()
    {
        var builder = CreateBuilder();

        builder.MapPost("/", (DerivedDescriptionDto dto) => { });

        await VerifyOpenApiDocument(builder, document =>
        {
            var schema = document.Components.Schemas["DerivedDescriptionDto"];
            Assert.Equal("Derived class description", schema.Description);
            var property = Assert.Single(schema.Properties);
            Assert.Equal("value", property.Key);
            Assert.Equal("Derived property description", property.Value.Description);
        });
    }

    private sealed class DerivedDescriptionAttribute(string description) : DescriptionAttribute(description);

    [DerivedDescription("Derived class description")]
    public class DerivedDescriptionDto
    {
        [DerivedDescription("Derived property description")]
        public string Value { get; set; }
    }

    [Fact]
    public async Task SchemaDeprecated_HandlesObsoleteType()
    {
        var builder = CreateBuilder();

#pragma warning disable CS0618 // Type or member is obsolete
        builder.MapPost("/", (ObsoleteDto dto) => { });
#pragma warning restore CS0618

        await VerifyOpenApiDocument(builder, document =>
        {
            var schema = document.Components.Schemas["ObsoleteDto"];
            Assert.True(schema.Deprecated);
        });
    }

    [Fact]
    public async Task SchemaDeprecated_HandlesObsoletePropertyWithInlinedSchema()
    {
        var builder = CreateBuilder();

        builder.MapPost("/", (DtoWithObsoleteInlinedProperty dto) => { });

        await VerifyOpenApiDocument(builder, document =>
        {
            var operation = document.Paths["/"].Operations[HttpMethod.Post];
            var content = Assert.Single(operation.RequestBody.Content);
            var schema = content.Value.Schema;

            Assert.Collection(schema.Properties,
                property =>
                {
                    Assert.Equal("active", property.Key);
                    Assert.False(property.Value.Deprecated);
                },
                property =>
                {
                    Assert.Equal("legacy", property.Key);
                    Assert.True(property.Value.Deprecated);
                });
        });
    }

    [Fact]
    public async Task SchemaDeprecated_HandlesObsoletePropertyWithSchemaReference()
    {
        var builder = CreateBuilder();

        builder.MapPost("/", (DtoWithObsoleteReferenceProperty dto) => { });

        await VerifyOpenApiDocument(builder, document =>
        {
            var operation = document.Paths["/"].Operations[HttpMethod.Post];
            var content = Assert.Single(operation.RequestBody.Content);
            var schema = content.Value.Schema;

            Assert.Collection(schema.Properties,
                property =>
                {
                    Assert.Equal("current", property.Key);
                    var reference = Assert.IsType<OpenApiSchemaReference>(property.Value);
                    Assert.False(reference.Deprecated);
                },
                property =>
                {
                    Assert.Equal("old", property.Key);
                    var reference = Assert.IsType<OpenApiSchemaReference>(property.Value);
                    Assert.True(reference.Deprecated);
                });

            var referencedSchema = document.Components.Schemas["NonObsoleteChildDto"];
            Assert.False(referencedSchema.Deprecated);
        });
    }

    [Fact]
    public async Task SchemaDeprecated_ObsoletePropertyDoesNotDeprecateReferencedSchemaAcrossEndpoints()
    {
        var builder = CreateBuilder();

        builder.MapPost("/orders", (DtoWithOnlyObsoleteReferenceProperty dto) => { });
        builder.MapPost("/shipments", (DtoWithOnlyCurrentReferenceProperty dto) => { });

        var document = await VerifyOpenApiDocument(builder, _ => { });
        var actual = await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_2);
        var expected = """
            {
              "openapi": "3.2.0",
              "info": {
                "title": "OpenApiDocumentServiceTests | Test",
                "version": "1.0.0"
              },
              "paths": {
                "/orders": {
                  "post": {
                    "tags": [
                      "OpenApiDocumentServiceTests"
                    ],
                    "requestBody": {
                      "content": {
                        "application/json": {
                          "schema": {
                            "$ref": "#/components/schemas/DtoWithOnlyObsoleteReferenceProperty"
                          }
                        }
                      }
                    },
                    "responses": {
                      "200": {
                        "description": "OK"
                      }
                    }
                  }
                },
                "/shipments": {
                  "post": {
                    "tags": [
                      "OpenApiDocumentServiceTests"
                    ],
                    "requestBody": {
                      "content": {
                        "application/json": {
                          "schema": {
                            "$ref": "#/components/schemas/DtoWithOnlyCurrentReferenceProperty"
                          }
                        }
                      }
                    },
                    "responses": {
                      "200": {
                        "description": "OK"
                      }
                    }
                  }
                }
              },
              "components": {
                "schemas": {
                  "DtoWithOnlyCurrentReferenceProperty": {
                    "type": "object",
                    "properties": {
                      "current": {
                        "$ref": "#/components/schemas/NonObsoleteChildDto"
                      }
                    }
                  },
                  "DtoWithOnlyObsoleteReferenceProperty": {
                    "type": "object",
                    "properties": {
                      "old": {
                        "deprecated": true,
                        "$ref": "#/components/schemas/NonObsoleteChildDto"
                      }
                    }
                  },
                  "NonObsoleteChildDto": {
                    "type": "object",
                    "properties": {
                      "value": {
                        "type": [
                          "null",
                          "string"
                        ]
                      }
                    }
                  }
                }
              },
              "tags": [
                {
                  "name": "OpenApiDocumentServiceTests"
                }
              ]
            }
            """;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(actual), JsonNode.Parse(expected)), $"Actual: {actual}");
    }

    [Fact]
    public async Task SchemaDeprecated_ObsoleteNullablePropertyDoesNotDeprecateReferencedSchema()
    {
        var builder = CreateBuilder();

        builder.MapPost("/", (DtoWithObsoleteNullableReferenceProperty dto) => { });

        var document = await VerifyOpenApiDocument(builder, _ => { });
        var actual = await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_2);
        // "deprecated" is inside the oneOf branch instead of on "old" until #69727 is fixed.
        var expected = """
            {
              "openapi": "3.2.0",
              "info": {
                "title": "OpenApiDocumentServiceTests | Test",
                "version": "1.0.0"
              },
              "paths": {
                "/": {
                  "post": {
                    "tags": [
                      "OpenApiDocumentServiceTests"
                    ],
                    "requestBody": {
                      "content": {
                        "application/json": {
                          "schema": {
                            "$ref": "#/components/schemas/DtoWithObsoleteNullableReferenceProperty"
                          }
                        }
                      }
                    },
                    "responses": {
                      "200": {
                        "description": "OK"
                      }
                    }
                  }
                }
              },
              "components": {
                "schemas": {
                  "DtoWithObsoleteNullableReferenceProperty": {
                    "type": "object",
                    "properties": {
                      "old": {
                        "oneOf": [
                          {
                            "type": "null"
                          },
                          {
                            "deprecated": true,
                            "$ref": "#/components/schemas/NonObsoleteChildDto"
                          }
                        ]
                      }
                    }
                  },
                  "NonObsoleteChildDto": {
                    "type": "object",
                    "properties": {
                      "value": {
                        "type": [
                          "null",
                          "string"
                        ]
                      }
                    }
                  }
                }
              },
              "tags": [
                {
                  "name": "OpenApiDocumentServiceTests"
                }
              ]
            }
            """;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(actual), JsonNode.Parse(expected)), $"Actual: {actual}");
    }

    [Fact]
    public async Task SchemaDeprecated_ObsoletePropertyOfObsoleteTypeKeepsReferencedSchemaDeprecated()
    {
        var builder = CreateBuilder();

        builder.MapPost("/", (DtoWithObsoleteReferencePropertyOfObsoleteType dto) => { });

        var document = await VerifyOpenApiDocument(builder, _ => { });
        var actual = await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_2);
        var expected = """
            {
              "openapi": "3.2.0",
              "info": {
                "title": "OpenApiDocumentServiceTests | Test",
                "version": "1.0.0"
              },
              "paths": {
                "/": {
                  "post": {
                    "tags": [
                      "OpenApiDocumentServiceTests"
                    ],
                    "requestBody": {
                      "content": {
                        "application/json": {
                          "schema": {
                            "$ref": "#/components/schemas/DtoWithObsoleteReferencePropertyOfObsoleteType"
                          }
                        }
                      }
                    },
                    "responses": {
                      "200": {
                        "description": "OK"
                      }
                    }
                  }
                }
              },
              "components": {
                "schemas": {
                  "DtoWithObsoleteReferencePropertyOfObsoleteType": {
                    "type": "object",
                    "properties": {
                      "old": {
                        "deprecated": true,
                        "$ref": "#/components/schemas/ObsoleteDto"
                      }
                    }
                  },
                  "ObsoleteDto": {
                    "type": "object",
                    "properties": {
                      "name": {
                        "type": [
                          "null",
                          "string"
                        ]
                      }
                    },
                    "deprecated": true
                  }
                }
              },
              "tags": [
                {
                  "name": "OpenApiDocumentServiceTests"
                }
              ]
            }
            """;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(actual), JsonNode.Parse(expected)), $"Actual: {actual}");
    }

    [Fact]
    public async Task SchemaDeprecated_NonObsoleteTypeIsNotDeprecated()
    {
        var builder = CreateBuilder();

        builder.MapPost("/", (NonObsoleteChildDto dto) => { });

        await VerifyOpenApiDocument(builder, document =>
        {
            var schema = document.Components.Schemas["NonObsoleteChildDto"];
            Assert.False(schema.Deprecated);
        });
    }

    [Obsolete("This type is deprecated.")]
    public class ObsoleteDto
    {
        public string Name { get; set; }
    }

    public class DtoWithObsoleteInlinedProperty
    {
        public string Active { get; set; }
        [Obsolete("Use Active instead.")]
        public string Legacy { get; set; }
    }

    public class DtoWithObsoleteReferenceProperty
    {
        public NonObsoleteChildDto Current { get; set; }
        [Obsolete("Use Current instead.")]
        public NonObsoleteChildDto Old { get; set; }
    }

    public class NonObsoleteChildDto
    {
        public string Value { get; set; }
    }

    public class DtoWithOnlyObsoleteReferenceProperty
    {
        [Obsolete("Use something else.")]
        public NonObsoleteChildDto Old { get; set; }
    }

    public class DtoWithOnlyCurrentReferenceProperty
    {
        public NonObsoleteChildDto Current { get; set; }
    }

#nullable enable
    public class DtoWithObsoleteNullableReferenceProperty
    {
        [Obsolete("Use something else.")]
        public NonObsoleteChildDto? Old { get; set; }
    }
#nullable restore

    public class DtoWithObsoleteReferencePropertyOfObsoleteType
    {
        [Obsolete("Use something else.")]
        public ObsoleteDto Old { get; set; }
    }
}
