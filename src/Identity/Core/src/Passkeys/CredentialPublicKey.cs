// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Formats.Cbor;
using System.Security.Cryptography;

namespace Microsoft.AspNetCore.Identity;

internal sealed class CredentialPublicKey
{
    // RFC 8230 Section 6.1 (imported by RFC 8812 Section 5.1; see also RFC 8812 Section 2):
    //   "A key size of 2048 bits or larger MUST be used with these algorithms."
    //   "Implementations SHOULD be able to encrypt and decrypt with modulus between 2048 and 16K bits in length."
    //   "It is highly recommended that checks on the key length be done before starting a cryptographic operation."
    private const int MinimumRsaModulusSizeInBits = 2048;
    private const int MaximumRsaModulusSizeInBits = 16 * 1024;

    // Limit the exponent to at most 256 bits.
    // On Windows, CNG already rejects RSA public exponents larger than 64 bits.
    //
    // https://learn.microsoft.com/en-us/windows/win32/api/bcrypt/ns-bcrypt-bcrypt_rsakey_blob:
    // As of Windows 10 version 1903, public exponents larger than (2^64 - 1) are no longer supported.
    //
    // On Linux, OpenSSL supports larger exponents, but we still limit to 256 bits to limit potential performance issues.
    private const int MaximumRsaExponentSizeInBits = 256;

    private readonly COSEKeyType _type;
    private readonly COSEAlgorithmIdentifier _alg;
    private readonly ReadOnlyMemory<byte> _bytes;
    private readonly RSA? _rsa;
    private readonly ECDsa? _ecdsa;

    public COSEAlgorithmIdentifier Alg => _alg;

    /// <summary>
    /// Contains all supported public key credential parameters.
    /// </summary>
    /// <remarks>
    /// This list is sorted in the order of preference, with the most preferred algorithm first.
    /// </remarks>
    internal static IReadOnlyList<PublicKeyCredentialParameters> AllSupportedParameters { get; } =
        // Keep this list in sync with IsSupportedAlgorithm.
        [
            new() { Type = "public-key", Alg = COSEAlgorithmIdentifier.ES256 },
            new() { Type = "public-key", Alg = COSEAlgorithmIdentifier.PS256 },
            new() { Type = "public-key", Alg = COSEAlgorithmIdentifier.ES384 },
            new() { Type = "public-key", Alg = COSEAlgorithmIdentifier.PS384 },
            new() { Type = "public-key", Alg = COSEAlgorithmIdentifier.PS512 },
            new() { Type = "public-key", Alg = COSEAlgorithmIdentifier.RS256 },
            new() { Type = "public-key", Alg = COSEAlgorithmIdentifier.ES512 },
            new() { Type = "public-key", Alg = COSEAlgorithmIdentifier.RS384 },
            new() { Type = "public-key", Alg = COSEAlgorithmIdentifier.RS512 },
        ];

    /// <summary>
    /// Gets whether the specified COSE algorithm identifier is supported.
    /// </summary>
    /// <param name="alg">The algorithm identifier.</param>
    internal static bool IsSupportedAlgorithm(COSEAlgorithmIdentifier alg)
        // Keep this in sync with AllSupportedParameters.
        => alg switch
        {
            COSEAlgorithmIdentifier.ES256 or
            COSEAlgorithmIdentifier.PS256 or
            COSEAlgorithmIdentifier.ES384 or
            COSEAlgorithmIdentifier.PS384 or
            COSEAlgorithmIdentifier.PS512 or
            COSEAlgorithmIdentifier.RS256 or
            COSEAlgorithmIdentifier.ES512 or
            COSEAlgorithmIdentifier.RS384 or
            COSEAlgorithmIdentifier.RS512 => true,
            _ => false,
        };

    private CredentialPublicKey(ReadOnlyMemory<byte> bytes)
    {
        var reader = Ctap2CborReader.Create(bytes);

        reader.ReadCoseKeyLabel((int)COSEKeyParameter.KeyType);
        _type = (COSEKeyType)reader.ReadInt32();
        _alg = ParseCoseKeyCommonParameters(reader);

        switch (_type)
        {
            case COSEKeyType.EC2:
                if (_alg != COSEAlgorithmIdentifier.ES256 &&
                    _alg != COSEAlgorithmIdentifier.ES384 &&
                    _alg != COSEAlgorithmIdentifier.ES512)
                {
                    throw new CborContentException($"Unsupported algorithm '{_alg}' for key type '{_type}'.");
                }

                _ecdsa = ParseECDsa(_type, _alg, reader);
                break;
            case COSEKeyType.RSA:
                if (_alg != COSEAlgorithmIdentifier.PS256 &&
                    _alg != COSEAlgorithmIdentifier.PS384 &&
                    _alg != COSEAlgorithmIdentifier.PS512 &&
                    _alg != COSEAlgorithmIdentifier.RS1 &&
                    _alg != COSEAlgorithmIdentifier.RS256 &&
                    _alg != COSEAlgorithmIdentifier.RS384 &&
                    _alg != COSEAlgorithmIdentifier.RS512)
                {
                    throw new CborContentException($"Unsupported algorithm '{_alg}' for key type '{_type}'.");
                }

                _rsa = ParseRSA(reader);
                break;
            default:
                throw new InvalidOperationException($"Unsupported key type '{_type}'.");
        }

        var keyLength = bytes.Length - reader.BytesRemaining;
        _bytes = bytes[..keyLength];
    }

    public static CredentialPublicKey Decode(ReadOnlyMemory<byte> bytes)
    {
        try
        {
            return new CredentialPublicKey(bytes);
        }
        catch (PasskeyException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw PasskeyException.InvalidCredentialPublicKey(ex);
        }
    }

    public static CredentialPublicKey Decode(ReadOnlyMemory<byte> bytes, out int bytesRead)
    {
        var key = Decode(bytes);
        bytesRead = key._bytes.Length;
        return key;
    }

    public bool Verify(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        return _type switch
        {
            COSEKeyType.EC2 => _ecdsa!.VerifyData(data, signature, HashAlgFromCOSEAlg(_alg), DSASignatureFormat.Rfc3279DerSequence),
            COSEKeyType.RSA => _rsa!.VerifyData(data, signature, HashAlgFromCOSEAlg(_alg), GetRSASignaturePadding()),
            _ => throw new InvalidOperationException($"Missing or unknown kty {_type}"),
        };
    }

    private static COSEAlgorithmIdentifier ParseCoseKeyCommonParameters(Ctap2CborReader reader)
    {
        reader.ReadCoseKeyLabel((int)COSEKeyParameter.Alg);
        var alg = (COSEAlgorithmIdentifier)reader.ReadInt32();

        return alg;
    }

    private static RSA ParseRSA(Ctap2CborReader reader)
    {
        var rsaParams = new RSAParameters();

        reader.ReadCoseKeyLabel((int)COSEKeyParameter.N);
        rsaParams.Modulus = ReadRsaInteger(reader, MinimumRsaModulusSizeInBits, MaximumRsaModulusSizeInBits, "RSA modulus");

        if (!reader.TryReadCoseKeyLabel((int)COSEKeyParameter.E))
        {
            throw new CborContentException("The COSE key encodes a private key.");
        }
        rsaParams.Exponent = ReadRsaInteger(reader, minimumSizeInBits: 1, MaximumRsaExponentSizeInBits, "RSA public exponent");

        reader.ReadEndMap();

        // RFC 8017 Section 3.1: the RSA public exponent e is an integer between 3 and n - 1.
        var modulus = rsaParams.Modulus;
        var exponent = rsaParams.Exponent;

        if (exponent is [< 3] ||
            exponent.Length > modulus.Length ||
            (exponent.Length == modulus.Length &&
             exponent.AsSpan().SequenceCompareTo(modulus) >= 0))
        {
            throw new CborContentException("RSA public exponent must be between 3 and n - 1.");
        }

        return RSA.Create(rsaParams);

        static byte[] ReadRsaInteger(Ctap2CborReader reader, int minimumSizeInBits, int maximumSizeInBits, string parameterName)
        {
            // RFC 8230 Section 4 requires minimally encoded unsigned big-endian integers.
            var value = reader.ReadDefiniteLengthByteString();
            if (value.Length == 0)
            {
                throw new CborContentException("RSA key parameters cannot be empty.");
            }
            else if (value.Span[0] == 0)
            {
                throw new CborContentException("RSA key parameters must not have leading zero bytes.");
            }

            var sizeInBits = ((long)value.Length * 8) - byte.LeadingZeroCount(value.Span[0]);
            if (sizeInBits < minimumSizeInBits)
            {
                throw new CborContentException($"{parameterName} must be at least {minimumSizeInBits} bits.");
            }
            else if (sizeInBits > maximumSizeInBits)
            {
                throw new CborContentException($"{parameterName} cannot exceed {maximumSizeInBits} bits.");
            }

            return value.ToArray();
        }
    }

    private static ECDsa ParseECDsa(COSEKeyType kty, COSEAlgorithmIdentifier alg, Ctap2CborReader reader)
    {
        var ecParams = new ECParameters();

        reader.ReadCoseKeyLabel((int)COSEKeyParameter.Crv);
        var crv = (COSEEllipticCurve)reader.ReadInt32();

        if (crv == COSEEllipticCurve.P256K)
        {
            // P256K (secp256k1) is a valid COSE curve, but this implementation
            // has never supported it. Distinguish "recognized but unsupported"
            // from "not a valid kty+crv combination" below.
            throw new NotSupportedException("The COSE curve 'P256K' is not supported.");
        }

        if (!IsValidKtyCrvCombination(kty, crv))
        {
            throw new CborContentException($"The COSE key type '{kty}' is not valid for crv '{crv}'.");
        }

        var curve = MapCoseCrvToECCurve(crv);

        if (kty == COSEKeyType.EC2 && !IsValidAlgCrvCombination(alg, crv))
        {
            throw new CborContentException($"The COSE algorithm '{alg}' is not valid for kty '{kty}' and crv '{crv}'.");
        }

        ecParams.Curve = curve;

        var expectedLength = crv switch
        {
            COSEEllipticCurve.P256 => 32,
            COSEEllipticCurve.P384 => 48,
            COSEEllipticCurve.P521 => 66,
            _ => throw new CborContentException($"Unrecognized COSE crv value {crv}"),
        };

        reader.ReadCoseKeyLabel((int)COSEKeyParameter.X);
        var qX = reader.ReadDefiniteLengthByteString();
        if (qX.Length != expectedLength)
        {
            throw new CborContentException("Invalid EC public key (Q) length for X-coordinate.");
        }

        ecParams.Q.X = qX.ToArray();

        reader.ReadCoseKeyLabel((int)COSEKeyParameter.Y);
        var qY = reader.ReadDefiniteLengthByteString();
        if (qY.Length != expectedLength)
        {
            throw new CborContentException("Invalid EC public key (Q) length for Y-coordinate.");
        }

        ecParams.Q.Y = qY.ToArray();

        if (reader.TryReadCoseKeyLabel((int)COSEKeyParameter.D))
        {
            throw new CborContentException("The COSE key encodes a private key.");
        }

        reader.ReadEndMap();

        return ECDsa.Create(ecParams);

        static ECCurve MapCoseCrvToECCurve(COSEEllipticCurve crv)
        {
            return crv switch
            {
                COSEEllipticCurve.P256 => ECCurve.NamedCurves.nistP256,
                COSEEllipticCurve.P384 => ECCurve.NamedCurves.nistP384,
                COSEEllipticCurve.P521 => ECCurve.NamedCurves.nistP521,
                COSEEllipticCurve.X25519 or
                COSEEllipticCurve.X448 or
                COSEEllipticCurve.Ed25519 or
                COSEEllipticCurve.Ed448 => throw new NotSupportedException("OKP type curves not supported."),
                _ => throw new CborContentException($"Unrecognized COSE crv value {crv}"),
            };
        }

        static bool IsValidKtyCrvCombination(COSEKeyType kty, COSEEllipticCurve crv)
        {
            return (kty, crv) switch
            {
                (COSEKeyType.EC2, COSEEllipticCurve.P256 or COSEEllipticCurve.P384 or COSEEllipticCurve.P521) => true,
                (COSEKeyType.OKP, COSEEllipticCurve.X25519 or COSEEllipticCurve.X448 or COSEEllipticCurve.Ed25519 or COSEEllipticCurve.Ed448) => true,
                _ => false,
            };
        }

        // See https://www.w3.org/TR/webauthn-3/#sctn-alg-identifier for the
        // alg/crv pairings for the currently supported EC2 algorithms.
        // Adding another EC2 algorithm to IsSupportedAlgorithm also requires
        // updating this switch. ES256K is intentionally omitted: it isn't in
        // IsSupportedAlgorithm, and a P256K crv is already rejected above
        // with NotSupportedException before this runs.
        static bool IsValidAlgCrvCombination(COSEAlgorithmIdentifier alg, COSEEllipticCurve crv)
        {
            return (alg, crv) switch
            {
                (COSEAlgorithmIdentifier.ES256, COSEEllipticCurve.P256) => true,
                (COSEAlgorithmIdentifier.ES384, COSEEllipticCurve.P384) => true,
                (COSEAlgorithmIdentifier.ES512, COSEEllipticCurve.P521) => true,
                _ => false,
            };
        }
    }

    private RSASignaturePadding GetRSASignaturePadding()
    {
        if (_type != COSEKeyType.RSA)
        {
            throw new InvalidOperationException($"Cannot get RSA signature padding for key type {_type}.");
        }

        // https://www.iana.org/assignments/cose/cose.xhtml#algorithms
        return _alg switch
        {
            COSEAlgorithmIdentifier.PS256 or
            COSEAlgorithmIdentifier.PS384 or
            COSEAlgorithmIdentifier.PS512
            => RSASignaturePadding.Pss,

            COSEAlgorithmIdentifier.RS1 or
            COSEAlgorithmIdentifier.RS256 or
            COSEAlgorithmIdentifier.RS384 or
            COSEAlgorithmIdentifier.RS512
            => RSASignaturePadding.Pkcs1,

            _ => throw new InvalidOperationException($"Missing or unknown alg {_alg}"),
        };
    }

    private static HashAlgorithmName HashAlgFromCOSEAlg(COSEAlgorithmIdentifier alg)
    {
        return alg switch
        {
            COSEAlgorithmIdentifier.RS1 => HashAlgorithmName.SHA1,
            COSEAlgorithmIdentifier.ES256 => HashAlgorithmName.SHA256,
            COSEAlgorithmIdentifier.ES384 => HashAlgorithmName.SHA384,
            COSEAlgorithmIdentifier.ES512 => HashAlgorithmName.SHA512,
            COSEAlgorithmIdentifier.PS256 => HashAlgorithmName.SHA256,
            COSEAlgorithmIdentifier.PS384 => HashAlgorithmName.SHA384,
            COSEAlgorithmIdentifier.PS512 => HashAlgorithmName.SHA512,
            COSEAlgorithmIdentifier.RS256 => HashAlgorithmName.SHA256,
            COSEAlgorithmIdentifier.RS384 => HashAlgorithmName.SHA384,
            COSEAlgorithmIdentifier.RS512 => HashAlgorithmName.SHA512,
            COSEAlgorithmIdentifier.ES256K => HashAlgorithmName.SHA256,
            (COSEAlgorithmIdentifier)4 => HashAlgorithmName.SHA1,
            (COSEAlgorithmIdentifier)11 => HashAlgorithmName.SHA256,
            (COSEAlgorithmIdentifier)12 => HashAlgorithmName.SHA384,
            (COSEAlgorithmIdentifier)13 => HashAlgorithmName.SHA512,
            COSEAlgorithmIdentifier.EdDSA => HashAlgorithmName.SHA512,
            _ => throw new InvalidOperationException("Invalid COSE algorithm value."),
        };
    }

    public ReadOnlyMemory<byte> AsMemory() => _bytes;

    public byte[] ToArray() => _bytes.ToArray();

    private enum COSEKeyType
    {
        OKP = 1,
        EC2 = 2,
        RSA = 3,
        Symmetric = 4
    }

    private enum COSEKeyParameter
    {
        Crv = -1,
        K = -1,
        X = -2,
        Y = -3,
        D = -4,
        N = -1,
        E = -2,
        KeyType = 1,
        KeyId = 2,
        Alg = 3,
        KeyOps = 4,
        BaseIV = 5
    }

    private enum COSEEllipticCurve
    {
        Reserved = 0,
        P256 = 1,
        P384 = 2,
        P521 = 3,
        X25519 = 4,
        X448 = 5,
        Ed25519 = 6,
        Ed448 = 7,
        P256K = 8,
    }
}
