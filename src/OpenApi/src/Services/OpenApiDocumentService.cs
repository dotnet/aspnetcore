// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.Pipelines;
using System.Linq;
using System.Net.Http;
using System.Net.ServerSentEvents;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Microsoft.AspNetCore.OpenApi;

internal sealed class OpenApiDocumentService(
    [ServiceKey] string documentName,
    IApiDescriptionGroupCollectionProvider apiDescriptionGroupCollectionProvider,
    IHostEnvironment hostEnvironment,
    IOptionsMonitor<OpenApiOptions> optionsMonitor,
    IServiceProvider serviceProvider,
    IServer? server = null) : IOpenApiDocumentProvider
{
    private readonly OpenApiOptions _options = optionsMonitor.Get(documentName);
    private readonly OpenApiSchemaService _componentService = serviceProvider.GetRequiredKeyedService<OpenApiSchemaService>(documentName);

    /// <summary>
    /// Cache of <see cref="OpenApiOperationTransformerContext"/> instances keyed by the
    /// `ApiDescription.ActionDescriptor.Id` of the associated operation. ActionDescriptor IDs
    /// are unique within the lifetime of an application and serve as helpful associators between
    /// operations, API descriptions, and their respective transformer contexts.
    /// </summary>
    private readonly ConcurrentDictionary<string, OpenApiOperationTransformerContext> _operationTransformerContextCache = new();
    private static readonly ApiResponseType _defaultApiResponseType = new() { StatusCode = StatusCodes.Status200OK };
    private static readonly IComparer<OpenApiTag> _openApiTagComparer = Comparer<OpenApiTag>.Create(
        static (left, right) => StringComparer.Ordinal.Compare(left.Name, right.Name));

    private static readonly FrozenSet<string> _disallowedHeaderParameters = new[] { HeaderNames.Accept, HeaderNames.Authorization, HeaderNames.ContentType }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    internal bool TryGetCachedOperationTransformerContext(string descriptionId, [NotNullWhen(true)] out OpenApiOperationTransformerContext? context)
        => _operationTransformerContextCache.TryGetValue(descriptionId, out context);

    public async Task<OpenApiDocument> GetOpenApiDocumentAsync(IServiceProvider scopedServiceProvider, HttpRequest? httpRequest = null, CancellationToken cancellationToken = default)
    {
        // Schema and operation transformers are scoped per-request and can be
        // pre-allocated to hold the same number of transformers as the associated
        // options object.
        var schemaTransformers = _options.SchemaTransformers.Count > 0
            ? new IOpenApiSchemaTransformer[_options.SchemaTransformers.Count]
            : [];
        var operationTransformers = _options.OperationTransformers.Count > 0 ?
            new IOpenApiOperationTransformer[_options.OperationTransformers.Count]
            : [];
        InitializeTransformers(scopedServiceProvider, schemaTransformers, operationTransformers);
        var document = new OpenApiDocument
        {
            Info = GetOpenApiInfo(),
            Servers = GetOpenApiServers(httpRequest)
        };
        document.Paths = await GetOpenApiPathsAsync(document, scopedServiceProvider, operationTransformers, schemaTransformers, cancellationToken);
        try
        {
            await ApplyTransformersAsync(document, scopedServiceProvider, schemaTransformers, cancellationToken);
        }

        finally
        {
            await FinalizeTransformers(schemaTransformers, operationTransformers);
        }
        // Call register components to support
        // resolution of references in the document.
        document.Workspace ??= new();
        document.Workspace.RegisterComponents(document);
        if (document.Components?.Schemas is not null)
        {
            // Sort schemas by key name for better readability and consistency
            // This works around an API change in OpenAPI.NET
            document.Components.Schemas = new Dictionary<string, IOpenApiSchema>(
                document.Components.Schemas.OrderBy(kvp => kvp.Key),
                StringComparer.Ordinal);
        }
        return document;
    }

    private async Task ApplyTransformersAsync(OpenApiDocument document, IServiceProvider scopedServiceProvider, IOpenApiSchemaTransformer[] schemaTransformers, CancellationToken cancellationToken)
    {
        var documentTransformerContext = new OpenApiDocumentTransformerContext
        {
            DocumentName = documentName,
            ApplicationServices = scopedServiceProvider,
            DescriptionGroups = apiDescriptionGroupCollectionProvider.ApiDescriptionGroups.Items,
            Document = document,
            SchemaTransformers = schemaTransformers
        };
        // Use index-based for loop to avoid allocating an enumerator with a foreach.
        for (var i = 0; i < _options.DocumentTransformers.Count; i++)
        {
            var transformer = _options.DocumentTransformers[i];
            await transformer.TransformAsync(document, documentTransformerContext, cancellationToken);
        }
    }

    internal void InitializeTransformers(IServiceProvider scopedServiceProvider, IOpenApiSchemaTransformer[] schemaTransformers, IOpenApiOperationTransformer[] operationTransformers)
    {
        for (var i = 0; i < _options.SchemaTransformers.Count; i++)
        {
            var schemaTransformer = _options.SchemaTransformers[i];
            if (schemaTransformer is TypeBasedOpenApiSchemaTransformer typeBasedTransformer)
            {
                schemaTransformers[i] = typeBasedTransformer.InitializeTransformer(scopedServiceProvider);
            }
            else
            {
                schemaTransformers[i] = schemaTransformer;
            }
        }

        for (var i = 0; i < _options.OperationTransformers.Count; i++)
        {
            var operationTransformer = _options.OperationTransformers[i];
            if (operationTransformer is TypeBasedOpenApiOperationTransformer typeBasedTransformer)
            {
                operationTransformers[i] = typeBasedTransformer.InitializeTransformer(scopedServiceProvider);
            }
            else
            {
                operationTransformers[i] = operationTransformer;
            }
        }
    }

    internal static async Task FinalizeTransformers(IOpenApiSchemaTransformer[] schemaTransformers, IOpenApiOperationTransformer[] operationTransformers)
    {
        for (var i = 0; i < schemaTransformers.Length; i++)
        {
            await schemaTransformers[i].FinalizeTransformer();
        }
        for (var i = 0; i < operationTransformers.Length; i++)
        {
            await operationTransformers[i].FinalizeTransformer();
        }
    }

    internal async Task ForEachOperationAsync(
        OpenApiDocument document,
        Func<OpenApiOperation, OpenApiOperationTransformerContext, CancellationToken, Task> callback,
        CancellationToken cancellationToken)
    {
        foreach (var pathItem in document.Paths.Values)
        {
            if (pathItem.Operations is null)
            {
                continue;
            }

            foreach (var operation in pathItem.Operations.Values)
            {
                if (operation.Metadata is { } annotations &&
                    annotations.TryGetValue(OpenApiConstants.DescriptionId, out var descriptionId) &&
                    descriptionId is string descriptionIdString &&
                    TryGetCachedOperationTransformerContext(descriptionIdString, out var operationContext))
                {
                    await callback(operation, operationContext, cancellationToken);
                }
                else
                {
                    // If the cached operation transformer context was not found, throw an exception.
                    // This can occur if the `x-aspnetcore-id` extension attribute was removed by the
                    // user in another operation transformer or if the lookup for operation transformer
                    // context resulted in a cache miss. As an alternative here, we could just to implement
                    // the "slow-path" and look up the ApiDescription associated with the OpenApiOperation
                    // using the HttpMethod and given path, but we'll avoid this for now.
                    throw new InvalidOperationException("Cached operation transformer context not found. Please ensure that the operation contains the `x-aspnetcore-id` extension attribute.");
                }
            }
        }
    }

    // Note: Internal for testing.
    internal OpenApiInfo GetOpenApiInfo()
    {
        return new OpenApiInfo
        {
            Title = $"{hostEnvironment.ApplicationName} | {documentName}",
            Version = OpenApiConstants.DefaultOpenApiVersion
        };
    }

    // Resolve server URL from the request to handle reverse proxies.
    // If there is active request object, assume a development environment and use the server addresses.
    internal List<OpenApiServer> GetOpenApiServers(HttpRequest? httpRequest = null)
    {
        if (httpRequest is not null)
        {
            var serverUrl = UriHelper.BuildAbsolute(httpRequest.Scheme, httpRequest.Host, httpRequest.PathBase);
            // Remove trailing slash when pathBase is empty to align with OpenAPI specification.
            // Keep the trailing slash if pathBase explicitly contains "/" to preserve intentional path structure.
            if (serverUrl.EndsWith('/') && !httpRequest.PathBase.HasValue)
            {
                serverUrl = serverUrl.TrimEnd('/');
            }
            return [new OpenApiServer { Url = serverUrl }];
        }
        else
        {
            return GetDevelopmentOpenApiServers();
        }
    }
    private List<OpenApiServer> GetDevelopmentOpenApiServers()
    {
        if (hostEnvironment.IsDevelopment() &&
            server?.Features.Get<IServerAddressesFeature>()?.Addresses is { Count: > 0 } addresses)
        {
            return [.. addresses.Select(address => new OpenApiServer { Url = address })];
        }
        return [];
    }

    /// <summary>
    /// Gets the OpenApiPaths for the document based on the ApiDescriptions.
    /// </summary>
    /// <remarks>
    /// At this point in the construction of the OpenAPI document, we run
    /// each API description through the `ShouldInclude` delegate defined in
    /// the object to support filtering each
    /// description instance into its appropriate document.
    /// </remarks>
    private async Task<OpenApiPaths> GetOpenApiPathsAsync(
        OpenApiDocument document,
        IServiceProvider scopedServiceProvider,
        IOpenApiOperationTransformer[] operationTransformers,
        IOpenApiSchemaTransformer[] schemaTransformers,
        CancellationToken cancellationToken)
    {
        var descriptionsByPath = apiDescriptionGroupCollectionProvider.ApiDescriptionGroups.Items
            .SelectMany(group => group.Items)
            .Where(_options.ShouldInclude)
            .GroupBy(apiDescription => apiDescription.MapRelativePathToItemPath());
        var paths = new OpenApiPaths();
        foreach (var descriptions in descriptionsByPath)
        {
            Debug.Assert(descriptions.Key != null, "Relative path mapped to OpenApiPath key cannot be null.");
            var operations = await GetOperationsAsync(descriptions, document, scopedServiceProvider, operationTransformers, schemaTransformers, cancellationToken);
            if (operations.Count > 0)
            {
                paths.Add(descriptions.Key, new OpenApiPathItem { Operations = operations });
            }
        }

        return paths;
    }

    private async Task<Dictionary<HttpMethod, OpenApiOperation>> GetOperationsAsync(
        IGrouping<string?, ApiDescription> descriptions,
        OpenApiDocument document,
        IServiceProvider scopedServiceProvider,
        IOpenApiOperationTransformer[] operationTransformers,
        IOpenApiSchemaTransformer[] schemaTransformers,
        CancellationToken cancellationToken)
    {
        var operations = new Dictionary<HttpMethod, OpenApiOperation>();
        foreach (var description in descriptions)
        {
            var operation = await GetOperationAsync(description, document, scopedServiceProvider, schemaTransformers, cancellationToken);
            operation.Metadata ??= new Dictionary<string, object>();
            operation.Metadata.Add(OpenApiConstants.DescriptionId, description.ActionDescriptor.Id);

            var operationContext = new OpenApiOperationTransformerContext
            {
                DocumentName = documentName,
                Description = description,
                ApplicationServices = scopedServiceProvider,
                Document = document,
                SchemaTransformers = schemaTransformers
            };

            _operationTransformerContextCache.TryAdd(description.ActionDescriptor.Id, operationContext);

            if (description.GetHttpMethod() is not { } method)
            {
                // Skip descriptions with a missing or invalid HTTP method.
                continue;
            }

            operations[method] = operation;

            // Use index-based for loop to avoid allocating an enumerator with a foreach.
            for (var i = 0; i < operationTransformers.Length; i++)
            {
                var transformer = operationTransformers[i];
                await transformer.TransformAsync(operation, operationContext, cancellationToken);
            }

            // Apply any endpoint-specific operation transformers registered via
            // the AddOpenApiOperationTransformer extension method.
            var endpointOperationTransformers = description.ActionDescriptor.EndpointMetadata
                .OfType<DelegateOpenApiOperationTransformer>();
            foreach (var endpointOperationTransformer in endpointOperationTransformers)
            {
                await endpointOperationTransformer.TransformAsync(operation, operationContext, cancellationToken);
            }
        }
        return operations;
    }

    private async Task<OpenApiOperation> GetOperationAsync(
        ApiDescription description,
        OpenApiDocument document,
        IServiceProvider scopedServiceProvider,
        IOpenApiSchemaTransformer[] schemaTransformers,
        CancellationToken cancellationToken)
    {
        var tags = GetTags(description, document);
        var operation = new OpenApiOperation
        {
            OperationId = GetOperationId(description),
            Summary = GetSummary(description),
            Description = GetDescription(description),
            Responses = await GetResponsesAsync(document, description, scopedServiceProvider, schemaTransformers, cancellationToken),
            Parameters = await GetParametersAsync(document, description, scopedServiceProvider, schemaTransformers, cancellationToken),
            RequestBody = await GetRequestBodyAsync(document, description, scopedServiceProvider, schemaTransformers, cancellationToken),
            Tags = tags,
            Deprecated = description.ActionDescriptor.EndpointMetadata.OfType<ObsoleteAttribute>().Any(),
        };
        return operation;
    }

    private static string? GetSummary(ApiDescription description)
        => description.ActionDescriptor.EndpointMetadata.OfType<IEndpointSummaryMetadata>().LastOrDefault()?.Summary;

    private static string? GetDescription(ApiDescription description)
        => description.ActionDescriptor.EndpointMetadata.OfType<IEndpointDescriptionMetadata>().LastOrDefault()?.Description;

    private static string? GetOperationId(ApiDescription description)
        => description.ActionDescriptor.AttributeRouteInfo?.Name ??
            description.ActionDescriptor.EndpointMetadata.OfType<IEndpointNameMetadata>().LastOrDefault()?.EndpointName;

    private static HashSet<OpenApiTagReference> GetTags(ApiDescription description, OpenApiDocument document)
    {
        var actionDescriptor = description.ActionDescriptor;
        document.Tags ??= new SortedSet<OpenApiTag>(_openApiTagComparer);
        if (actionDescriptor.EndpointMetadata?.OfType<ITagsMetadata>().LastOrDefault() is { } tagsMetadata)
        {
            HashSet<OpenApiTagReference> tags = [];
            foreach (var tag in tagsMetadata.Tags)
            {
                document.Tags.Add(new OpenApiTag { Name = tag });
                tags.Add(new OpenApiTagReference(tag, document));
            }
            return tags;
        }
        // If no tags are specified, use the controller name as the tag. This effectively
        // allows us to group endpoints by the "resource" concept (e.g. users, todos, etc.)
        var controllerName = description.ActionDescriptor.RouteValues["controller"];
        document.Tags.Add(new OpenApiTag { Name = controllerName });
        return controllerName is not null ? [new(controllerName, document)] : [];
    }

    private async Task<OpenApiResponses> GetResponsesAsync(
        OpenApiDocument document,
        ApiDescription description,
        IServiceProvider scopedServiceProvider,
        IOpenApiSchemaTransformer[] schemaTransformers,
        CancellationToken cancellationToken)
    {
        // OpenAPI requires that each operation have a response, usually a successful one.
        // if there are no response types defined, we assume a successful 200 OK response
        // with no content by default.
        if (description.SupportedResponseTypes.Count == 0)
        {
            return new OpenApiResponses
            {
                ["200"] = await GetResponseAsync(document, description, StatusCodes.Status200OK, [_defaultApiResponseType], scopedServiceProvider, schemaTransformers, cancellationToken)
            };
        }

        // Group response types by their response key so that multiple ApiResponseType entries
        // sharing the same status code are merged into a single OpenApiResponse. This supports
        // scenarios where different Produces attributes specify different content-types or
        // different CLR types for the same HTTP status code.
        var responses = new OpenApiResponses();
        var groupedResponseTypes = description.SupportedResponseTypes
            .GroupBy(r => r.IsDefaultResponse
                ? OpenApiConstants.DefaultOpenApiResponseKey
                : r.StatusCode.ToString(CultureInfo.InvariantCulture));

        foreach (var group in groupedResponseTypes)
        {
            var statusCode = group.First().StatusCode;
            responses[group.Key] = await GetResponseAsync(document, description, statusCode, group.ToList(), scopedServiceProvider, schemaTransformers, cancellationToken);
        }

        return responses;
    }

    private async Task<OpenApiResponse> GetResponseAsync(
        OpenApiDocument document,
        ApiDescription apiDescription,
        int statusCode,
        IReadOnlyList<ApiResponseType> apiResponseTypes,
        IServiceProvider scopedServiceProvider,
        IOpenApiSchemaTransformer[] schemaTransformers,
        CancellationToken cancellationToken)
    {
        var description = apiResponseTypes.Select(r => r.Description).FirstOrDefault(d => d is not null);
        var response = new OpenApiResponse
        {
            Description = description ?? ReasonPhrases.GetReasonPhrase(statusCode),
            Content = new Dictionary<string, IOpenApiMediaType>()
        };

        // Collect schemas per content-type across all ApiResponseType entries in this group.
        // When multiple entries contribute different schemas for the same content-type, they
        // will be merged into an anyOf composite schema.
        var schemasByContentType = new Dictionary<string, OpenApiResponseContentSchemas>();

        foreach (var apiResponseType in apiResponseTypes)
        {
            // ApiResponseFormats aggregates information about the supported response content types
            // from different types of Produces metadata. This is handled by ApiExplorer so looking
            // up values in ApiResponseFormats should provide us a complete set of the information
            // encoded in Produces metadata added via attributes or extension methods.
            var apiResponseFormatContentTypes = apiResponseType.ApiResponseFormats
                .Select(responseFormat => responseFormat.MediaType);
            foreach (var contentType in apiResponseFormatContentTypes)
            {
                IOpenApiSchema? schema = null;
                var useItemSchema = false;
                if (apiResponseType.Type is { } responseType)
                {
                    if (IsServerSentEventsResponse(contentType, responseType, out var eventDataType))
                    {
                        var dataSchema = await _componentService.GetOrCreateSchemaAsync(document, eventDataType, scopedServiceProvider, schemaTransformers, null, cancellationToken);
                        schema = CreateServerSentEventsItemSchema(document, dataSchema);
                        useItemSchema = true;
                    }
                    else
                    {
                        schema = await _componentService.GetOrCreateSchemaAsync(document, responseType, scopedServiceProvider, schemaTransformers, null, cancellationToken);
                        schema = apiResponseType.ShouldApplyNullableResponseSchema(apiDescription)
                            ? schema.CreateOneOfNullableWrapper()
                            : schema;
                    }
                }

                schema ??= new OpenApiSchema();

                if (!schemasByContentType.TryGetValue(contentType, out var contentTypeSchemas))
                {
                    contentTypeSchemas = new OpenApiResponseContentSchemas();
                    schemasByContentType[contentType] = contentTypeSchemas;
                }

                contentTypeSchemas.AddSchema(schema, useItemSchema);
            }
        }

        foreach (var (contentType, contentTypeSchemas) in schemasByContentType)
        {
            var schemas = contentTypeSchemas.Schemas;
            IOpenApiSchema finalSchema = schemas.Count == 1
                ? schemas[0]
                : new OpenApiSchema { AnyOf = [.. schemas] };
            response.Content[contentType] = contentTypeSchemas.UseItemSchema
                ? new OpenApiMediaType { ItemSchema = finalSchema }
                : new OpenApiMediaType { Schema = finalSchema };
        }

        // MVC's `ProducesAttribute` doesn't implement the produces metadata that the ApiExplorer
        // looks for when generating ApiResponseFormats above so we need to pull the content
        // types defined there separately.
        var explicitContentTypes = apiDescription.ActionDescriptor.EndpointMetadata
            .OfType<ProducesAttribute>()
            .SelectMany(attr => attr.ContentTypes);
        foreach (var contentType in explicitContentTypes)
        {
            response.Content.TryAdd(contentType, new OpenApiMediaType());
        }

        return response;
    }

    private sealed class OpenApiResponseContentSchemas
    {
        private readonly List<IOpenApiSchema> _schemas = [];

        public IReadOnlyList<IOpenApiSchema> Schemas => _schemas;

        public bool UseItemSchema { get; private set; }

        public void AddSchema(IOpenApiSchema schema, bool useItemSchema)
        {
            _schemas.Add(schema);
            UseItemSchema |= useItemSchema;
        }
    }

    private static bool IsServerSentEventsResponse(string contentType, Type? responseType, [NotNullWhen(true)] out Type? eventDataType)
    {
        if (IsServerSentEventsContentType(contentType)
            && responseType is { IsConstructedGenericType: true }
            && responseType.GetGenericTypeDefinition() == typeof(SseItem<>))
        {
            eventDataType = responseType.GetGenericArguments()[0];
            return true;
        }

        eventDataType = null;
        return false;
    }

    private static OpenApiSchema CreateServerSentEventsItemSchema(OpenApiDocument document, IOpenApiSchema dataSchema)
        => new()
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string> { "data" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["data"] = dataSchema,
                ["event"] = CreateServerSentEventsEventSchema(document, dataSchema),
                ["id"] = new OpenApiSchema { Type = JsonSchemaType.String }
            }
        };

    private static OpenApiSchema CreateServerSentEventsEventSchema(OpenApiDocument document, IOpenApiSchema dataSchema)
    {
        var eventSchema = new OpenApiSchema { Type = JsonSchemaType.String };
        var eventDataSchema = ResolveSchemaReference(document, dataSchema);
        if (eventDataSchema.Discriminator?.Mapping is { Count: > 0 } mapping)
        {
            eventSchema.Enum = [.. mapping.Keys.Select(static eventName => JsonValue.Create(eventName)!)];
        }
        else if (eventDataSchema is OpenApiSchema { AnyOf.Count: > 0 } schema
            && schema.IsUnion())
        {
            eventSchema.Enum =
            [
                .. schema.AnyOf
                    .OfType<OpenApiSchemaReference>()
                    .Select(static schemaReference => JsonValue.Create(schemaReference.Reference.Id)!)
            ];
        }

        return eventSchema;
    }

    private static IOpenApiSchema ResolveSchemaReference(OpenApiDocument document, IOpenApiSchema schema)
        => schema is OpenApiSchemaReference { Reference.Id: { } schemaId }
            && document.Components?.Schemas?.TryGetValue(schemaId, out var targetSchema) is true
            ? targetSchema
            : schema;

    private static bool IsServerSentEventsContentType(string contentType)
        => MediaTypeHeaderValue.TryParse(contentType, out var mediaType)
            && mediaType.MediaType.Equals("text/event-stream", StringComparison.OrdinalIgnoreCase);

    private async Task<List<IOpenApiParameter>?> GetParametersAsync(
        OpenApiDocument document,
        ApiDescription description,
        IServiceProvider scopedServiceProvider,
        IOpenApiSchemaTransformer[] schemaTransformers,
        CancellationToken cancellationToken)
    {
        List<IOpenApiParameter>? parameters = null;
        foreach (var parameter in description.ParameterDescriptions)
        {
            if (ShouldIgnoreParameter(parameter))
            {
                continue;
            }

            var parameterSchema = await _componentService.GetOrCreateSchemaAsync(
                document,
                GetTargetType(description, parameter),
                scopedServiceProvider,
                schemaTransformers,
                parameter,
                cancellationToken: cancellationToken);

            if (parameter.ShouldApplyNullableArrayElementSchema())
            {
                parameterSchema.MakeArrayItemsNullable();
            }

            var openApiParameter = new OpenApiParameter
            {
                Name = parameter.Name,
                In = parameter.Source.Id switch
                {
                    "Query" => ParameterLocation.Query,
                    "Header" => ParameterLocation.Header,
                    "Path" => ParameterLocation.Path,
                    _ => ParameterLocation.Query
                },
                Required = IsRequired(parameter),
                Schema = parameterSchema,
                Description = GetParameterDescriptionFromAttribute(parameter)
            };

            parameters ??= [];
            parameters.Add(openApiParameter);
        }

        return parameters;

        static bool ShouldIgnoreParameter(ApiParameterDescription parameter)
        {
            if (parameter.IsRequestBodyParameter())
            {
                // Parameters that should be in the request body should not be
                // populated in the parameters list.
                return true;
            }
            else if (parameter.Source == BindingSource.Header && _disallowedHeaderParameters.Contains(parameter.Name))
            {
                // OpenAPI 3.0 states certain headers are "not allowed" to be defined as parameters.
                // See https://github.com/dotnet/aspnetcore/issues/57305 for more context.
                return true;
            }

            return false;
        }
    }

    private static bool IsRequired(ApiParameterDescription parameter)
    {
        var hasRequiredAttribute = parameter.ParameterDescriptor is IParameterInfoParameterDescriptor parameterInfoDescriptor &&
            parameterInfoDescriptor.ParameterInfo.GetCustomAttributes(inherit: true).Any(attr => attr is RequiredAttribute);
        // Per the OpenAPI specification, parameters that are sourced from the path
        // are always required, regardless of the requiredness status of the parameter.
        return parameter.Source == BindingSource.Path || parameter.IsRequired || hasRequiredAttribute;
    }

    private static bool IsRequiredFormProperty(ApiParameterDescription description, ModelMetadata? parameterMetadata,
        string? implicitPrefix, IList<IModelValidatorProvider> validatorProviders, out string? name)
    {
        name = ModelNames.CreatePropertyModelName(implicitPrefix, description.Name);
        if (parameterMetadata is null)
        {
            return false;
        }
        var metadata = description.ModelMetadata;
        var parameter = description.ParameterDescriptor;
        // ApiExplorer flattens nested properties, but their binding and validation requirements
        // can depend on whether the containing model is created. Only promote direct properties.
        // Compare binding names as well as types to handle recursive models and explicit prefixes.
        var propertyName = ModelNames.CreatePropertyModelName(parameter.BindingInfo?.BinderModelName,
            string.IsNullOrEmpty(metadata.BinderModelName) ? metadata.PropertyName : metadata.BinderModelName);
        if (metadata.ContainerType != parameter.ParameterType || description.Name != propertyName)
        {
            return false;
        }

        var containerMetadata = metadata.ContainerMetadata;
        // ApiExplorer describes record properties, but MVC binds and validates their matching
        // constructor parameters. In particular, inferred [Required] respects parameter defaults.
        metadata = GetEffectiveFormMetadata(metadata);

        if (metadata.BindingSource is { } source &&
            !source.CanAcceptDataFrom(BindingSource.Form) && !source.CanAcceptDataFrom(BindingSource.FormFile))
        {
            if (source == BindingSource.Custom)
            {
                return false;
            }
            // A null name excludes a non-form constructor parameter from the flattened schema.
            name = null;
            return false;
        }

        name = ModelNames.CreatePropertyModelName(parameter.BindingInfo?.BinderModelName ?? implicitPrefix,
            metadata.BinderModelName ?? metadata.Name);

        // Only promote requirements for fields MVC can bind. Validation of an unbindable
        // property's initialized value does not imply that a client must supply that field.
        var canBind = parameterMetadata.IsBindingAllowed && metadata.IsBindingAllowed &&
            parameter.BindingInfo?.RequestPredicate is null &&
            parameterMetadata.BinderType is null && parameter.BindingInfo?.BinderType is null && metadata.BinderType is null &&
            metadata.ModelType != typeof(IFormCollection) &&
            containerMetadata?.PropertyFilterProvider?.PropertyFilter(metadata) != false &&
            parameter.BindingInfo?.PropertyFilterProvider?.PropertyFilter(metadata) != false &&
            // Constructor parameters are not subject to the property's read-only restriction.
            // MVC can update read-only mutable references, but not values, strings, or arrays.
            (metadata.MetadataKind != ModelMetadataKind.Property ||
                !metadata.IsReadOnly || (!metadata.ModelType.IsValueType &&
                    metadata.ModelType != typeof(string) && !metadata.ModelType.IsArray));
        if (!canBind)
        {
            return false;
        }

        // [Required] validates the resulting value, not whether it was supplied. A non-nullable
        // value type already has a valid default; [BindRequired] still requires binding it.
        var bindingRequired = metadata.IsBindingRequired;

        // Unlike property initializers, constructor defaults are exposed by binding metadata.
        var constructorParameter = metadata.MetadataKind == ModelMetadataKind.Parameter &&
            containerMetadata is DefaultModelMetadata defaultMetadata
                ? defaultMetadata.BindingMetadata.BoundConstructor?.GetParameters().FirstOrDefault(
                    candidate => candidate.Name == metadata.ParameterName && candidate.ParameterType == metadata.ModelType)
                : null;

        // Project [Required] as a schema convention: metadata cannot tell whether an initializer
        // supplies a valid value when the field is omitted.
        // Validation filters can depend on the bound model and its parent. Without those values,
        // a validation requirement is conditional, even if RequiredAttribute is in the metadata.
        if (bindingRequired)
        {
            return true;
        }

        var validatorContext = new ModelValidatorProviderContext(metadata,
            metadata.ValidatorMetadata.Select(item => new ValidatorItem(item)).ToList());
        foreach (var validatorProvider in validatorProviders)
        {
            validatorProvider.CreateValidators(validatorContext);
        }

        return parameterMetadata.ValidateChildren && containerMetadata?.ValidateChildren != false &&
            metadata.PropertyValidationFilter is null &&
            metadata.IsReferenceOrNullableType && validatorContext.Results.Any(
                item => item.Validator is not null &&
                    item.Validator.GetType().Assembly == typeof(MvcDataAnnotationsLocalizationOptions).Assembly &&
                    item.ValidatorMetadata is RequiredAttribute attribute &&
                    attribute.GetType() == typeof(RequiredAttribute) &&
                    (constructorParameter is not { HasDefaultValue: true } || !attribute.IsValid(constructorParameter.DefaultValue)));
    }

    private static ModelMetadata GetEffectiveFormMetadata(ModelMetadata metadata)
        => metadata.ContainerMetadata?.BoundConstructor?.BoundConstructorParameters?.FirstOrDefault(
            candidate => candidate.ParameterName == metadata.PropertyName && candidate.ModelType == metadata.ModelType) ?? metadata;

    private static string? GetFormPrefixEvidenceName(ApiParameterDescription description)
    {
        var metadata = GetEffectiveFormMetadata(description.ModelMetadata);
        var source = metadata.BindingSource ?? description.Source;
        if (!source.CanAcceptDataFrom(BindingSource.Form) || metadata.BinderType is not null)
        {
            return null;
        }

        var propertyMetadata = description.ModelMetadata;
        var parameter = description.ParameterDescriptor;
        var propertyName = ModelNames.CreatePropertyModelName(parameter.BindingInfo?.BinderModelName,
            string.IsNullOrEmpty(propertyMetadata.BinderModelName) ? propertyMetadata.PropertyName : propertyMetadata.BinderModelName);
        if (propertyMetadata.ContainerType != parameter.ParameterType || description.Name != propertyName)
        {
            return description.Name;
        }

        return ModelNames.CreatePropertyModelName(parameter.BindingInfo?.BinderModelName,
            metadata.BinderModelName ?? metadata.Name);
    }

    // Apply [Description] attributes on the parameter to the top-level OpenApiParameter object and not the schema.
    private static string? GetParameterDescriptionFromAttribute(ApiParameterDescription parameter)
    {
        if (parameter.ParameterDescriptor is IParameterInfoParameterDescriptor { ParameterInfo: { } parameterInfo } &&
            parameterInfo.GetCustomAttributes<DescriptionAttribute>().LastOrDefault() is { } parameterDescription)
        {
            return parameterDescription.Description;
        }

        if (parameter.ModelMetadata is Mvc.ModelBinding.Metadata.DefaultModelMetadata { Attributes.PropertyAttributes.Count: > 0 } metadata &&
            metadata.Attributes.PropertyAttributes.OfType<DescriptionAttribute>().LastOrDefault() is { } propertyDescription)
        {
            return propertyDescription.Description;
        }

        return null;
    }

    private static void ApplyDescriptionToSchema(IOpenApiSchema schema, string description)
    {
        if (schema is OpenApiSchema actualSchema)
        {
            if (actualSchema.IsComponentizedSchema())
            {
                actualSchema.Metadata ??= new Dictionary<string, object>();
                actualSchema.Metadata[OpenApiConstants.RefDescriptionAnnotation] = description;
            }
            else
            {
                actualSchema.Description = description;
            }
        }
        else if (schema is OpenApiSchemaReference schemaReference)
        {
            schemaReference.Description = description;
        }
    }

    private async Task<OpenApiRequestBody?> GetRequestBodyAsync(OpenApiDocument document, ApiDescription description, IServiceProvider scopedServiceProvider, IOpenApiSchemaTransformer[] schemaTransformers, CancellationToken cancellationToken)
    {
        // Only one parameter can be bound from the body in each request.
        if (description.TryGetBodyParameter(out var bodyParameter))
        {
            return await GetJsonRequestBody(document, description.SupportedRequestFormats, bodyParameter, scopedServiceProvider, schemaTransformers, cancellationToken);
        }
        // If there are no body parameters, check for form parameters.
        // Note: Form parameters and body parameters cannot exist simultaneously
        // in the same endpoint.
        if (description.TryGetFormParameters(out var formParameters))
        {
            var endpointMetadata = description.ActionDescriptor.EndpointMetadata;
            return await GetFormRequestBody(document, description.SupportedRequestFormats, formParameters, endpointMetadata, scopedServiceProvider, schemaTransformers, cancellationToken,
                controllerAction: description.ActionDescriptor as ControllerActionDescriptor);
        }
        return null;
    }

    private async Task<OpenApiRequestBody> GetFormRequestBody(
        OpenApiDocument document,
        IList<ApiRequestFormat> supportedRequestFormats,
        IEnumerable<ApiParameterDescription> formParameters,
        IList<object> endpointMetadata,
        IServiceProvider scopedServiceProvider,
        IOpenApiSchemaTransformer[] schemaTransformers,
        CancellationToken cancellationToken,
        ControllerActionDescriptor? controllerAction)
    {
        if (supportedRequestFormats.Count == 0)
        {
            // Assume "application/x-www-form-urlencoded" as the default media type
            // to match the default assumed in IFormFeature.
            supportedRequestFormats = [new ApiRequestFormat { MediaType = "application/x-www-form-urlencoded" }];
        }

        var requestBody = new OpenApiRequestBody
        {
            // Form bodies are always required because the framework doesn't support
            // serializing a form collection from an empty body. Instead, requiredness
            // must be set on a per-parameter basis. See below.
            Required = true,
            Content = new Dictionary<string, IOpenApiMediaType>()
        };

        var schema = new OpenApiSchema { Type = JsonSchemaType.Object, Properties = new Dictionary<string, IOpenApiSchema>() };
        IOpenApiSchema? complexTypeSchema = null;
        // Group form parameters by their name because MVC explodes form parameters that are bound from the
        // same model instance into separate ApiParameterDescriptions in ApiExplorer, while minimal APIs does not.
        //
        // public record Todo(int Id, string Title, bool Completed, DateTime CreatedAt)
        // public void PostMvc([FromForm] Todo person) { }
        // app.MapGet("/form-todo", ([FromForm] Todo todo) => Results.Ok(todo));
        //
        // In the example above, MVC's ApiExplorer will bind four separate arguments to the Todo model while minimal APIs will
        // bind a single Todo model instance to the todo parameter. Grouping by name allows us to handle both cases.
        var groupedFormParameters = formParameters.GroupBy(parameter => parameter.ParameterDescriptor.Name);
        // If there is only one real parameter derived from the form body, then set it directly in the schema.
        var hasMultipleFormParameters = groupedFormParameters.Count() > 1;
        foreach (var parameter in groupedFormParameters)
        {
            // ContainerType is not null when the parameter has been exploded into separate API
            // parameters by ApiExplorer as in the MVC model.
            if (parameter.All(parameter => parameter.ModelMetadata.ContainerType is null))
            {
                var description = parameter.Single();
                var parameterSchema = await _componentService.GetOrCreateSchemaAsync(document, description.Type, scopedServiceProvider, schemaTransformers, description, cancellationToken: cancellationToken);

                if (GetParameterDescriptionFromAttribute(description) is { } parameterDescription)
                {
                    ApplyDescriptionToSchema(parameterSchema, parameterDescription);
                }

                // Form files are keyed by their parameter name so we must capture the parameter name
                // as a property in the schema.
                if (description.Type == typeof(IFormFile) || description.Type == typeof(IFormFileCollection))
                {
                    if (IsRequired(description))
                    {
                        schema.Required ??= new HashSet<string>();
                        schema.Required.Add(description.Name);
                    }
                    if (hasMultipleFormParameters)
                    {
                        schema.AllOf ??= [];
                        schema.AllOf.Add(new OpenApiSchema
                        {
                            Type = JsonSchemaType.Object,
                            Properties = new Dictionary<string, IOpenApiSchema>
                            {
                                [description.Name] = parameterSchema
                            }
                        });
                    }
                    else
                    {
                        schema.Properties ??= new Dictionary<string, IOpenApiSchema>();
                        schema.Properties[description.Name] = parameterSchema;
                    }
                }
                else
                {
                    // Resolve complex type state from endpoint metadata when checking for
                    // minimal API types to use trim friendly code paths.
                    var isComplexType = endpointMetadata
                        .OfType<IParameterBindingMetadata>()
                        .SingleOrDefault(parameter => parameter.Name == description.Name)?
                        .HasTryParse == false;
                    if (hasMultipleFormParameters)
                    {
                        // Here and below: POCOs do not need to be need under their parameter name in the grouping.
                        // The form-binding implementation will capture them implicitly.
                        if (isComplexType)
                        {
                            schema.AllOf ??= [];
                            schema.AllOf.Add(parameterSchema);
                        }
                        else
                        {
                            if (IsRequired(description))
                            {
                                schema.Required ??= new HashSet<string>();
                                schema.Required.Add(description.Name);
                            }
                            schema.AllOf ??= [];
                            schema.AllOf.Add(new OpenApiSchema
                            {
                                Type = JsonSchemaType.Object,
                                Properties = new Dictionary<string, IOpenApiSchema>
                                {
                                    [description.Name] = parameterSchema
                                }
                            });
                        }
                    }
                    else
                    {
                        if (isComplexType)
                        {
                            complexTypeSchema = parameterSchema;
                        }
                        else
                        {
                            if (IsRequired(description))
                            {
                                schema.Required ??= new HashSet<string>();
                                schema.Required.Add(description.Name);
                            }
                            schema.Properties ??= new Dictionary<string, IOpenApiSchema>();
                            schema.Properties[description.Name] = parameterSchema;
                        }
                    }
                }
            }
            else
            {
                var parameterDescriptor = parameter.First().ParameterDescriptor;
                ModelMetadata? parameterMetadata = null;
                IList<IModelValidatorProvider> validatorProviders = [];
                string? implicitPrefix = null;
                if (controllerAction is not null)
                {
                    var modelMetadataProvider = scopedServiceProvider.GetRequiredService<IModelMetadataProvider>();
                    validatorProviders = scopedServiceProvider.GetRequiredService<IOptions<MvcOptions>>().Value.ModelValidatorProviders;
                    parameterMetadata = parameterDescriptor switch
                    {
                        IParameterInfoParameterDescriptor parameterInfoDescriptor when modelMetadataProvider is ModelMetadataProvider provider
                            => provider.GetMetadataForParameter(parameterInfoDescriptor.ParameterInfo),
                        IPropertyInfoParameterDescriptor propertyInfoDescriptor
                            => modelMetadataProvider.GetMetadataForProperty(controllerAction.ControllerTypeInfo.AsType(), propertyInfoDescriptor.PropertyInfo.Name),
                        _ => modelMetadataProvider.GetMetadataForType(parameterDescriptor.ParameterType)
                    };
                    // A matching form key makes MVC select the parameter name instead of its empty-prefix fallback.
                    if (parameterDescriptor.BindingInfo?.BinderModelName is null && parameterMetadata.BinderModelName is null &&
                        formParameters.Any(description => GetFormPrefixEvidenceName(description) is { } fieldName &&
                            (fieldName.Equals(parameterDescriptor.Name, StringComparison.OrdinalIgnoreCase) ||
                                fieldName.StartsWith(parameterDescriptor.Name + ".", StringComparison.OrdinalIgnoreCase) ||
                                fieldName.StartsWith(parameterDescriptor.Name + "[", StringComparison.OrdinalIgnoreCase))))
                    {
                        implicitPrefix = parameterDescriptor.Name;
                    }
                }
                if (hasMultipleFormParameters)
                {
                    var propertySchema = new OpenApiSchema { Type = JsonSchemaType.Object, Properties = new Dictionary<string, IOpenApiSchema>() };
                    foreach (var description in parameter)
                    {
                        var isRequired = IsRequiredFormProperty(description, parameterMetadata, implicitPrefix, validatorProviders, out var propertyName);
                        if (propertyName is null)
                        {
                            continue;
                        }
                        var propSchema = await _componentService.GetOrCreateSchemaAsync(document, description.Type, scopedServiceProvider, schemaTransformers, description, cancellationToken: cancellationToken);

                        // Apply description from [Description] attribute if present
                        if (GetParameterDescriptionFromAttribute(description) is { } parameterDescription)
                        {
                            ApplyDescriptionToSchema(propSchema, parameterDescription);
                        }

                        if (isRequired)
                        {
                            propertySchema.Required ??= new HashSet<string>();
                            propertySchema.Required.Add(propertyName);
                        }
                        propertySchema.Properties[propertyName] = propSchema;
                    }
                    schema.AllOf ??= [];
                    schema.AllOf.Add(propertySchema);
                }
                else
                {
                    foreach (var description in parameter)
                    {
                        var isRequired = IsRequiredFormProperty(description, parameterMetadata, implicitPrefix, validatorProviders, out var propertyName);
                        if (propertyName is null)
                        {
                            continue;
                        }
                        var propSchema = await _componentService.GetOrCreateSchemaAsync(document, description.Type, scopedServiceProvider, schemaTransformers, description, cancellationToken: cancellationToken);

                        // Apply description from [Description] attribute if present
                        if (GetParameterDescriptionFromAttribute(description) is { } parameterDescription)
                        {
                            ApplyDescriptionToSchema(propSchema, parameterDescription);
                        }

                        schema.Properties ??= new Dictionary<string, IOpenApiSchema>();
                        if (isRequired)
                        {
                            schema.Required ??= new HashSet<string>();
                            schema.Required.Add(propertyName);
                        }
                        schema.Properties[propertyName] = propSchema;
                    }
                }
            }
        }

        foreach (var requestFormat in supportedRequestFormats)
        {
            var contentType = requestFormat.MediaType;
            requestBody.Content[contentType] = new OpenApiMediaType
            {
                Schema = complexTypeSchema ?? schema
            };
        }

        return requestBody;
    }

    private async Task<OpenApiRequestBody> GetJsonRequestBody(
        OpenApiDocument document,
        IList<ApiRequestFormat> supportedRequestFormats,
        ApiParameterDescription bodyParameter,
        IServiceProvider scopedServiceProvider,
        IOpenApiSchemaTransformer[] schemaTransformers,
        CancellationToken cancellationToken)
    {
        if (supportedRequestFormats.Count == 0)
        {
            if (bodyParameter.Type == typeof(Stream) || bodyParameter.Type == typeof(PipeReader))
            {
                // Assume "application/octet-stream" as the default media type
                // for stream-based parameter types.
                supportedRequestFormats = [new ApiRequestFormat { MediaType = "application/octet-stream" }];
            }
            else if (bodyParameter.Type.IsJsonPatchDocument())
            {
                // Assume "application/json-patch+json" as the default media type
                // for JSON Patch documents.
                supportedRequestFormats = [new ApiRequestFormat { MediaType = "application/json-patch+json" }];
            }
            else
            {
                // Assume "application/json" as the default media type
                // for everything else.
                supportedRequestFormats = [new ApiRequestFormat { MediaType = "application/json" }];
            }
        }

        var requestBody = new OpenApiRequestBody
        {
            Required = IsRequired(bodyParameter),
            Content = new Dictionary<string, IOpenApiMediaType>(),
            Description = GetParameterDescriptionFromAttribute(bodyParameter)
        };

        foreach (var requestFormat in supportedRequestFormats)
        {
            var contentType = requestFormat.MediaType;
            var schema = await _componentService.GetOrCreateSchemaAsync(document, bodyParameter.Type, scopedServiceProvider, schemaTransformers, bodyParameter, cancellationToken: cancellationToken);
            schema = bodyParameter.ShouldApplyNullableRequestSchema()
                ? schema.CreateOneOfNullableWrapper()
                : schema;
            requestBody.Content[contentType] = new OpenApiMediaType { Schema = schema };
        }

        return requestBody;
    }

    /// <remarks>
    /// This method is used to determine the target type for a given parameter. The target type
    /// is the actual type that should be used to generate the schema for the parameter. This is
    /// necessary because MVC's ModelMetadata layer will set ApiParameterDescription.Type to string
    /// when the parameter is a parsable or convertible type. In this case, we want to use the actual
    /// model type to generate the schema instead of the string type.
    /// </remarks>
    /// <remarks>
    /// This method will also check if no target type was resolved from the <see cref="ApiParameterDescription"/>
    /// and default to a string schema. This will happen if we are dealing with an inert route parameter
    /// that does not define a specific parameter type in the route handler or in the response.
    /// </remarks>
    private static Type GetTargetType(ApiDescription description, ApiParameterDescription parameter)
    {
        var bindingMetadata = description.ActionDescriptor.EndpointMetadata
            .OfType<IParameterBindingMetadata>()
            .SingleOrDefault(metadata => metadata.Name == parameter.Name);
        var parameterType = parameter.Type is not null
            ? Nullable.GetUnderlyingType(parameter.Type) ?? parameter.Type
            : parameter.Type;

        // parameter.Type = typeof(string)
        // parameter.ModelMetadata.Type = typeof(TEnum)
        var requiresModelMetadataFallbackForEnum = parameterType == typeof(string)
            && parameter.ModelMetadata.ModelType != parameter.Type
            && parameter.ModelMetadata.ModelType.IsEnum;
        // Enums are exempt because we want to set the IOpenApiSchema.Enum field when feasible.
        // parameter.Type = typeof(TEnum), typeof(TypeWithTryParse)
        // parameter.ModelMetadata.Type = typeof(string)
        var hasTryParse = bindingMetadata?.HasTryParse == true && parameterType is not null && !parameterType.IsEnum;
        var targetType = requiresModelMetadataFallbackForEnum || hasTryParse
            ? parameter.ModelMetadata.ModelType
            : parameter.Type;
        targetType ??= typeof(string);
        return targetType;
    }

    /// <inheritdoc />
    public Task<OpenApiDocument> GetOpenApiDocumentAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return GetOpenApiDocumentAsync(serviceProvider, httpRequest: null, cancellationToken);
    }
}
