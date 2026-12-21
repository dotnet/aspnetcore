// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Formats.Cbor;
using System.Security.Cryptography;

namespace Microsoft.AspNetCore.Identity;

internal sealed class CredentialPublicKey
{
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

                _ecdsa = ParseECDsa(reader);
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
        // NOTE: https://www.w3.org/TR/webauthn-3/#sctn-attested-credential-data
        // The credential public key encoded in COSE_Key format, as defined in
        // Section 7 of [RFC9052], using the CTAP2 canonical CBOR encoding form.
        // The COSE_Key-encoded credential public key MUST contain
        // the "alg" parameter and MUST NOT contain any other OPTIONAL parameters.
        reader.ReadCoseKeyLabel((int)COSEKeyParameter.Alg);
        return (COSEAlgorithmIdentifier)reader.ReadInt32();
    }

    private static RSA ParseRSA(Ctap2CborReader reader)
    {
        var rsaParams = new RSAParameters();

        reader.ReadCoseKeyLabel((int)COSEKeyParameter.N);
        rsaParams.Modulus = ReadRsaInteger(reader);

        if (!reader.TryReadCoseKeyLabel((int)COSEKeyParameter.E))
        {
            throw new CborContentException("The COSE key encodes a private key.");
        }
        rsaParams.Exponent = ReadRsaInteger(reader);

        reader.ReadEndMap();

        // https://www.rfc-editor.org/rfc/rfc8017.html#section-3.1
        // public exponent e is an integer between 3 and n - 1
        var modulus = rsaParams.Modulus;
        var exponent = rsaParams.Exponent;

        if (exponent is [< 3] ||
            exponent.Length > modulus.Length ||
            (exponent.Length == modulus.Length &&
             exponent.AsSpan().SequenceCompareTo(modulus) >= 0))
        {
            throw new CborContentException(
                "RSA public exponent must be between 3 and n - 1.");
        }

        return RSA.Create(rsaParams);

        static byte[] ReadRsaInteger(Ctap2CborReader reader)
        {
            // https://www.rfc-editor.org/rfc/rfc8230.html#section-4
            //   o  All numeric key parameters are encoded in an unsigned big-endian
            //      representation as an octet sequence using the CBOR byte string
            //      type (major type 2).  The octet sequence MUST utilize the minimum
            //      number of octets needed to represent the value.  For instance, the
            //      value 32,768 is represented as the CBOR byte sequence 0b010_00010,
            //      0x80 0x00 (major type 2, additional information 2 for the length).
            //
            var value = reader.ReadDefiniteLengthByteString();

            if (value.Length == 0)
            {
                throw new CborContentException(
                    "RSA key parameters cannot be empty.");
            }
            else if (value.Span[0] == 0)
            {
                throw new CborContentException(
                    "RSA key parameters must not have leading zero bytes.");
            }

            return value.ToArray();
        }
    }

    private static ECDsa ParseECDsa(Ctap2CborReader reader)
    {
        var ecParams = new ECParameters();

        reader.ReadCoseKeyLabel((int)COSEKeyParameter.Crv);
        var crv = (COSEEllipticCurve)reader.ReadInt32();

        (ecParams.Curve, var expectedLength) = MapCoseCrvToECCurveAndExpectedLength(crv);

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

        if (ecParams.Q.X.Length != expectedLength || ecParams.Q.Y.Length != expectedLength)
        {
            throw new CborContentException("Invalid EC key length.");
        }

        return ECDsa.Create(ecParams);

        static (ECCurve, int) MapCoseCrvToECCurveAndExpectedLength(COSEEllipticCurve crv)
        {
            return crv switch
            {
                COSEEllipticCurve.P256 => (ECCurve.NamedCurves.nistP256, 32),
                COSEEllipticCurve.P384 => (ECCurve.NamedCurves.nistP384, 48),
                COSEEllipticCurve.P521 => (ECCurve.NamedCurves.nistP521, 66),
                _ => throw new CborContentException($"Unrecognized COSE crv value {crv}"),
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
