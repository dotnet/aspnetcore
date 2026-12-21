#pragma warning disable ASP0029 // Type is for evaluation purposes only and is subject to change or removal in future updates. Suppress this diagnostic to proceed.

// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel.DataAnnotations;
using System.Net.Mime;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Validation;

namespace Microsoft.AspNetCore.Http.Extensions.Tests;

public class ValidationEndpointFilterFactoryTests : LoggedTest
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MemberlessCollectionErrors_UseElementKeysWithBoundedAllocationGrowth(bool observeCallbacks)
    {
        long previousMemberlessAllocation = 0;
        foreach (var count in new[] { 128, 256, 512 })
        {
            var allocations = new Dictionary<CollectionErrorKind, long>();
            foreach (var kind in Enum.GetValues<CollectionErrorKind>())
            {
                var state = new CollectionValidationState
                {
                    Kind = kind,
                    ErrorsPerItem = 8,
                    MeasureAllocations = true,
                    ObserveCallbacks = observeCallbacks
                };
                var (services, endpoint) = CreateCollectionEndpoint(state);
                using var serviceProvider = services;
                var payload = JsonSerializer.SerializeToUtf8Bytes(
                    Enumerable.Range(0, count).Select(i => new CollectionItem { Id = i }), JsonSerializerOptions.Web);

                await InvokeCollectionEndpointAsync(endpoint, services, payload);
                var errors = await InvokeCollectionEndpointAsync(endpoint, services, payload);

                Assert.Equal(count * 2, state.ValidatedItems);
                Assert.Equal(count * state.ErrorsPerItem * 2, state.ProducedResults);
                Assert.Equal(0, state.HandlerCalls);
                Assert.Equal(count, errors.Count);
                for (var i = 0; i < count; i++)
                {
                    var key = kind == CollectionErrorKind.Membered ? $"items[{i}].Id" : $"items[{i}]";
                    var expected = kind == CollectionErrorKind.Constant
                        ? ["constant error"]
                        : Enumerable.Range(0, state.ErrorsPerItem).Select(j => $"error {i}:{j}").ToArray();
                    Assert.Equal(expected, errors[key]);
                }
                allocations[kind] = state.ValidationAllocatedBytes;
            }

            var memberless = allocations[CollectionErrorKind.Memberless];
            var membered = allocations[CollectionErrorKind.Membered];
            var constant = allocations[CollectionErrorKind.Constant];
            Assert.True(memberless < membered * 3 + constant + 64 * 1024,
                $"{count} items allocated {memberless:N0} bytes for memberless, {membered:N0} for membered, and {constant:N0} for constant errors.");
            if (previousMemberlessAllocation > 0)
            {
                Assert.True(memberless < previousMemberlessAllocation * 3 + 64 * 1024,
                    $"Doubling the collection to {count} items grew memberless allocations from {previousMemberlessAllocation:N0} to {memberless:N0} bytes.");
            }
            previousMemberlessAllocation = memberless;
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task NestedMemberlessCollections_UseElementKeysAndPreserveOrderingAndCallbacks(bool observeCallbacks, bool problemDetailsService)
    {
        var state = new CollectionValidationState { RepeatMessages = true, ObserveCallbacks = observeCallbacks };
        var (services, endpoint) = CreateCollectionEndpoint(state, nested: true, problemDetailsService);
        using var serviceProvider = services;
        var payload = JsonSerializer.SerializeToUtf8Bytes(new CollectionEnvelope
        {
            Groups =
            [
                new() { Items = [new() { Id = 0 }, null, new() { Id = 1 }] },
                new() { Items = [new() { Id = 2 }, new() { Id = 0 }] }
            ]
        }, JsonSerializerOptions.Web);

        var errors = await InvokeCollectionEndpointAsync(endpoint, services, payload);

        Assert.Equal(0, state.HandlerCalls);
        Assert.Equal(4, state.ValidatedItems);
        Assert.Equal(12, state.ProducedResults);
        var elements = new[]
        {
            (Id: 0, Path: "Groups[0].Items[0]"), (Id: 1, Path: "Groups[0].Items[2]"),
            (Id: 2, Path: "Groups[1].Items[0]"), (Id: 0, Path: "Groups[1].Items[1]")
        };
        Assert.Equal(elements.Select(element => element.Path), errors.Keys);
        foreach (var (id, path) in elements)
        {
            Assert.Equal(new[] { $"error {id}:0", $"error {id}:1" }, errors[path]);
        }
        Assert.Equal(string.Empty, state.Context!.CurrentValidationPath);
        Assert.Equal(0, state.Context.CurrentDepth);
        if (observeCallbacks)
        {
            Assert.Same(state.PublishedErrors, state.Context.ValidationErrors);
            Assert.Equal(12, state.Reports.Count);
            var reportIndex = 0;
            foreach (var (id, path) in elements)
            {
                for (var i = 0; i < state.ErrorsPerItem; i++)
                {
                    for (var repeat = 0; repeat < (i == 0 ? 2 : 1); repeat++)
                    {
                        var (error, currentPath) = state.Reports[reportIndex++];
                        Assert.Equal(string.Empty, error.Name);
                        Assert.Equal(path, error.Path);
                        Assert.Equal(path, currentPath);
                        Assert.Equal(id, Assert.IsType<CollectionItem>(error.Container).Id);
                        Assert.Equal(new[] { $"error {id}:{i}" }, error.Errors);
                    }
                }
            }
        }
        else
        {
            Assert.Empty(state.Reports);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ValidCollection_ReachesHandler(bool nested)
    {
        var state = new CollectionValidationState { ErrorsPerItem = 0 };
        var (services, endpoint) = CreateCollectionEndpoint(state, nested);
        using var serviceProvider = services;
        var payload = nested
            ? JsonSerializer.SerializeToUtf8Bytes(new CollectionEnvelope { Groups = [new() { Items = [new() { Id = 0 }] }] }, JsonSerializerOptions.Web)
            : JsonSerializer.SerializeToUtf8Bytes(new[] { new CollectionItem { Id = 0 } }, JsonSerializerOptions.Web);
        var context = CreateCollectionHttpContext(services, payload);
        using var requestBody = context.Request.Body;
        using var responseBody = context.Response.Body;

        await endpoint.RequestDelegate!(context);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Equal(1, state.ValidatedItems);
        Assert.Equal(1, state.HandlerCalls);
        Assert.Null(state.Context!.ValidationErrors);
    }

    [Fact]
    public async Task GetHttpValidationProblemDetailsWhenProblemDetailsServiceNotRegistered()
    {
        var services = new ServiceCollection();
        services.AddValidation();
        var serviceProvider = services.BuildServiceProvider();

        var builder = new DefaultEndpointRouteBuilder(new ApplicationBuilder(serviceProvider));

        // Act - Create one endpoint with validation
        builder.MapGet("validation-test", ([Range(5, 10)] int param) => "Validation enabled here.");

        // Build the endpoints
        var dataSource = Assert.Single(builder.DataSources);
        var endpoints = dataSource.Endpoints;

        // Get filter factories from endpoint
        var endpoint = endpoints[0];

        var context = new DefaultHttpContext
        {
            RequestServices = serviceProvider
        };

        context.Request.Method = "GET";
        context.Request.QueryString = new QueryString("?param=15");
        using var ms = new MemoryStream();
        context.Response.Body = ms;

        await endpoint.RequestDelegate(context);

        // Assert
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.StartsWith(MediaTypeNames.Application.Json, context.Response.ContentType, StringComparison.OrdinalIgnoreCase);

        ms.Seek(0, SeekOrigin.Begin);
        var problemDetails = await JsonSerializer.DeserializeAsync<ProblemDetails>(ms, JsonSerializerOptions.Web);

        Assert.Equal("One or more validation errors occurred.", problemDetails.Title);

        // Check that ProblemDetails contains the errors object with 1 validation error
        Assert.True(problemDetails.Extensions.TryGetValue("errors", out var errorsObj));
        var errors = Assert.IsType<JsonElement>(errorsObj);
        Assert.True(errors.EnumerateObject().Count() == 1);
    }

    [Fact]
    public async Task UseProblemDetailsServiceWhenAddedInServiceCollection()
    {
        var services = new ServiceCollection();
        services.AddValidation();
        services.AddProblemDetails();
        var serviceProvider = services.BuildServiceProvider();

        var builder = new DefaultEndpointRouteBuilder(new ApplicationBuilder(serviceProvider));

        // Act - Create one endpoint with validation
        builder.MapGet("validation-test", ([Range(5, 10)] int param) => "Validation enabled here.");

        // Build the endpoints
        var dataSource = Assert.Single(builder.DataSources);
        var endpoints = dataSource.Endpoints;

        // Get filter factories from endpoint
        var endpoint = endpoints[0];

        var context = new DefaultHttpContext
        {
            RequestServices = serviceProvider
        };

        context.Request.Method = "GET";
        context.Request.QueryString = new QueryString("?param=15");
        using var ms = new MemoryStream();
        context.Response.Body = ms;

        await endpoint.RequestDelegate(context);

        // Assert
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.StartsWith(MediaTypeNames.Application.ProblemJson, context.Response.ContentType, StringComparison.OrdinalIgnoreCase);

        ms.Seek(0, SeekOrigin.Begin);
        var problemDetails = await JsonSerializer.DeserializeAsync<ProblemDetails>(ms, JsonSerializerOptions.Web);

        // Check if the response is an actual ProblemDetails object
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.5.1", problemDetails.Type);
        Assert.Equal("One or more validation errors occurred.", problemDetails.Title);
        Assert.Equal(StatusCodes.Status400BadRequest, problemDetails.Status);

        // Check that ProblemDetails contains the errors object with 1 validation error
        Assert.True(problemDetails.Extensions.TryGetValue("errors", out var errorsObj));
        var errors = Assert.IsType<JsonElement>(errorsObj);
        Assert.True(errors.EnumerateObject().Count() == 1);
    }

    [Fact]
    public async Task UseProblemDetailsServiceWithCallbackWhenAddedInServiceCollection()
    {
        var services = new ServiceCollection();
        services.AddValidation();

        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
            {
                context.ProblemDetails.Extensions.Add("timestamp", DateTimeOffset.Now);
            };
        });

        var serviceProvider = services.BuildServiceProvider();

        var builder = new DefaultEndpointRouteBuilder(new ApplicationBuilder(serviceProvider));

        // Act - Create one endpoint with validation
        builder.MapGet("validation-test", ([Range(5, 10)] int param) => "Validation enabled here.");

        // Build the endpoints
        var dataSource = Assert.Single(builder.DataSources);
        var endpoints = dataSource.Endpoints;

        // Get filter factories from endpoint
        var endpoint = endpoints[0];

        var context = new DefaultHttpContext
        {
            RequestServices = serviceProvider
        };

        context.Request.Method = "GET";
        context.Request.QueryString = new QueryString("?param=15");
        using var ms = new MemoryStream();
        context.Response.Body = ms;

        await endpoint.RequestDelegate(context);

        // Assert
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.StartsWith(MediaTypeNames.Application.ProblemJson, context.Response.ContentType, StringComparison.OrdinalIgnoreCase);

        ms.Seek(0, SeekOrigin.Begin);
        var problemDetails = await JsonSerializer.DeserializeAsync<ProblemDetails>(ms, JsonSerializerOptions.Web);

        // Check if the response is an actual ProblemDetails object
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.5.1", problemDetails.Type);
        Assert.Equal("One or more validation errors occurred.", problemDetails.Title);
        Assert.Equal(StatusCodes.Status400BadRequest, problemDetails.Status);

        // Check that ProblemDetails contains the errors object with 1 validation error
        Assert.True(problemDetails.Extensions.TryGetValue("errors", out var errorsObj));
        var errors = Assert.IsType<JsonElement>(errorsObj);
        Assert.True(errors.EnumerateObject().Count() == 1);

        // Check that ProblemDetails customizations are applied in the response
        Assert.True(problemDetails.Extensions.ContainsKey("timestamp"));
    }

    private (ServiceProvider Services, Endpoint Endpoint) CreateCollectionEndpoint(
        CollectionValidationState state, bool nested = false, bool problemDetailsService = false)
    {
        var services = new ServiceCollection();
        services.AddSingleton(LoggerFactory);
        services.AddSingleton(state);
        services.AddValidation(options => options.Resolvers.Add(new CollectionValidationResolver(state)));
        if (problemDetailsService)
        {
            services.AddProblemDetails();
        }
        var serviceProvider = services.BuildServiceProvider();
        var builder = new DefaultEndpointRouteBuilder(new ApplicationBuilder(serviceProvider));
        if (nested)
        {
            builder.MapPost("/validation", (CollectionEnvelope envelope) =>
            {
                state.HandlerCalls++;
                return Results.Ok();
            });
        }
        else
        {
            builder.MapPost("/validation", (CollectionItem[] items) =>
            {
                state.HandlerCalls++;
                return Results.Ok();
            });
        }

        return (serviceProvider, Assert.Single(Assert.Single(builder.DataSources).Endpoints));
    }

    private static DefaultHttpContext CreateCollectionHttpContext(IServiceProvider services, byte[] payload)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Features.Set<IHttpRequestBodyDetectionFeature>(new CollectionRequestBodyDetectionFeature());
        context.Request.Method = "POST";
        context.Request.ContentType = MediaTypeNames.Application.Json;
        context.Request.ContentLength = payload.Length;
        context.Request.Body = new MemoryStream(payload);
        context.Response.Body = new MemoryStream();

        return context;
    }

    private static async Task<Dictionary<string, string[]>> InvokeCollectionEndpointAsync(
        Endpoint endpoint, IServiceProvider services, byte[] payload)
    {
        var context = CreateCollectionHttpContext(services, payload);
        using var requestBody = context.Request.Body;
        using var responseBody = context.Response.Body;
        await endpoint.RequestDelegate!(context);
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        responseBody.Position = 0;
        using var document = await JsonDocument.ParseAsync(responseBody);

        return document.RootElement.GetProperty("errors").Deserialize<Dictionary<string, string[]>>()!;
    }

    private enum CollectionErrorKind { Memberless, Membered, Constant }

    private sealed class CollectionValidationState
    {
        public CollectionErrorKind Kind { get; init; }
        public int ErrorsPerItem { get; init; } = 2;
        public bool RepeatMessages { get; init; }
        public bool ObserveCallbacks { get; init; }
        public bool MeasureAllocations { get; init; }
        public int ValidatedItems { get; set; }
        public int ProducedResults { get; set; }
        public int HandlerCalls { get; set; }
        public long ValidationAllocatedBytes { get; set; }
        public ValidateContext Context { get; set; }
        public Dictionary<string, string[]> PublishedErrors { get; set; }
        public List<(ValidationErrorContext Error, string CurrentPath)> Reports { get; } = [];
    }

    private sealed class CollectionItem : IValidatableObject
    {
        public int Id { get; set; }

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            var state = (CollectionValidationState)validationContext.GetService(typeof(CollectionValidationState))!;
            state.ValidatedItems++;
            for (var i = 0; i < state.ErrorsPerItem; i++)
            {
                var message = state.Kind == CollectionErrorKind.Constant ? "constant error" : $"error {Id}:{i}";
                for (var repeat = 0; repeat < (state.RepeatMessages && i == 0 ? 2 : 1); repeat++)
                {
                    state.ProducedResults++;
                    yield return new ValidationResult(message, state.Kind == CollectionErrorKind.Membered ? [nameof(Id)] : []);
                }
            }
        }
    }

    private sealed class CollectionEnvelope
    {
        public List<CollectionGroup> Groups { get; set; } = [];
    }

    private sealed class CollectionGroup
    {
        public List<CollectionItem> Items { get; set; } = [];
    }

    private sealed class CollectionValidationResolver(CollectionValidationState state) : IValidatableInfoResolver
    {
        private readonly Dictionary<Type, IValidatableInfo> _types = new()
        {
            [typeof(CollectionItem)] = new CollectionTypeInfo(typeof(CollectionItem), []),
            [typeof(CollectionEnvelope)] = new CollectionTypeInfo(typeof(CollectionEnvelope),
                [new CollectionPropertyInfo(typeof(CollectionEnvelope), typeof(List<CollectionGroup>), nameof(CollectionEnvelope.Groups))]),
            [typeof(CollectionGroup)] = new CollectionTypeInfo(typeof(CollectionGroup),
                [new CollectionPropertyInfo(typeof(CollectionGroup), typeof(List<CollectionItem>), nameof(CollectionGroup.Items))])
        };

        public bool TryGetValidatableTypeInfo(Type type, out IValidatableInfo validatableInfo)
            => _types.TryGetValue(type, out validatableInfo);

        public bool TryGetValidatableParameterInfo(ParameterInfo parameterInfo, out IValidatableInfo validatableInfo)
        {
            if (parameterInfo.ParameterType == typeof(CollectionItem[]) || parameterInfo.ParameterType == typeof(CollectionEnvelope))
            {
                validatableInfo = new CollectionParameterInfo(parameterInfo, state);
                return true;
            }

            validatableInfo = null;
            return false;
        }
    }

    private sealed class CollectionTypeInfo(Type type, ValidatablePropertyInfo[] members) : ValidatableTypeInfo(type, members)
    {
        protected override ValidationAttribute[] GetValidationAttributes() => [];
    }

    private sealed class CollectionPropertyInfo(Type declaringType, Type propertyType, string name)
        : ValidatablePropertyInfo(declaringType, propertyType, name, name)
    {
        protected override ValidationAttribute[] GetValidationAttributes() => [];
    }

    private sealed class CollectionParameterInfo(ParameterInfo parameter, CollectionValidationState state)
        : ValidatableParameterInfo(parameter.ParameterType, parameter.Name!, parameter.Name!)
    {
        protected override ValidationAttribute[] GetValidationAttributes() => [];

        public override Task ValidateAsync(object value, ValidateContext context, CancellationToken cancellationToken)
        {
            state.Context = context;
            if (state.ObserveCallbacks)
            {
                state.PublishedErrors = null;
                state.Reports.Clear();
                context.OnValidationError += error =>
                {
                    var errors = context.ValidationErrors!;
                    state.PublishedErrors ??= errors;
                    Assert.Same(state.PublishedErrors, errors);
                    Assert.Contains(Assert.Single(error.Errors), errors[error.Path]);
                    state.Reports.Add((error, context.CurrentValidationPath));
                };
            }

            // Exclude JSON binding and response serialization from aggregation measurements.
            var before = state.MeasureAllocations ? GC.GetAllocatedBytesForCurrentThread() : 0;
            var validation = base.ValidateAsync(value, context, cancellationToken);
            if (state.MeasureAllocations)
            {
                Assert.True(validation.IsCompletedSuccessfully);
                state.ValidationAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            }

            return validation;
        }
    }

    private sealed class CollectionRequestBodyDetectionFeature : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }

    private class DefaultEndpointRouteBuilder(IApplicationBuilder applicationBuilder) : IEndpointRouteBuilder
    {
        private IApplicationBuilder ApplicationBuilder { get; } = applicationBuilder ?? throw new ArgumentNullException(nameof(applicationBuilder));
        public IApplicationBuilder CreateApplicationBuilder() => ApplicationBuilder.New();
        public ICollection<EndpointDataSource> DataSources { get; } = [];
        public IServiceProvider ServiceProvider => ApplicationBuilder.ApplicationServices;
    }
}
