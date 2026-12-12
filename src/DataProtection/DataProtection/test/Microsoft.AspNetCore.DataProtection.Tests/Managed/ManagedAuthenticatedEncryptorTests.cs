// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption.ConfigurationModel;
using Microsoft.AspNetCore.DataProtection.Tests;
#if NET
using Microsoft.AspNetCore.DataProtection.Tests.Internal;
#endif
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Microsoft.AspNetCore.DataProtection.Managed;

public class ManagedAuthenticatedEncryptorTests
{
    [Fact]
    public void Encrypt_Decrypt_RoundTripsEmptyPlaintext()
    {
        using var kdk = new Secret(new byte[512 / 8]);
        using var encryptor = new ManagedAuthenticatedEncryptor(kdk,
            symmetricAlgorithmFactory: Aes.Create,
            symmetricAlgorithmKeySizeInBytes: 256 / 8,
            validationAlgorithmFactory: () => new HMACSHA256());
        var plaintext = new ArraySegment<byte>(Array.Empty<byte>());
        var aad = new ArraySegment<byte>(Encoding.UTF8.GetBytes("aad"));

        var ciphertext = encryptor.Encrypt(plaintext, aad);

        Assert.Empty(encryptor.Decrypt(new ArraySegment<byte>(ciphertext), aad));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    [InlineData(1024)]
    public void KeyedValidationFactory_PreservesCustomAlgorithmPayloads(int plaintextLength)
    {
        var legacyRandom = new SequentialGenRandom();
        var keyedRandom = new SequentialGenRandom();
        var legacyKeyAssignments = 0;
        var keyedFactoryCalls = 0;
        using var legacy = new ManagedAuthenticatedEncryptor(new Secret(new byte[64]), Aes.Create, 32,
            validationAlgorithmFactory: () => new TrackingHmac(Array.Empty<byte>(), () => legacyKeyAssignments++),
            genRandom: legacyRandom);
        using var keyed = new ManagedAuthenticatedEncryptor(new Secret(new byte[64]), Aes.Create, 32,
            validationAlgorithmFactory: () => new TrackingHmac(Array.Empty<byte>(), () => throw new InvalidOperationException("The keyed factory must set the key in the constructor.")),
            genRandom: keyedRandom,
            keyedValidationAlgorithmFactory: key =>
            {
                keyedFactoryCalls++;
                return new TrackingHmac(key, () => throw new InvalidOperationException("The key must not be reassigned."));
            });
        legacyRandom.Reset();
        keyedRandom.Reset();
        legacyKeyAssignments = 0;
        keyedFactoryCalls = 0;
        var plaintext = new ArraySegment<byte>(Enumerable.Range(0, plaintextLength).Select(i => (byte)i).ToArray());
        var aad = new ArraySegment<byte>(Encoding.UTF8.GetBytes("keyed-factory"));

        var legacyPayload = legacy.Encrypt(plaintext, aad);
        var keyedPayload = keyed.Encrypt(plaintext, aad);

        Assert.Equal(legacyPayload, keyedPayload);
        Assert.Equal(plaintext.ToArray(), keyed.Decrypt(new ArraySegment<byte>(legacyPayload), aad));
        Assert.Equal(plaintext.ToArray(), legacy.Decrypt(new ArraySegment<byte>(keyedPayload), aad));
        Assert.Equal(2, legacyKeyAssignments);
        Assert.Equal(2, keyedFactoryCalls);
#if NET
        RoundtripEncryptionHelpers.AssertTryEncryptTryDecryptParity(keyed, plaintext, aad);
#endif
    }

    [Theory]
    [InlineData(typeof(HMACSHA256))]
    [InlineData(typeof(HMACSHA512))]
    [InlineData(typeof(HMACSHA384))]
    [InlineData(typeof(HMACSHA1))]
    [InlineData(typeof(HMACMD5))]
    public void ConfiguredValidationAlgorithm_PreservesLegacyPayloads(Type algorithmType)
    {
        using var secret = new Secret(new byte[64]);
        using var legacy = new ManagedAuthenticatedEncryptor(new Secret(secret), Aes.Create, 32,
            validationAlgorithmFactory: () => (KeyedHashAlgorithm)Activator.CreateInstance(algorithmType)!);
        var configuration = new ManagedAuthenticatedEncryptorConfiguration { ValidationAlgorithmType = algorithmType };
        using var configured = new ManagedAuthenticatedEncryptorFactory(NullLoggerFactory.Instance).CreateAuthenticatedEncryptorInstance(secret, configuration)!;
        var plaintext = new ArraySegment<byte>(Encoding.UTF8.GetBytes("plaintext"));
        var aad = new ArraySegment<byte>(Encoding.UTF8.GetBytes("aad"));

        var legacyPayload = legacy.Encrypt(plaintext, aad);
        var configuredPayload = configured.Encrypt(plaintext, aad);

        Assert.Equal(plaintext.ToArray(), configured.Decrypt(new ArraySegment<byte>(legacyPayload), aad));
        Assert.Equal(plaintext.ToArray(), legacy.Decrypt(new ArraySegment<byte>(configuredPayload), aad));
#if NET
        RoundtripEncryptionHelpers.AssertTryEncryptTryDecryptParity(configured, plaintext, aad);
#endif
    }

    [Fact]
    public void Encrypt_Decrypt_RoundTrips()
    {
        // Arrange
        Secret kdk = new Secret(new byte[512 / 8]);
        ManagedAuthenticatedEncryptor encryptor = new ManagedAuthenticatedEncryptor(kdk,
            symmetricAlgorithmFactory: Aes.Create,
            symmetricAlgorithmKeySizeInBytes: 256 / 8,
            validationAlgorithmFactory: () => new HMACSHA256());
        ArraySegment<byte> plaintext = new ArraySegment<byte>(Encoding.UTF8.GetBytes("plaintext"));
        ArraySegment<byte> aad = new ArraySegment<byte>(Encoding.UTF8.GetBytes("aad"));

        // Act
        byte[] ciphertext = encryptor.Encrypt(plaintext, aad);
        byte[] decipheredtext = encryptor.Decrypt(new ArraySegment<byte>(ciphertext), aad);

        // Assert
        Assert.Equal(plaintext.AsSpan().ToArray(), decipheredtext.AsSpan().ToArray());
    }

    [Fact]
    public void Encrypt_Decrypt_Tampering_Fails()
    {
        // Arrange
        Secret kdk = new Secret(new byte[512 / 8]);
        ManagedAuthenticatedEncryptor encryptor = new ManagedAuthenticatedEncryptor(kdk,
            symmetricAlgorithmFactory: Aes.Create,
            symmetricAlgorithmKeySizeInBytes: 256 / 8,
            validationAlgorithmFactory: () => new HMACSHA256());
        ArraySegment<byte> plaintext = new ArraySegment<byte>(Encoding.UTF8.GetBytes("plaintext"));
        ArraySegment<byte> aad = new ArraySegment<byte>(Encoding.UTF8.GetBytes("aad"));
        byte[] validCiphertext = encryptor.Encrypt(plaintext, aad);

        // Act & assert - 1
        // Ciphertext is too short to be a valid payload
        byte[] invalidCiphertext_tooShort = new byte[10];
        Assert.Throws<CryptographicException>(() =>
        {
            encryptor.Decrypt(new ArraySegment<byte>(invalidCiphertext_tooShort), aad);
        });

        // Act & assert - 2
        // Ciphertext has been manipulated
        byte[] invalidCiphertext_manipulated = (byte[])validCiphertext.Clone();
        invalidCiphertext_manipulated[0] ^= 0x01;
        Assert.Throws<CryptographicException>(() =>
        {
            encryptor.Decrypt(new ArraySegment<byte>(invalidCiphertext_manipulated), aad);
        });

        // Act & assert - 3
        // Ciphertext is too long
        byte[] invalidCiphertext_tooLong = validCiphertext.Concat(new byte[] { 0 }).ToArray();
        Assert.Throws<CryptographicException>(() =>
        {
            encryptor.Decrypt(new ArraySegment<byte>(invalidCiphertext_tooLong), aad);
        });

        // Act & assert - 4
        // AAD is incorrect
        Assert.Throws<CryptographicException>(() =>
        {
            encryptor.Decrypt(new ArraySegment<byte>(validCiphertext), new ArraySegment<byte>(Encoding.UTF8.GetBytes("different aad")));
        });
    }

    [Fact]
    public void Encrypt_KnownKey()
    {
        // Arrange
        Secret kdk = new Secret(Encoding.UTF8.GetBytes("master key"));
        var genRandom = new SequentialGenRandom();
        ManagedAuthenticatedEncryptor encryptor = new ManagedAuthenticatedEncryptor(kdk,
            symmetricAlgorithmFactory: Aes.Create,
            symmetricAlgorithmKeySizeInBytes: 256 / 8,
            validationAlgorithmFactory: () => new HMACSHA256(),
            genRandom: genRandom);
        genRandom.Reset();
        ArraySegment<byte> plaintext = new ArraySegment<byte>(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 }, 2, 3);
        ArraySegment<byte> aad = new ArraySegment<byte>(new byte[] { 7, 6, 5, 4, 3, 2, 1, 0 }, 1, 4);

        // Act
        byte[] retVal = encryptor.Encrypt(
            plaintext: plaintext,
            additionalAuthenticatedData: aad);

        // Assert

        // retVal := 00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F (keyModifier)
        //         | 10 11 12 13 14 15 16 17 18 19 1A 1B 1C 1D 1E 1F (IV)
        //         | B7 EA 3E 32 58 93 A3 06 03 89 C6 66 03 63 08 4B (encryptedData)
        //         | 9D 8A 85 C7 0F BD 98 D8 7F 72 E7 72 3E B5 A6 26 (HMAC)
        //         | 6C 38 77 F7 66 19 A2 C9 2C BB AD DA E7 62 00 00

        string retValAsString = Convert.ToBase64String(retVal);
        Assert.Equal("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh+36j4yWJOjBgOJxmYDYwhLnYqFxw+9mNh/cudyPrWmJmw4d/dmGaLJLLut2udiAAA=", retValAsString);
    }

#if NET
    [Fact]
    public void Encrypt_KnownKey_WithPreAndPostBuffer()
    {
        // Arrange
        Secret kdk = new Secret(Encoding.UTF8.GetBytes("master key"));
        var genRandom = new SequentialGenRandom();
        var encryptor = new ManagedAuthenticatedEncryptor(kdk,
            symmetricAlgorithmFactory: Aes.Create,
            symmetricAlgorithmKeySizeInBytes: 256 / 8,
            validationAlgorithmFactory: () => new HMACSHA256(),
            genRandom: genRandom);
        genRandom.Reset();
        ArraySegment<byte> plaintext = new ArraySegment<byte>(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 }, 2, 3);
        ArraySegment<byte> aad = new ArraySegment<byte>(new byte[] { 7, 6, 5, 4, 3, 2, 1, 0 }, 1, 4);

        var preBufferSize = 3;
        var postBufferSize = 4;

        // Act
        byte[] retVal = encryptor.Encrypt(
            plaintext: plaintext,
            additionalAuthenticatedData: aad,
            preBufferSize: (uint)preBufferSize,
            postBufferSize: (uint)postBufferSize);

        // Assert
        Assert.Equal(80 + preBufferSize + postBufferSize, retVal.Length);

        var payload = retVal.AsSpan(preBufferSize, retVal.Length - preBufferSize - postBufferSize).ToArray();
        Assert.Equal("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh+36j4yWJOjBgOJxmYDYwhLnYqFxw+9mNh/cudyPrWmJmw4d/dmGaLJLLut2udiAAA=", Convert.ToBase64String(payload));

        var decrypted = encryptor.Decrypt(new ArraySegment<byte>(retVal, preBufferSize, payload.Length), aad);
        Assert.Equal(plaintext.AsSpan().ToArray(), decrypted);
    }

    [Fact]
    public void Encrypt_KnownKey_ThroughAuthenticatedEncryptorExtensions_UsesOptimizedPath()
    {
        // Arrange
        Secret kdk = new Secret(Encoding.UTF8.GetBytes("master key"));
        var genRandom = new SequentialGenRandom();
        IAuthenticatedEncryptor encryptor = new ManagedAuthenticatedEncryptor(kdk,
            symmetricAlgorithmFactory: Aes.Create,
            symmetricAlgorithmKeySizeInBytes: 256 / 8,
            validationAlgorithmFactory: () => new HMACSHA256(),
            genRandom: genRandom);
        Assert.IsAssignableFrom<IOptimizedAuthenticatedEncryptor>(encryptor);
        genRandom.Reset();
        ArraySegment<byte> plaintext = new ArraySegment<byte>(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 }, 2, 3);
        ArraySegment<byte> aad = new ArraySegment<byte>(new byte[] { 7, 6, 5, 4, 3, 2, 1, 0 }, 1, 4);

        // Same header size as KeyRingBasedDataProtector (magic + key id).
        const int preBufferSize = sizeof(uint) + 16;
        const int postBufferSize = 0;

        // Act
        byte[] retVal = AuthenticatedEncryptorExtensions.Encrypt(encryptor, plaintext, aad, preBufferSize, postBufferSize);

        // Assert
        Assert.Equal(preBufferSize + 80, retVal.Length);
        Assert.True(retVal.AsSpan(0, preBufferSize).IndexOfAnyExcept((byte)0) < 0, "Pre-buffer must be left untouched.");
        var payload = retVal.AsSpan(preBufferSize).ToArray();
        Assert.Equal("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh+36j4yWJOjBgOJxmYDYwhLnYqFxw+9mNh/cudyPrWmJmw4d/dmGaLJLLut2udiAAA=", Convert.ToBase64String(payload));
        Assert.Equal(plaintext.AsSpan().ToArray(), encryptor.Decrypt(new ArraySegment<byte>(retVal, preBufferSize, payload.Length), aad));
    }

    // The KDF input is AAD length + 91 bytes for AES-256-CBC + HMACSHA256 (66-byte context header),
    // so 37/38 straddle 128 bytes and 165/166 straddle the 256-byte stack buffer.
    [Theory]
    [InlineData(0)]
    [InlineData(37)]
    [InlineData(38)]
    [InlineData(100)]
    [InlineData(165)]
    [InlineData(166)]
    [InlineData(300)]
    [InlineData(2000)]
    public void Encrypt_ThroughAuthenticatedEncryptorExtensions_RoundTrips_VariousAadLengths(int aadLength)
    {
        // Arrange
        var kdkBytes = Enumerable.Range(0, 512 / 8).Select(i => (byte)(i + 1)).ToArray();
        var genRandom = new SequentialGenRandom();
        var managedEncryptor = new ManagedAuthenticatedEncryptor(new Secret(kdkBytes),
            symmetricAlgorithmFactory: Aes.Create,
            symmetricAlgorithmKeySizeInBytes: 256 / 8,
            validationAlgorithmFactory: () => new HMACSHA256(),
            genRandom: genRandom);
        IAuthenticatedEncryptor encryptor = managedEncryptor;
        genRandom.Reset();
        var plaintext = Encoding.UTF8.GetBytes("plaintext payload");
        var aad = Enumerable.Range(0, aadLength).Select(i => (byte)(i * 7)).ToArray();
        const int preBufferSize = 20;
        const int postBufferSize = 3;

        // Act
        byte[] retVal = AuthenticatedEncryptorExtensions.Encrypt(encryptor, new ArraySegment<byte>(plaintext), new ArraySegment<byte>(aad), preBufferSize, postBufferSize);

        // Assert
        var payload = new ArraySegment<byte>(retVal, preBufferSize, retVal.Length - preBufferSize - postBufferSize);
        Assert.Equal(ComputeExpectedCbcHmacSha256Payload(kdkBytes, GetContextHeader(managedEncryptor), aad, plaintext), payload.AsSpan().ToArray());
        Assert.Equal(plaintext, encryptor.Decrypt(payload, new ArraySegment<byte>(aad)));

        var otherAad = aad.Append((byte)1).ToArray();
        Assert.ThrowsAny<CryptographicException>(() => encryptor.Decrypt(payload, new ArraySegment<byte>(otherAad)));
    }

    private static byte[] GetContextHeader(ManagedAuthenticatedEncryptor encryptor)
        => (byte[])typeof(ManagedAuthenticatedEncryptor).GetField("_contextHeader", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(encryptor)!;

    // Independent reference for AES-256-CBC + HMACSHA256 with SequentialGenRandom output
    // (key modifier = 00..0F, IV = 10..1F) and SP800-108 CTR HMACSHA512 key derivation.
    private static byte[] ComputeExpectedCbcHmacSha256Payload(byte[] kdk, byte[] contextHeader, byte[] aad, byte[] plaintext)
    {
        var keyModifier = Enumerable.Range(0x00, 16).Select(i => (byte)i).ToArray();
        var iv = Enumerable.Range(0x10, 16).Select(i => (byte)i).ToArray();

        // PRF input := [i]_2 || label || 0x00 || context || [L]_2, with context := contextHeader || keyModifier.
        const int subkeyLength = 32;
        var derived = new byte[2 * subkeyLength];
        using (var prf = new HMACSHA512(kdk))
        {
            for (uint i = 1, offset = 0; offset < derived.Length; i++)
            {
                var input = new byte[4 + aad.Length + 1 + contextHeader.Length + keyModifier.Length + 4];
                BinaryPrimitives.WriteUInt32BigEndian(input, i);
                aad.CopyTo(input, 4);
                contextHeader.CopyTo(input, 4 + aad.Length + 1);
                keyModifier.CopyTo(input, 4 + aad.Length + 1 + contextHeader.Length);
                BinaryPrimitives.WriteUInt32BigEndian(input.AsSpan(input.Length - 4), (uint)derived.Length * 8);

                var block = prf.ComputeHash(input);
                var count = Math.Min(block.Length, derived.Length - (int)offset);
                Buffer.BlockCopy(block, 0, derived, (int)offset, count);
                offset += (uint)count;
            }
        }

        using var aes = Aes.Create();
        aes.Key = derived.AsSpan(0, subkeyLength).ToArray();
        var ciphertext = aes.EncryptCbc(plaintext, iv);

        var ivAndCiphertext = iv.Concat(ciphertext).ToArray();
        var mac = HMACSHA256.HashData(derived.AsSpan(subkeyLength).ToArray(), ivAndCiphertext);

        return keyModifier.Concat(ivAndCiphertext).Concat(mac).ToArray();
    }

    [Theory]
    [InlineData(128, "SHA256")]
    [InlineData(192, "SHA256")]
    [InlineData(256, "SHA256")]
    [InlineData(128, "SHA512")]
    [InlineData(192, "SHA512")]
    [InlineData(256, "SHA512")]
    public void Roundtrip_TryEncryptDecrypt_CorrectlyEstimatesDataLength(int symmetricKeySizeBits, string hmacAlgorithm)
    {
        Secret kdk = new Secret(new byte[512 / 8]);

        Func<KeyedHashAlgorithm> validationAlgorithmFactory = hmacAlgorithm switch
        {
            "SHA256" => () => new HMACSHA256(),
            "SHA512" => () => new HMACSHA512(),
            _ => throw new ArgumentException($"Unsupported HMAC algorithm: {hmacAlgorithm}")
        };

        IAuthenticatedEncryptor encryptor = new ManagedAuthenticatedEncryptor(kdk,
            symmetricAlgorithmFactory: Aes.Create,
            symmetricAlgorithmKeySizeInBytes: symmetricKeySizeBits / 8,
            validationAlgorithmFactory: validationAlgorithmFactory);

        ArraySegment<byte> plaintext = new ArraySegment<byte>(Encoding.UTF8.GetBytes("plaintext"));
        ArraySegment<byte> aad = new ArraySegment<byte>(Encoding.UTF8.GetBytes("aad"));

        RoundtripEncryptionHelpers.AssertTryEncryptTryDecryptParity(encryptor, plaintext, aad);
    }
#endif

    [Fact]
    public void TimeLimitedDataProtector_WithJsonPayloadNearBufferBoundary_SucceedsWithoutBufferException()
    {
        // This test reproduces the issue from ServerComponentDeserializerTest.DoesNotParseMarkersWithUnknownComponentTypeAssembly
        // which uses ITimeLimitedDataProtector with ManagedAuthenticatedEncryptor under the hood.
        // The buffer boundary condition occurs when the output size calculation results in a value
        // that is close to or exceeds 256 bytes (the initial stackalloc size).

        // Arrange
        var dataProtectionProvider = new TestsDataProtectionProvider<ManagedAuthenticatedEncryptorConfiguration>();
        var protector = dataProtectionProvider
            .CreateProtector("test-purpose")
            .ToTimeLimitedDataProtector();

        // The exact JSON payload from the failing test scenario
        var jsonPayload = @"{""sequence"":0,""assemblyName"":""UnknownAssembly"",""typeName"":""System.String"",""parameterDefinitions"":[],""parameterValues"":[],""invocationId"":""0db30695-0ec3-4289-b3cd-247cbe91ccc3""}";

        // Act - This should not throw "Cannot advance past the end of the buffer"
        var protectedData = protector.Protect(jsonPayload, TimeSpan.FromSeconds(30));

        // Assert
        Assert.NotNull(protectedData);
        Assert.NotEmpty(protectedData);

        // Verify the round-trip works
        var unprotectedData = protector.Unprotect(protectedData, out var expiration);
        Assert.Equal(jsonPayload, unprotectedData);
        Assert.True(expiration > DateTimeOffset.UtcNow, "Expiration should be in the future");
    }

    [Fact]
    public void Constructor_PerformsSelfTest_ConsumesRandomBytes()
    {
        var genRandom = new SequentialGenRandom();
        byte initialValue = genRandom.CurrentValue;

        Secret kdk = new Secret(new byte[512 / 8]);
        _ = new ManagedAuthenticatedEncryptor(kdk,
            symmetricAlgorithmFactory: Aes.Create,
            symmetricAlgorithmKeySizeInBytes: 256 / 8,
            validationAlgorithmFactory: () => new HMACSHA256(),
            genRandom: genRandom);

        // Indirectly testing that SelfTest ran by checking that random bytes were consumed
        Assert.NotEqual(initialValue, genRandom.CurrentValue);
    }

    private sealed class TrackingHmac(byte[] key, Action onKeyAssignment) : HMACSHA384(key)
    {
        public override byte[] Key
        {
            get => base.Key;
            set
            {
                onKeyAssignment();
                base.Key = value;
            }
        }
    }
}
