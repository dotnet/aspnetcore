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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_ReturnsUnprotectBufferAndClearsEntireDecodeBuffer(bool throwAfterRental)
    {
        var protectedPayload = new byte[400];
        Array.Fill(protectedPayload, (byte)0x5A);
        var value = new string('x', 300);
        var jsonPayload = new JsonStoredDataSerializer().SerializeData(new Dictionary<string, object>
        {
            { "Key", value }
        });
        Assert.True(jsonPayload.Length > 256);

        var decodePool = new TrackingDecodePool();
        using var listener = new WriterRentalListener();
        var protector = new TestSpanDataProtector(listener, jsonPayload, throwAfterRental);
        var provider = CreateProvider(protector);
        var httpContext = CreateHttpContext();
        var encodedPayload = Base64Url.EncodeToString(protectedPayload);
        httpContext.Request.Headers["Cookie"] = $"{CookieTempDataProvider.CookieName}={encodedPayload}";

        var result = provider.LoadTempData(httpContext, decodePool);

        // LoadTempData catches exceptions, so verify that we reached the intended failure point.
        Assert.True(protector.PayloadWritten);
        if (throwAfterRental)
        {
            Assert.Empty(result);
            var cookieFeature = httpContext.Features.Get<TestResponseCookiesFeature>();
            Assert.NotNull(cookieFeature);
            Assert.Contains(CookieTempDataProvider.CookieName, cookieFeature.DeletedCookies);
        }
        else
        {
            Assert.Equal(value, result["Key"]);
        }

        Assert.True(listener.Rented);
        Assert.True(listener.Returned);
        Assert.NotNull(decodePool.Rented);
        Assert.True(decodePool.Rented.Length > protectedPayload.Length);
        Assert.Same(decodePool.Rented, decodePool.Returned);
        Assert.True(decodePool.ClearRequested);
        Assert.True(decodePool.Returned.AsSpan().IndexOfAnyExcept((byte)0) < 0);
        Assert.Equal(1, decodePool.ReturnCount);
    }

    private static CookieTempDataProvider CreateProvider(IDataProtector protector)
        => new(
            protector,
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

    private sealed class TestSpanDataProtector(
        WriterRentalListener listener,
        byte[] plaintextResponse,
        bool throwAfterRental) : ISpanDataProtector
    {
        public bool PayloadWritten { get; private set; }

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
            listener.CaptureRent = true;
            try
            {
                var span = destination.GetSpan(plaintextResponse.Length);
                plaintextResponse.CopyTo(span);
                destination.Advance(plaintextResponse.Length);
                PayloadWritten = true;
            }
            finally
            {
                listener.CaptureRent = false;
            }

            if (throwAfterRental)
            {
                throw new InvalidOperationException("Simulated failure after renting writer buffer.");
            }
        }
    }

    // Observe the return contract directly. Shared can trim a returned array before a second rent.
    private sealed class TrackingDecodePool : ArrayPool<byte>
    {
        public byte[] Rented { get; private set; }
        public byte[] Returned { get; private set; }
        public bool ClearRequested { get; private set; }
        public int ReturnCount { get; private set; }

        public override byte[] Rent(int minimumLength)
        {
            Rented = new byte[minimumLength + 16];
            Array.Fill(Rented, (byte)0xCC);
            return Rented;
        }

        public override void Return(byte[] array, bool clearArray = false)
        {
            Returned = array;
            ClearRequested = clearArray;
            ReturnCount++;
            if (clearArray)
            {
                Array.Clear(array);
            }
        }
    }

    // The writer uses ArrayPool<byte>.Shared internally. Match its synchronous rent and
    // return events without requiring the pool to retain or reissue the array.
    private sealed class WriterRentalListener : EventListener
    {
        private readonly int _threadId = Environment.CurrentManagedThreadId;
        private bool _inCallback;
        private (int PoolId, int BufferId)? _rental;

        public bool CaptureRent { get; set; }
        public bool Rented => _rental.HasValue;
        public bool Returned { get; private set; }

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == "System.Buffers.ArrayPoolEventSource")
            {
                EnableEvents(eventSource, EventLevel.Verbose);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (Environment.CurrentManagedThreadId != _threadId || _inCallback || Returned)
            {
                return;
            }

            _inCallback = true;
            try
            {
                if (eventData.Payload is not { Count: >= 3 } payload ||
                    payload[0] is not int bufferId || payload[2] is not int poolId)
                {
                    return;
                }

                if (eventData.EventId == 1 && CaptureRent && !Rented)
                {
                    _rental = (poolId, bufferId);
                }
                else if (eventData.EventId == 3 && _rental == (poolId, bufferId))
                {
                    Returned = true;
                }
            }
            finally
            {
                _inCallback = false;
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
