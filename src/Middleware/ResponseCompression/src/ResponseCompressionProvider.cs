// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Microsoft.AspNetCore.ResponseCompression;

/// <inheritdoc />
public class ResponseCompressionProvider : IResponseCompressionProvider
{
    private readonly ICompressionProvider[] _providers;
    private readonly HashSet<string> _mimeTypes;
    private readonly HashSet<string> _excludedMimeTypes;
    private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _mimeTypesLookup;
    private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _excludedMimeTypesLookup;
    // The "type" part of "type/*" entries, so partial matches don't need to build a "type/*" string per response.
    private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _partialMimeTypesLookup;
    private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _excludedPartialMimeTypesLookup;
    private readonly bool _enableForHttps;
    private readonly ILogger _logger;

    /// <summary>
    /// If no compression providers are specified then GZip is used by default.
    /// </summary>
    /// <param name="services">Services to use when instantiating compression providers.</param>
    /// <param name="options">The options for this instance.</param>
    public ResponseCompressionProvider(IServiceProvider services, IOptions<ResponseCompressionOptions> options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        var responseCompressionOptions = options.Value;

        _providers = responseCompressionOptions.Providers.ToArray();
        if (_providers.Length == 0)
        {
            // Use the factory so the default compression providers and their options can be resolved from DI.
            _providers = new ICompressionProvider[]
            {
                new CompressionProviderFactory(typeof(ZstandardCompressionProvider)),
                new CompressionProviderFactory(typeof(BrotliCompressionProvider)),
                new CompressionProviderFactory(typeof(GzipCompressionProvider)),
            };
        }
        for (var i = 0; i < _providers.Length; i++)
        {
            var factory = _providers[i] as CompressionProviderFactory;
            if (factory != null)
            {
                _providers[i] = factory.CreateInstance(services);
            }
        }

        var mimeTypes = responseCompressionOptions.MimeTypes;
        if (mimeTypes == null || !mimeTypes.Any())
        {
            mimeTypes = ResponseCompressionDefaults.MimeTypes;
        }

        _mimeTypes = new HashSet<string>(mimeTypes, StringComparer.OrdinalIgnoreCase);

        _excludedMimeTypes = new HashSet<string>(
            responseCompressionOptions.ExcludedMimeTypes ?? Enumerable.Empty<string>(),
            StringComparer.OrdinalIgnoreCase
        );

        _mimeTypesLookup = _mimeTypes.GetAlternateLookup<ReadOnlySpan<char>>();
        _excludedMimeTypesLookup = _excludedMimeTypes.GetAlternateLookup<ReadOnlySpan<char>>();
        _partialMimeTypesLookup = CreatePartialMimeTypes(_mimeTypes).GetAlternateLookup<ReadOnlySpan<char>>();
        _excludedPartialMimeTypesLookup = CreatePartialMimeTypes(_excludedMimeTypes).GetAlternateLookup<ReadOnlySpan<char>>();

        _enableForHttps = responseCompressionOptions.EnableForHttps;

        _logger = services.GetRequiredService<ILogger<ResponseCompressionProvider>>();
    }

    /// <inheritdoc />
    public virtual ICompressionProvider? GetCompressionProvider(HttpContext context)
    {
        // e.g. Accept-Encoding: gzip, deflate, sdch
        var accept = context.Request.Headers.AcceptEncoding;

        // Note this is already checked in CheckRequestAcceptsCompression which _should_ prevent any of these other methods from being called.
        if (StringValues.IsNullOrEmpty(accept))
        {
            Debug.Assert(false, "Duplicate check failed.");
            _logger.NoAcceptEncoding();
            return null;
        }

        if (!StringWithQualityHeaderValue.TryParseList(accept, out var encodings) || encodings.Count == 0)
        {
            _logger.NoAcceptEncoding();
            return null;
        }

        var candidates = new CandidateSelector(_providers);

        foreach (var encoding in encodings)
        {
            var encodingName = encoding.Value;
            var quality = encoding.Quality.GetValueOrDefault(1);

            if (quality < double.Epsilon)
            {
                continue;
            }

            for (int i = 0; i < _providers.Length; i++)
            {
                var provider = _providers[i];

                if (StringSegment.Equals(provider.EncodingName, encodingName, StringComparison.OrdinalIgnoreCase))
                {
                    candidates.Add(i, quality);
                }
            }

            // Uncommon but valid options
            if (StringSegment.Equals("*", encodingName, StringComparison.Ordinal))
            {
                for (int i = 0; i < _providers.Length; i++)
                {
                    // Any provider is a candidate.
                    candidates.Add(i, quality);
                }

                break;
            }

            if (StringSegment.Equals("identity", encodingName, StringComparison.OrdinalIgnoreCase))
            {
                // We add 'identity' to the list of "candidates" with a very low priority and no provider.
                // This will allow it to be ordered based on its quality (and priority) later in the method.
                candidates.Add(CandidateSelector.IdentityIndex, quality);
            }
        }

        var selectedProvider = candidates.SelectedProvider;

        if (selectedProvider == null)
        {
            // "identity" would match as a candidate but not have a provider implementation
            _logger.NoCompressionProvider();
            return null;
        }

        _logger.CompressingWith(selectedProvider.EncodingName);
        return selectedProvider;
    }

    /// <inheritdoc />
    public virtual bool ShouldCompressResponse(HttpContext context)
    {
        var httpsMode = context.Features.Get<IHttpsCompressionFeature>()?.Mode ?? HttpsCompressionMode.Default;

        // Check if the app has opted into or out of compression over HTTPS
        if (context.Request.IsHttps
            && (httpsMode == HttpsCompressionMode.DoNotCompress
                || !(_enableForHttps || httpsMode == HttpsCompressionMode.Compress)))
        {
            _logger.NoCompressionForHttps();
            return false;
        }

        if (context.Response.Headers.ContainsKey(HeaderNames.ContentRange))
        {
            _logger.NoCompressionDueToHeader(HeaderNames.ContentRange);
            return false;
        }

        if (context.Response.Headers.ContainsKey(HeaderNames.ContentEncoding))
        {
            _logger.NoCompressionDueToHeader(HeaderNames.ContentEncoding);
            return false;
        }

        var mimeType = context.Response.ContentType;

        if (string.IsNullOrEmpty(mimeType))
        {
            _logger.NoCompressionForContentType(mimeType ?? "(null)");
            return false;
        }

        bool? shouldCompressExact;
        ReadOnlySpan<char> mediaType;
        var separator = mimeType.IndexOf(';');
        if (separator >= 0)
        {
            // Remove the content-type optional parameters
            mediaType = mimeType.AsSpan(0, separator).Trim();
            shouldCompressExact = ShouldCompressExact(mediaType);
        }
        else
        {
            mediaType = mimeType;
            shouldCompressExact = ShouldCompressExact(mimeType);
        }

        var shouldCompress = shouldCompressExact //check exact match type/subtype
            ?? ShouldCompressPartial(mediaType) //check partial match type/*
            ?? _mimeTypes.Contains("*/*"); //check wildcard */*

        if (shouldCompress)
        {
            _logger.ShouldCompressResponse();  // Trace, there will be more logs
            return true;
        }

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.NoCompressionForContentType(separator >= 0 ? mediaType.ToString() : mimeType);
        }
        return false;
    }

    /// <inheritdoc />
    public bool CheckRequestAcceptsCompression(HttpContext context)
    {
        if (string.IsNullOrEmpty(context.Request.Headers.AcceptEncoding))
        {
            _logger.NoAcceptEncoding();
            return false;
        }

        _logger.RequestAcceptsCompression(); // Trace, there will be more logs
        return true;
    }

    private bool? ShouldCompressExact(string mimeType)
    {
        //Check excluded MIME types first, then included
        if (_excludedMimeTypes.Contains(mimeType))
        {
            return false;
        }

        if (_mimeTypes.Contains(mimeType))
        {
            return true;
        }

        return null;
    }

    private bool? ShouldCompressExact(ReadOnlySpan<char> mimeType)
    {
        //Check excluded MIME types first, then included
        if (_excludedMimeTypesLookup.Contains(mimeType))
        {
            return false;
        }

        if (_mimeTypesLookup.Contains(mimeType))
        {
            return true;
        }

        return null;
    }

    private bool? ShouldCompressPartial(ReadOnlySpan<char> mimeType)
    {
        var slashPos = mimeType.IndexOf('/');

        if (slashPos >= 0)
        {
            // Equivalent to ShouldCompressExact("type/*")
            var type = mimeType.Slice(0, slashPos);
            if (_excludedPartialMimeTypesLookup.Contains(type))
            {
                return false;
            }

            if (_partialMimeTypesLookup.Contains(type))
            {
                return true;
            }
        }

        return null;
    }

    private static HashSet<string> CreatePartialMimeTypes(HashSet<string> mimeTypes)
    {
        var partialMimeTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mimeType in mimeTypes)
        {
            // Only entries of the form "type/*" where "type" has no '/' can match a "type/*" lookup.
            if (mimeType.EndsWith("/*", StringComparison.Ordinal) && mimeType.IndexOf('/') == mimeType.Length - 2)
            {
                partialMimeTypes.Add(mimeType.Substring(0, mimeType.Length - 2));
            }
        }
        return partialMimeTypes;
    }

    // Selects the candidate with the highest quality, preferring the lowest priority (provider order, then "identity").
    // Only the first occurrence of each encoding name (case-insensitive) is considered.
    private struct CandidateSelector
    {
        public const int IdentityIndex = -1;

        private readonly ICompressionProvider[] _providers;
        // Tracks which slots (provider index, or _providers.Length for "identity") have been added.
        private ulong _seenMask;
        private readonly bool[]? _seenOverflow;
        private bool _hasSelection;
        private double _selectedQuality;
        private int _selectedPriority;

        public CandidateSelector(ICompressionProvider[] providers)
        {
            _providers = providers;
            if (providers.Length + 1 > 64)
            {
                _seenOverflow = new bool[providers.Length + 1];
            }
        }

        public ICompressionProvider? SelectedProvider { get; private set; }

        public void Add(int providerIndex, double quality)
        {
            var slot = providerIndex == IdentityIndex ? _providers.Length : providerIndex;
            var encodingName = GetEncodingName(slot);
            for (var i = 0; i <= _providers.Length; i++)
            {
                if (IsSeen(i) && string.Equals(GetEncodingName(i), encodingName, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            MarkSeen(slot);

            var priority = providerIndex == IdentityIndex ? int.MaxValue : providerIndex;
            if (!_hasSelection || quality > _selectedQuality || (quality == _selectedQuality && priority < _selectedPriority))
            {
                _hasSelection = true;
                _selectedQuality = quality;
                _selectedPriority = priority;
                SelectedProvider = providerIndex == IdentityIndex ? null : _providers[providerIndex];
            }
        }

        private readonly bool IsSeen(int slot)
            => _seenOverflow is null ? (_seenMask & (1UL << slot)) != 0 : _seenOverflow[slot];

        private void MarkSeen(int slot)
        {
            if (_seenOverflow is null)
            {
                _seenMask |= 1UL << slot;
            }
            else
            {
                _seenOverflow[slot] = true;
            }
        }

        private readonly string GetEncodingName(int slot)
            => slot == _providers.Length ? "identity" : _providers[slot].EncodingName;
    }
}
