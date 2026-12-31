// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Buffers.Text;
using System.Diagnostics.Tracing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Components.Endpoints;

public class CookieTempDataProviderTest
{
    private readonly CookieTempDataProvider _cookieTempDataProvider;

    internal TempData CreateTempData()
    {
        return new TempData(() => new Dictionary<string, object>());
    }

    public CookieTempDataProviderTest()
    {
        _cookieTempDataProvider = new CookieTempDataProvider(
            new EphemeralDataProtectionProvider(),
            Options.Create<RazorComponentsServiceOptions>(new()),
            new JsonStoredDataSerializer(),
            NullLogger<CookieTempDataProvider>.Instance);
    }

    [Fact]
    public void Load_ReturnsEmptyTempData_WhenNoCookieExists()
    {
        var httpContext = CreateHttpContext();
        var tempData = _cookieTempDataProvider.LoadTempData(httpContext);

        Assert.NotNull(tempData);
        Assert.Empty(tempData);
    }

    [Fact]
    public void Load_ReturnsEmptyTempData_AndClearsCookie_WhenDataIsInvalid()
    {
        var httpContext = CreateHttpContext();
        httpContext.Request.Headers["Cookie"] = ".AspNetCore.Components.TempData=not-valid-base64!!!";

        var tempData = _cookieTempDataProvider.LoadTempData(httpContext);

        Assert.NotNull(tempData);
        Assert.Empty(tempData);
        // Cookie should be deleted when invalid
        var cookieFeature = httpContext.Features.Get<TestResponseCookiesFeature>();
        Assert.NotNull(cookieFeature);
        Assert.Contains(".AspNetCore.Components.TempData", cookieFeature.DeletedCookies);
    }

    [Fact]
    public void Save_DeletesCookie_WhenNoDataToSave()
    {
        var httpContext = CreateHttpContext();
        var tempData = CreateTempData();

        _cookieTempDataProvider.SaveTempData(httpContext, tempData.Save());

        var cookieFeature = httpContext.Features.Get<TestResponseCookiesFeature>();
        Assert.NotNull(cookieFeature);
        Assert.Contains(".AspNetCore.Components.TempData", cookieFeature.DeletedCookies);
    }

    [Fact]
    public void Save_SetsCookie_WhenDataExists()
    {
        var httpContext = CreateHttpContext();
        var tempData = CreateTempData();
        tempData["Key1"] = "Value1";

        _cookieTempDataProvider.SaveTempData(httpContext, tempData.Save());

        var cookieFeature = httpContext.Features.Get<TestResponseCookiesFeature>();
        Assert.NotNull(cookieFeature);
        Assert.Contains(".AspNetCore.Components.TempData", cookieFeature.SetCookies.Keys);
    }

    [Fact]
    public void Save_EscapesSemicolonInPathBase()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.PathBase = "/a;b";
        var tempData = CreateTempData();
        tempData["Key1"] = "Value1";

        _cookieTempDataProvider.SaveTempData(httpContext, tempData.Save());

        Assert.Contains("path=/a%3Bb", httpContext.Response.Headers.SetCookie.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Save_ThrowsForUnsupportedType()
    {
        var httpContext = CreateHttpContext();
        var tempData = CreateTempData();
        tempData["Key"] = new object();

        Assert.Throws<InvalidOperationException>(() => _cookieTempDataProvider.SaveTempData(httpContext, tempData.Save()));
    }

    [Fact]
    public void RoundTrip_SaveAndLoad_WorksCorrectly()
    {
        var httpContext = CreateHttpContext();
        var tempData = CreateTempData();
        tempData["StringKey"] = "StringValue";
        tempData["IntKey"] = 42;

        _cookieTempDataProvider.SaveTempData(httpContext, tempData.Save());
        SimulateCookieRoundTrip(httpContext);
        var loadedTempData = _cookieTempDataProvider.LoadTempData(httpContext);

        Assert.Equal("StringValue", loadedTempData["StringKey"]);
        Assert.Equal(42, loadedTempData["IntKey"]);
    }

    [Fact]
    public void Load_ReturnsUnprotectBufferAndClearsDecodeBuffer_WhenPayloadExceedsStackallocThreshold()
    {
        // Use a non-bucket-sized payload so the rented decode buffer has an unused tail.
        var protectedPayload = new byte[400];
        Array.Fill(protectedPayload, (byte)0x5A);
        var jsonPayload = new JsonStoredDataSerializer().SerializeData(new Dictionary<string, object>
        {
            { "Key", "Value" }
        });

        using var listener = new ArrayPoolTrackingListener();
        var provider = CreateProvider(new TestSpanDataProtector(listener, jsonPayload, minimumWriterRentSize: 512, throwAfterRental: false));
        var httpContext = CreateHttpContext();
        var encodedPayload = Base64Url.EncodeToString(protectedPayload);
        httpContext.Request.Headers["Cookie"] = $"{CookieTempDataProvider.CookieName}={encodedPayload}";
        // Parse the request cookies before seeding the decode buffer in the shared pool.
        _ = httpContext.Request.Cookies.Count;

        var result = listener.Run(protectedPayload.Length, Base64Url.GetMaxDecodedLength(encodedPayload.Length), () => provider.LoadTempData(httpContext));

        Assert.Equal("Value", result["Key"]);
        Assert.NotEmpty(listener.WriterRentedIds);
        Assert.All(listener.WriterRentedIds, id => Assert.Contains(id, listener.ReturnedIds));
        Assert.NotEqual(0, listener.DecodeBufferId);
        Assert.Contains(listener.DecodeBufferId, listener.ReturnedIds);
        Assert.True(listener.ReacquiredDecodeBuffer, "Expected to reacquire the returned decode buffer from ArrayPool<byte>.Shared.");
        Assert.True(listener.DecodeBufferCleared, "Expected the entire rented decode buffer, including its unused tail, to be cleared when returned.");
    }

    [Fact]
    public void Load_ReturnsUnprotectBufferAndClearsDecodeBuffer_WhenUnprotectThrowsAfterRental()
    {
        // Use a non-bucket-sized payload so the rented decode buffer has an unused tail.
        var protectedPayload = new byte[400];
        Array.Fill(protectedPayload, (byte)0x5A);
        var jsonPayload = new JsonStoredDataSerializer().SerializeData(new Dictionary<string, object>
        {
            { "Key", "Value" }
        });

        using var listener = new ArrayPoolTrackingListener();
        var provider = CreateProvider(new TestSpanDataProtector(listener, jsonPayload, minimumWriterRentSize: 512, throwAfterRental: true));
        var httpContext = CreateHttpContext();
        var encodedPayload = Base64Url.EncodeToString(protectedPayload);
        httpContext.Request.Headers["Cookie"] = $"{CookieTempDataProvider.CookieName}={encodedPayload}";
        // Parse the request cookies before seeding the decode buffer in the shared pool.
        _ = httpContext.Request.Cookies.Count;

        var result = listener.Run(protectedPayload.Length, Base64Url.GetMaxDecodedLength(encodedPayload.Length), () => provider.LoadTempData(httpContext));

        Assert.Empty(result);
        var cookieFeature = httpContext.Features.Get<TestResponseCookiesFeature>();
        Assert.NotNull(cookieFeature);
        Assert.Contains(CookieTempDataProvider.CookieName, cookieFeature.DeletedCookies);
        Assert.NotEmpty(listener.WriterRentedIds);
        Assert.All(listener.WriterRentedIds, id => Assert.Contains(id, listener.ReturnedIds));
        Assert.NotEqual(0, listener.DecodeBufferId);
        Assert.Contains(listener.DecodeBufferId, listener.ReturnedIds);
        Assert.True(listener.ReacquiredDecodeBuffer, "Expected to reacquire the returned decode buffer from ArrayPool<byte>.Shared.");
        Assert.True(listener.DecodeBufferCleared, "Expected the entire rented decode buffer, including its unused tail, to be cleared when returned.");
    }

    private static CookieTempDataProvider CreateProvider(IDataProtector protector)
        => new(
            new FixedDataProtectionProvider(protector),
            Options.Create<RazorComponentsServiceOptions>(new()),
            new JsonStoredDataSerializer(),
            NullLogger<CookieTempDataProvider>.Instance);

    private static DefaultHttpContext CreateHttpContext()
    {
        var services = new ServiceCollection()
            .AddSingleton<IDataProtectionProvider, PassThroughDataProtectionProvider>()
            .BuildServiceProvider();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = services
        };
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("localhost");

        var cookieFeature = new TestResponseCookiesFeature();
        httpContext.Features.Set(cookieFeature);
        httpContext.Features.Set<IResponseCookiesFeature>(cookieFeature);

        return httpContext;
    }

    private static void SimulateCookieRoundTrip(HttpContext httpContext)
    {
        var cookieFeature = httpContext.Features.Get<TestResponseCookiesFeature>();
        if (cookieFeature != null && cookieFeature.SetCookies.TryGetValue(".AspNetCore.Components.TempData", out var cookieValue))
        {
            httpContext.Request.Headers["Cookie"] = $".AspNetCore.Components.TempData={cookieValue}";
        }
    }

    private class PassThroughDataProtectionProvider : IDataProtectionProvider
    {
        public IDataProtector CreateProtector(string purpose) => new PassThroughDataProtector();

        private class PassThroughDataProtector : IDataProtector
        {
            public IDataProtector CreateProtector(string purpose) => this;
            public byte[] Protect(byte[] plaintext) => plaintext;
            public byte[] Unprotect(byte[] protectedData) => protectedData;
        }
    }

    private sealed class FixedDataProtectionProvider(IDataProtector protector) : IDataProtectionProvider
    {
        public IDataProtector CreateProtector(string purpose) => protector;
    }

    private sealed class TestSpanDataProtector(
        ArrayPoolTrackingListener listener,
        byte[] plaintextResponse,
        int minimumWriterRentSize,
        bool throwAfterRental) : ISpanDataProtector
    {
        public IDataProtector CreateProtector(string purpose) => this;

        public byte[] Protect(byte[] plaintext) => plaintext;

        public byte[] Unprotect(byte[] protectedData) => plaintextResponse;

        public void Protect<TWriter>(ReadOnlySpan<byte> plaintext, ref TWriter destination)
            where TWriter : IBufferWriter<byte>, allows ref struct
        {
            var span = destination.GetSpan(plaintext.Length);
            plaintext.CopyTo(span);
            destination.Advance(plaintext.Length);
        }

        public void Unprotect<TWriter>(ReadOnlySpan<byte> protectedData, ref TWriter destination)
            where TWriter : IBufferWriter<byte>, allows ref struct
        {
            listener.BeginUnprotect();
            try
            {
                var size = Math.Max(minimumWriterRentSize, plaintextResponse.Length);
                var span = destination.GetSpan(size);
                plaintextResponse.CopyTo(span);
                destination.Advance(plaintextResponse.Length);

                if (throwAfterRental)
                {
                    throw new InvalidOperationException("Simulated failure after renting writer buffer.");
                }
            }
            finally
            {
                listener.EndUnprotect();
            }
        }
    }

    private sealed class ArrayPoolTrackingListener : EventListener
    {
        [ThreadStatic]
        private static ArrayPoolTrackingListener s_active;

        [ThreadStatic]
        private static bool s_inCallback;

        private readonly int _bytePoolId;
        private readonly int[] _writerRentedIds = new int[32];
        private readonly int[] _returnedIds = new int[128];
        private int _writerRentedCount;
        private int _returnedCount;
        private int _minDecodeSize;
        private int _lastRentedByteBufferId;
        private bool _captureDecode;
        private bool _inUnprotect;
        private bool _trackingProbe;
        private int _probePoolId;

        public ArrayPoolTrackingListener()
        {
            s_active = this;
            _trackingProbe = true;
            try
            {
                var probe = ArrayPool<byte>.Shared.Rent(16);
                ArrayPool<byte>.Shared.Return(probe, clearArray: false);
            }
            finally
            {
                _trackingProbe = false;
                s_active = null;
            }

            _bytePoolId = _probePoolId;
        }

        public int DecodeBufferId { get; private set; }
        public int DecodeBufferSize { get; private set; }
        public bool ReacquiredDecodeBuffer { get; private set; }
        public bool DecodeBufferCleared { get; private set; }
        public int[] WriterRentedIds => _writerRentedIds[.._writerRentedCount];
        public int[] ReturnedIds => _returnedIds[.._returnedCount];

        public T Run<T>(int payloadLength, int minDecodeSize, Func<T> action)
        {
            _minDecodeSize = minDecodeSize;
            _captureDecode = false;
            _inUnprotect = false;
            _writerRentedCount = 0;
            _returnedCount = 0;
            DecodeBufferId = 0;
            DecodeBufferSize = 0;
            ReacquiredDecodeBuffer = false;
            DecodeBufferCleared = false;

            s_active = this;
            try
            {
                // Seed the exact decode bucket with nonzero bytes, including the unused tail.
                _lastRentedByteBufferId = 0;
                var seededBuffer = ArrayPool<byte>.Shared.Rent(minDecodeSize);
                var seededBufferId = _lastRentedByteBufferId;
                try
                {
                    Assert.True(seededBuffer.Length > payloadLength, "Expected an unused decode buffer tail.");
                    seededBuffer.AsSpan().Fill(0xCC);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(seededBuffer, clearArray: false);
                }

                Assert.NotEqual(0, seededBufferId);
                // The seeding return is not a return performed by LoadTempData.
                _returnedCount = 0;
                _captureDecode = true;

                var result = action();
                Assert.Equal(seededBufferId, DecodeBufferId);
                CheckDecodeBufferCleared(seededBuffer);
                return result;
            }
            finally
            {
                _captureDecode = false;
                _inUnprotect = false;
                s_active = null;
            }
        }

        public void BeginUnprotect()
        {
            _captureDecode = false;
            _inUnprotect = true;
        }

        public void EndUnprotect()
        {
            _inUnprotect = false;
        }

        private void CheckDecodeBufferCleared(byte[] seededBuffer)
        {
            if (DecodeBufferId == 0)
            {
                return;
            }

            var held = new byte[16][];
            var heldCount = 0;
            try
            {
                for (var i = 0; i < held.Length; i++)
                {
                    _lastRentedByteBufferId = 0;
                    var buffer = ArrayPool<byte>.Shared.Rent(DecodeBufferSize);
                    held[heldCount++] = buffer;

                    if (_lastRentedByteBufferId == DecodeBufferId)
                    {
                        Assert.Same(seededBuffer, buffer);
                        ReacquiredDecodeBuffer = true;
                        DecodeBufferCleared = buffer.AsSpan().IndexOfAnyExcept((byte)0) < 0;
                        return;
                    }
                }
            }
            finally
            {
                for (var i = 0; i < heldCount; i++)
                {
                    ArrayPool<byte>.Shared.Return(held[i], clearArray: true);
                }
            }
        }

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == "System.Buffers.ArrayPoolEventSource")
            {
                EnableEvents(eventSource, EventLevel.Verbose);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (s_inCallback)
            {
                return;
            }

            var active = s_active;
            if (active is null || !ReferenceEquals(active, this))
            {
                return;
            }

            s_inCallback = true;
            try
            {
                if (eventData.EventId == 1 && eventData.Payload is { Count: >= 3 } &&
                    eventData.Payload[0] is int rentedId &&
                    eventData.Payload[1] is int bufferSize &&
                    eventData.Payload[2] is int poolId)
                {
                    if (_trackingProbe)
                    {
                        _probePoolId = poolId;
                        return;
                    }

                    if (poolId != _bytePoolId)
                    {
                        return;
                    }

                    _lastRentedByteBufferId = rentedId;

                    if (_captureDecode && DecodeBufferId == 0 && bufferSize >= _minDecodeSize)
                    {
                        DecodeBufferId = rentedId;
                        DecodeBufferSize = bufferSize;
                    }
                    else if (_inUnprotect && _writerRentedCount < _writerRentedIds.Length)
                    {
                        _writerRentedIds[_writerRentedCount++] = rentedId;
                    }
                }
                else if (eventData.EventId == 3 && eventData.Payload is { Count: >= 3 } &&
                    eventData.Payload[0] is int returnedId &&
                    eventData.Payload[2] is int returnedPoolId &&
                    returnedPoolId == _bytePoolId &&
                    !_trackingProbe &&
                    _returnedCount < _returnedIds.Length)
                {
                    _returnedIds[_returnedCount++] = returnedId;
                }
            }
            finally
            {
                s_inCallback = false;
            }
        }
    }

    private class TestResponseCookiesFeature : IResponseCookiesFeature
    {
        public Dictionary<string, string> SetCookies { get; } = new();
        public HashSet<string> DeletedCookies { get; } = new();

        public IResponseCookies Cookies => new TestResponseCookies(this);

        private class TestResponseCookies : IResponseCookies
        {
            private readonly TestResponseCookiesFeature _feature;

            public TestResponseCookies(TestResponseCookiesFeature feature)
            {
                _feature = feature;
            }

            public void Append(string key, string value) => Append(key, value, new CookieOptions());

            public void Append(string key, string value, CookieOptions options)
            {
                // ChunkingCookieManager deletes by appending with expired date (UnixEpoch)
                if (options.Expires.HasValue && options.Expires.Value <= DateTimeOffset.UnixEpoch)
                {
                    _feature.DeletedCookies.Add(key);
                }
                else
                {
                    _feature.SetCookies[key] = value;
                }
            }

            public void Delete(string key) => Delete(key, new CookieOptions());

            public void Delete(string key, CookieOptions options)
            {
                _feature.DeletedCookies.Add(key);
            }
        }
    }
}
