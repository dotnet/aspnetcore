// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using BenchmarkDotNet.Attributes;

namespace Microsoft.AspNetCore.WebUtilities.Microbenchmarks;

public class Base64UrlTextEncoderBenchmark
{
    private byte[] _payload = null!;
    private string _encodedPayload = null!;

    // Exercise all three possible input remainders for the final Base64 group.
    [Params(32, 768, 4096)]
    public int PayloadSize { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _payload = new byte[PayloadSize];
        new Random(42).NextBytes(_payload);
        _encodedPayload = Base64UrlTextEncoder.Encode(_payload);
    }

    [Benchmark]
    public string Encode() => Base64UrlTextEncoder.Encode(_payload);

    [Benchmark]
    public byte[] Decode() => Base64UrlTextEncoder.Decode(_encodedPayload);
}
