// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.CodeDom.Compiler;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

var builder = WebApplication.CreateSlimBuilder();
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.TypeInfoResolver = ResponseJsonContext.Default;
    options.SerializerOptions.Converters.Add(new ObjectConverter());
});

var app = builder.Build();
await using var appLifetime = app.ConfigureAwait(false);
app.MapGet("/", object () => new MixedUnion(TypedResults.NoContent()));
var endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).Single();

if (endpoint.Metadata.GetMetadata<GeneratedCodeAttribute>() is null)
{
    Console.Error.WriteLine("The endpoint was not generated.");
    return -1;
}

using var body = new MemoryStream();
var context = new DefaultHttpContext { RequestServices = app.Services };
context.Response.Body = body;
await endpoint.RequestDelegate!(context).ConfigureAwait(false);

var json = Encoding.UTF8.GetString(body.ToArray());
if (context.Response.StatusCode != 200 ||
    context.Response.ContentType != "application/json; charset=utf-8" ||
    json != "\"serialized as object\"")
{
    Console.Error.WriteLine($"Unexpected response: {context.Response.StatusCode}, {context.Response.ContentType}, {json}");
    return -1;
}

return 100;

public union MixedUnion(NoContent, string);

[JsonSerializable(typeof(object))]
internal sealed partial class ResponseJsonContext : JsonSerializerContext
{
}

internal sealed class ObjectConverter : JsonConverter<object>
{
    public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => throw new NotSupportedException();

    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        => writer.WriteStringValue("serialized as object");
}
