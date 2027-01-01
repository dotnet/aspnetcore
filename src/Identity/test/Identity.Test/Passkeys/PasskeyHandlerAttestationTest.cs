// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System.Buffers.Text;
using System.Diagnostics;
using System.Formats.Cbor;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Microsoft.AspNetCore.Identity.Test;

using static JsonHelpers;
using static CredentialHelpers;

public class PasskeyHandlerAttestationTest
{
    [Theory]
    [InlineData(65535, true)]
    [InlineData(65536, true)]
    [InlineData(65537, false)]
    public async Task CredentialJsonSizeLimit(int length, bool expectedSuccess)
    {
        var test = new AttestationTest();
        test.CredentialJson.Transform(json =>
        {
            Assert.NotNull(json);
            return json.PadRight(length);
        });

        var result = await test.RunAsync();

        Assert.Equal(expectedSuccess, result.Succeeded);
        if (!expectedSuccess)
        {
            Assert.NotNull(result.Failure);
            Assert.Equal("The credential JSON is too large.", result.Failure.Message);
        }
    }

    [Fact]
    public void SupportsConditionalCreation()
    {
        var userManager = MockHelpers.MockUserManager<PocoUser>();
        var handler = new PasskeyHandler<PocoUser>(
            userManager.Object,
            Options.Create(new IdentityPasskeyOptions()));

        Assert.True(handler.SupportsConditionalCreation);
    }

    [Fact]
    public async Task CanSucceed()
    {
        var test = new AttestationTest();

        var result = await test.RunAsync();

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task CanSucceed_UsesTimeProviderForCreatedAt()
    {
        var test = new AttestationTest();
        var fakeTimeProvider = new FakeTimeProvider();
        var expectedTime = new DateTimeOffset(2033, 1, 2, 3, 4, 5, TimeSpan.Zero);
        fakeTimeProvider.SetUtcNow(expectedTime);

        test.PasskeyOptions.TimeProvider = fakeTimeProvider;

        var result = await test.RunAsync();

        Assert.True(result.Succeeded);

        Assert.Equal(expectedTime, result.Passkey.CreatedAt);
    }

    [Fact]
    public async Task Fails_WhenCredentialIdIsMissing()
    {
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            Assert.True(credentialJson.Remove("id"));
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation credential JSON had an invalid format", result.Failure.Message);
        Assert.Contains("was missing required properties including: 'id'", result.Failure.Message);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Fails_WhenCredentialIdIsNotString(string jsonValue)
    {
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            credentialJson["id"] = JsonNode.Parse(jsonValue);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation credential JSON had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenCredentialIdIsNotBase64UrlEncoded()
    {
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            var base64UrlCredentialId = (string)credentialJson["id"]!;
            credentialJson["id"] = GetInvalidBase64UrlValue(base64UrlCredentialId);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation credential JSON had an invalid format", result.Failure.Message);
        Assert.Contains("base64url string", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenCredentialTypeIsMissing()
    {
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            Assert.True(credentialJson.Remove("type"));
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation credential JSON had an invalid format", result.Failure.Message);
        Assert.Contains("was missing required properties including: 'type'", result.Failure.Message);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Fails_WhenCredentialTypeIsNotString(string jsonValue)
    {
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            credentialJson["type"] = JsonNode.Parse(jsonValue);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation credential JSON had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenCredentialTypeIsNotPublicKey()
    {
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            credentialJson["type"] = "unexpected-value";
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("Expected credential type 'public-key', got 'unexpected-value'", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenCredentialResponseIsMissing()
    {
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            Assert.True(credentialJson.Remove("response"));
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation credential JSON had an invalid format", result.Failure.Message);
        Assert.Contains("was missing required properties including: 'response'", result.Failure.Message);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("\"hello\"")]
    public async Task Fails_WhenCredentialResponseIsNotAnObject(string jsonValue)
    {
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            credentialJson["response"] = JsonNode.Parse(jsonValue);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation credential JSON had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestationStateUserEntityIdIsMissing()
    {
        var test = new AttestationTest();
        test.AttestationStateJson.TransformAsJsonObject(attestationStateJson =>
        {
            var user = attestationStateJson["userEntity"]!.AsObject();
            Assert.True(user.Remove("id"));
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation state JSON had an invalid format", result.Failure.Message);
        Assert.Contains("was missing required properties including: 'id'", result.Failure.Message);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Fails_WhenAttestationStateUserEntityIdIsNotString(string jsonValue)
    {
        var test = new AttestationTest();
        test.AttestationStateJson.TransformAsJsonObject(attestationStateJson =>
        {
            attestationStateJson["userEntity"]!["id"] = JsonNode.Parse(jsonValue);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation state JSON had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestationStateUserEntityNameIsMissing()
    {
        var test = new AttestationTest();
        test.AttestationStateJson.TransformAsJsonObject(attestationStateJson =>
        {
            var user = attestationStateJson["userEntity"]!.AsObject();
            Assert.True(user.Remove("name"));
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation state JSON had an invalid format", result.Failure.Message);
        Assert.Contains("was missing required properties including: 'name'", result.Failure.Message);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Fails_WhenAttestationStateUserEntityNameIsNotString(string jsonValue)
    {
        var test = new AttestationTest();
        test.AttestationStateJson.TransformAsJsonObject(attestationStateJson =>
        {
            attestationStateJson["userEntity"]!["name"] = JsonNode.Parse(jsonValue);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation state JSON had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestationStateUserEntityDisplayNameIsMissing()
    {
        var test = new AttestationTest();
        test.AttestationStateJson.TransformAsJsonObject(attestationStateJson =>
        {
            var user = attestationStateJson["userEntity"]!.AsObject();
            Assert.True(user.Remove("displayName"));
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation state JSON had an invalid format", result.Failure.Message);
        Assert.Contains("was missing required properties including: 'displayName'", result.Failure.Message);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Fails_WhenAttestationStateUserEntityDisplayNameIsNotString(string jsonValue)
    {
        var test = new AttestationTest();
        test.AttestationStateJson.TransformAsJsonObject(attestationStateJson =>
        {
            attestationStateJson["userEntity"]!["displayName"] = JsonNode.Parse(jsonValue);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation state JSON had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestationStateUserEntityIsMissing()
    {
        var test = new AttestationTest();
        test.AttestationStateJson.TransformAsJsonObject(attestationStateJson =>
        {
            Assert.True(attestationStateJson.Remove("userEntity"));
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation state JSON had an invalid format", result.Failure.Message);
        Assert.Contains("was missing required properties including: 'userEntity'", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestationStateChallengeIsMissing()
    {
        var test = new AttestationTest();
        test.AttestationStateJson.TransformAsJsonObject(attestationStateJson =>
        {
            Assert.True(attestationStateJson.Remove("challenge"));
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);

        Assert.StartsWith("The attestation state JSON had an invalid format", result.Failure.Message);
        Assert.Contains("was missing required properties including: 'challenge'", result.Failure.Message);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("{}")]
    public async Task Fails_WhenAttestationStateChallengeIsNotString(string jsonValue)
    {
        var test = new AttestationTest();
        test.AttestationStateJson.TransformAsJsonObject(attestationStateJson =>
        {
            attestationStateJson["challenge"] = JsonNode.Parse(jsonValue);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation state JSON had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenClientDataJsonIsMissing()
    {
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            var response = credentialJson["response"]!.AsObject();
            Assert.True(response.Remove("clientDataJSON"));
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation credential JSON had an invalid format", result.Failure.Message);
        Assert.Contains("was missing required properties including: 'clientDataJSON'", result.Failure.Message);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Fails_WhenClientDataJsonIsNotString(string jsonValue)
    {
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            credentialJson["response"]!["clientDataJSON"] = JsonNode.Parse(jsonValue);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation credential JSON had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenClientDataJsonIsEmptyString()
    {
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            credentialJson["response"]!["clientDataJSON"] = "";
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The client data JSON had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestationObjectIsMissing()
    {
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            var response = credentialJson["response"]!.AsObject();
            Assert.True(response.Remove("attestationObject"));
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation credential JSON had an invalid format", result.Failure.Message);
        Assert.Contains("was missing required properties including: 'attestationObject'", result.Failure.Message);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Fails_WhenAttestationObjectIsNotString(string jsonValue)
    {
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            credentialJson["response"]!["attestationObject"] = JsonNode.Parse(jsonValue);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation credential JSON had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestationObjectIsEmptyString()
    {
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            credentialJson["response"]!["attestationObject"] = "";
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation object had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenClientDataJsonTypeIsMissing()
    {
        var test = new AttestationTest();
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            Assert.True(clientDataJson.Remove("type"));
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The client data JSON had an invalid format", result.Failure.Message);
        Assert.Contains("was missing required properties including: 'type'", result.Failure.Message);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Fails_WhenClientDataJsonTypeIsNotString(string jsonValue)
    {
        var test = new AttestationTest();
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            clientDataJson["type"] = JsonNode.Parse(jsonValue);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The client data JSON had an invalid format", result.Failure.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("webauthn.get")]
    [InlineData("unexpected-value")]
    public async Task Fails_WhenClientDataJsonTypeIsNotExpected(string value)
    {
        var test = new AttestationTest();
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            clientDataJson["type"] = value;
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("Expected the client data JSON 'type' field to be 'webauthn.create'", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenClientDataJsonChallengeIsMissing()
    {
        var test = new AttestationTest();
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            Assert.True(clientDataJson.Remove("challenge"));
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The client data JSON had an invalid format", result.Failure.Message);
        Assert.Contains("was missing required properties including: 'challenge'", result.Failure.Message);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Fails_WhenClientDataJsonChallengeIsNotString(string jsonValue)
    {
        var test = new AttestationTest();
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            clientDataJson["challenge"] = JsonNode.Parse(jsonValue);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The client data JSON had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenClientDataJsonChallengeIsEmptyString()
    {
        var test = new AttestationTest();
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            clientDataJson["challenge"] = "";
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The authenticator response challenge does not match original challenge", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenClientDataJsonChallengeIsNotBase64UrlEncoded()
    {
        var test = new AttestationTest();
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            var base64UrlChallenge = (string)clientDataJson["challenge"]!;
            clientDataJson["challenge"] = GetInvalidBase64UrlValue(base64UrlChallenge);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The client data JSON had an invalid format", result.Failure.Message);
        Assert.Contains("base64url string", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenClientDataJsonChallengeIsNotRequestChallenge()
    {
        var test = new AttestationTest();
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            var challenge = Base64Url.DecodeFromChars((string)clientDataJson["challenge"]!);
            challenge[0]++;
            clientDataJson["challenge"] = Base64Url.EncodeToString(challenge);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The authenticator response challenge does not match original challenge", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenClientDataJsonOriginIsMissing()
    {
        var test = new AttestationTest();
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            Assert.True(clientDataJson.Remove("origin"));
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The client data JSON had an invalid format", result.Failure.Message);
        Assert.Contains("was missing required properties including: 'origin'", result.Failure.Message);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Fails_WhenClientDataJsonOriginIsNotString(string jsonValue)
    {
        var test = new AttestationTest();
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            clientDataJson["origin"] = JsonNode.Parse(jsonValue);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The client data JSON had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenClientDataJsonOriginIsEmptyString()
    {
        var test = new AttestationTest();
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            clientDataJson["origin"] = "";
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The authenticator response had an invalid origin ''", result.Failure.Message);
    }

    [Theory]
    [InlineData("https://example.com", "http://example.com")]
    [InlineData("http://example.com", "https://example.com")]
    [InlineData("https://example.com", "https://foo.example.com")]
    [InlineData("https://example.com", "https://example.com:5000")]
    public async Task Fails_WhenClientDataJsonOriginDoesNotMatchTheExpectedOrigin(string expectedOrigin, string returnedOrigin)
    {
        var test = new AttestationTest
        {
            Origin = expectedOrigin,
        };
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            clientDataJson["origin"] = returnedOrigin;
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith($"The authenticator response had an invalid origin '{returnedOrigin}'", result.Failure.Message);
    }

    [Theory]
    [InlineData("42")]
    [InlineData("\"hello\"")]
    public async Task Fails_WhenClientDataJsonTokenBindingIsNotObject(string jsonValue)
    {
        var test = new AttestationTest();
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            clientDataJson["tokenBinding"] = JsonNode.Parse(jsonValue);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The client data JSON had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenClientDataJsonTokenBindingStatusIsMissing()
    {
        var test = new AttestationTest();
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            clientDataJson["tokenBinding"] = JsonNode.Parse("{}");
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The client data JSON had an invalid format", result.Failure.Message);
        Assert.Contains("was missing required properties including: 'status'", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenClientDataJsonTokenBindingStatusIsInvalid()
    {
        var test = new AttestationTest();
        test.ClientDataJson.TransformAsJsonObject(clientDataJson =>
        {
            clientDataJson["tokenBinding"] = JsonNode.Parse("""
                {
                  "status": "unexpected-value"
                }
                """);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("Invalid token binding status 'unexpected-value'", result.Failure.Message);
    }

    [Fact]
    public async Task Succeeds_WhenAuthDataContainsExtensionData()
    {
        var test = new AttestationTest();
        test.AuthenticatorDataArgs.Transform(args => args with
        {
            Flags = args.Flags | AuthenticatorDataFlags.HasExtensionData,
            Extensions = (byte[])[0xA0] // Empty CBOR map.
        });

        var result = await test.RunAsync();

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task Fails_WhenAuthDataIsNotBackupEligibleButBackedUp()
    {
        var test = new AttestationTest();
        test.AuthenticatorDataArgs.Transform(args => args with
        {
            Flags = (args.Flags | AuthenticatorDataFlags.BackedUp) & ~AuthenticatorDataFlags.BackupEligible,
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The credential is backed up, but the authenticator data flags did not have the 'BackupEligible' flag", result.Failure.Message);
    }

    [Fact]
    public async Task Succeeds_WhenAuthDataIsBackupEligible()
    {
        var test = new AttestationTest();
        test.AuthenticatorDataArgs.Transform(args => args with
        {
            Flags = args.Flags | AuthenticatorDataFlags.BackupEligible,
        });

        var result = await test.RunAsync();
        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task Fails_WhenAttestationObjectIsNotCborEncoded()
    {
        var test = new AttestationTest();
        test.AttestationObject.Transform(bytes => Encoding.UTF8.GetBytes("Not a CBOR map"));

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation object had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestationObjectContainsDuplicateAuthDataKey()
    {
        var verificationCalled = false;
        var test = new AttestationTest();
        test.AttestationObject.Transform(bytes => AppendDuplicateAuthData(bytes, AuthDataKeyEncoding.Preferred));
        test.PasskeyOptions.VerifyAttestationStatement = context =>
        {
            verificationCalled = true;
            return ValueTask.FromResult(true);
        };

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation object had an invalid format", result.Failure.Message);
        Assert.False(verificationCalled);
    }

    [Fact]
    public async Task Fails_WhenAttestationObjectContainsSemanticallyDuplicateAuthDataKey()
    {
        var verificationCalled = false;
        var test = new AttestationTest();
        test.AttestationObject.Transform(bytes => AppendDuplicateAuthData(bytes, AuthDataKeyEncoding.NonPreferred));
        test.PasskeyOptions.VerifyAttestationStatement = context =>
        {
            verificationCalled = true;
            return ValueTask.FromResult(true);
        };

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation object had an invalid format", result.Failure.Message);
        Assert.False(verificationCalled);
    }

    [Fact]
    public async Task Fails_WhenAttestationObjectContainsChunkedDuplicateAuthDataKey()
    {
        var verificationCalled = false;
        var test = new AttestationTest();
        test.AttestationObject.Transform(bytes => AppendDuplicateAuthData(bytes, AuthDataKeyEncoding.Chunked));
        test.PasskeyOptions.VerifyAttestationStatement = context =>
        {
            verificationCalled = true;
            return ValueTask.FromResult(true);
        };

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation object had an invalid format", result.Failure.Message);
        Assert.False(verificationCalled);
    }

    [Fact]
    public async Task Fails_WhenAttestationObjectUsesNonPreferredKeyEncoding()
    {
        var verificationCalled = false;
        var test = new AttestationTest();
        test.AttestationObject.Transform(UseNonPreferredAuthDataKeyEncoding);
        test.PasskeyOptions.VerifyAttestationStatement = context =>
        {
            verificationCalled = true;
            return ValueTask.FromResult(true);
        };

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation object had an invalid format", result.Failure.Message);
        Assert.False(verificationCalled);
    }

    [Fact]
    public async Task Fails_WhenAttestationObjectFmtIsMissing()
    {
        var test = new AttestationTest();
        test.AttestationObjectArgs.Transform(args => args with
        {
            Format = null,
            CborMapLength = args.CborMapLength - 1, // Because of the removed format
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation object did not include an attestation statement format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestationObjectStmtFieldIsMissing()
    {
        var test = new AttestationTest();
        test.AttestationObjectArgs.Transform(args => args with
        {
            AttestationStatement = null,
            CborMapLength = args.CborMapLength - 1, // Because of the removed attestation statement
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation object did not include an attestation statement", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestationObjectAuthDataFieldIsMissing()
    {
        var test = new AttestationTest();
        test.AttestationObjectArgs.Transform(args => args with
        {
            AuthenticatorData = null,
            CborMapLength = args.CborMapLength - 1, // Because of the removed authenticator data
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation object did not include authenticator data", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestationObjectAuthDataFieldIsEmpty()
    {
        var test = new AttestationTest();
        test.AttestationObjectArgs.Transform(args => args with
        {
            AuthenticatorData = ReadOnlyMemory<byte>.Empty,
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The authenticator data had an invalid byte count of 0", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestedCredentialDataIsPresentButWithoutFlag()
    {
        var test = new AttestationTest();
        test.AuthenticatorDataArgs.Transform(args => args with
        {
            // Remove the flag without removing the attested credential data
            Flags = args.Flags & ~AuthenticatorDataFlags.HasAttestedCredentialData,
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The authenticator data had an invalid format", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestedCredentialDataIsNotPresentButWithFlag()
    {
        var test = new AttestationTest();
        test.AuthenticatorDataArgs.Transform(args => args with
        {
            // Remove the attested credential data without changing the flags
            AttestedCredentialData = null,
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attested credential data had an invalid byte count of 0", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestedCredentialDataIsNotPresent()
    {
        var test = new AttestationTest();
        test.AuthenticatorDataArgs.Transform(args => args with
        {
            Flags = args.Flags & ~AuthenticatorDataFlags.HasAttestedCredentialData,
            AttestedCredentialData = null,
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("No attested credential data was provided by the authenticator", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenAttestedCredentialDataHasExtraBytes()
    {
        var test = new AttestationTest();
        test.AttestedCredentialData.Transform(attestedCredentialData =>
        {
            return (byte[])[.. attestedCredentialData.Span, 0xFF, 0xFF, 0xFF, 0xFF];
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The authenticator data had an invalid format", result.Failure.Message);
    }

    [Theory]
    [InlineData((int)COSEAlgorithmIdentifier.PS256)]
    [InlineData((int)COSEAlgorithmIdentifier.PS384)]
    [InlineData((int)COSEAlgorithmIdentifier.PS512)]
    [InlineData((int)COSEAlgorithmIdentifier.RS256)]
    [InlineData((int)COSEAlgorithmIdentifier.RS384)]
    [InlineData((int)COSEAlgorithmIdentifier.RS512)]
    [InlineData((int)COSEAlgorithmIdentifier.ES256)]
    [InlineData((int)COSEAlgorithmIdentifier.ES384)]
    [InlineData((int)COSEAlgorithmIdentifier.ES512)]
    public async Task Succeeds_WithSupportedAlgorithms(int algorithm)
    {
        var test = new AttestationTest
        {
            Algorithm = (COSEAlgorithmIdentifier)algorithm,
        };
        test.PasskeyOptions.IsAllowedAlgorithm = alg => alg == algorithm;

        var result = await test.RunAsync();

        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData((int)COSEAlgorithmIdentifier.PS256)]
    [InlineData((int)COSEAlgorithmIdentifier.PS384)]
    [InlineData((int)COSEAlgorithmIdentifier.PS512)]
    [InlineData((int)COSEAlgorithmIdentifier.RS256)]
    [InlineData((int)COSEAlgorithmIdentifier.RS384)]
    [InlineData((int)COSEAlgorithmIdentifier.RS512)]
    [InlineData((int)COSEAlgorithmIdentifier.ES256)]
    [InlineData((int)COSEAlgorithmIdentifier.ES384)]
    [InlineData((int)COSEAlgorithmIdentifier.ES512)]
    public async Task Fails_WhenAlgorithmIsNotSupported(int algorithm)
    {
        var test = new AttestationTest
        {
            Algorithm = (COSEAlgorithmIdentifier)algorithm,
        };
        test.PasskeyOptions.IsAllowedAlgorithm = alg => alg != algorithm;

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The credential public key algorithm does not match any of the supported algorithms", result.Failure.Message);
    }

    [Theory]
    [InlineData((int)COSEAlgorithmIdentifier.ES256)]
    [InlineData((int)COSEAlgorithmIdentifier.RS256)]
    public async Task Fails_WhenCredentialPublicKeyContainsKeyOps(int algorithm)
    {
        var test = new AttestationTest { Algorithm = (COSEAlgorithmIdentifier)algorithm };
        test.AttestedCredentialDataArgs.Transform(args => args with
        {
            CredentialPublicKey = TransformCredentialPublicKey(args.CredentialPublicKey, 4, (writer, _) =>
            {
                writer.WriteStartArray(1);
                writer.WriteByteString(new byte[4096]);
                writer.WriteEndArray();
            }),
        });

        var result = await test.RunAsync();

        AssertInvalidCredentialPublicKey(result, "Unexpected COSE key label");
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(-2, 0)]
    [InlineData(-1, 16)]
    [InlineData(-2, 256)]
    public async Task Fails_WhenRsaKeyParameterIsNotMinimallyEncoded(int parameter, int paddingLength)
    {
        var test = new AttestationTest { Algorithm = COSEAlgorithmIdentifier.RS256 };
        test.AttestedCredentialDataArgs.Transform(args => args with
        {
            CredentialPublicKey = TransformCredentialPublicKey(args.CredentialPublicKey, parameter, (writer, parameters) =>
            {
                var value = new CborReader(parameters[parameter]).ReadByteString();
                writer.WriteByteString(paddingLength == 0 ? [] : [.. new byte[paddingLength], .. value]);
            }),
        });

        var result = await test.RunAsync();

        AssertInvalidCredentialPublicKey(result, paddingLength == 0
            ? "RSA key parameters cannot be empty."
            : "RSA key parameters must not have leading zero bytes.");
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("max-256-bit")]
    public async Task Validates_RsaExponentRangeBeforeKeyImport(string exponentValue)
    {
        var test = new AttestationTest { Algorithm = COSEAlgorithmIdentifier.RS256 };
        test.AttestedCredentialDataArgs.Transform(args => args with
        {
            CredentialPublicKey = TransformCredentialPublicKey(args.CredentialPublicKey, -2, (writer, _) =>
            {
                byte[] exponent = exponentValue switch
                {
                    "1" => [1],
                    "2" => [2],
                    "max-256-bit" => [.. Enumerable.Repeat((byte)0xFF, 32)],
                    _ => throw new InvalidOperationException(),
                };
                writer.WriteByteString(exponent);
            }),
        });

        var result = await test.RunAsync();

        if (exponentValue == "max-256-bit")
        {
            // Some providers, including Windows CNG, cannot import an exponent this large.
            // It is nevertheless in range and must get past the CBOR range check.
            if (result.Succeeded)
            {
                Assert.Equal(test.AttestedCredentialDataArgs.GetValue().CredentialPublicKey.ToArray(), result.Passkey.PublicKey);
            }
            else
            {
                Assert.Equal("The credential public key was invalid.", result.Failure.Message);
                Assert.IsAssignableFrom<CryptographicException>(result.Failure.InnerException);
            }
        }
        else
        {
            AssertInvalidCredentialPublicKey(result, "RSA public exponent must be between 3 and n - 1.");
        }
    }

    [Fact]
    public async Task Succeeds_WithMinimumRsaExponent()
    {
        var test = new AttestationTest { Algorithm = COSEAlgorithmIdentifier.RS256 };
        test.AttestedCredentialDataArgs.Transform(args => args with
        {
            CredentialPublicKey = TransformCredentialPublicKey(args.CredentialPublicKey, -2, (writer, _) =>
                writer.WriteByteString([3])),
        });

        var result = await test.RunAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(test.AttestedCredentialDataArgs.GetValue().CredentialPublicKey.ToArray(), result.Passkey.PublicKey);
    }

    [Theory]
    [InlineData(256, 0x80)]
    [InlineData(2048, 0xFF)]
    public async Task Succeeds_WithBoundaryRsaModulusSizes(int modulusLength, byte leadingByte)
    {
        var test = new AttestationTest { Algorithm = COSEAlgorithmIdentifier.RS256 };
        test.AttestedCredentialDataArgs.Transform(args => args with
        {
            CredentialPublicKey = TransformCredentialPublicKey(args.CredentialPublicKey, -1, (writer, _) =>
            {
                byte[] modulus = [leadingByte, .. new byte[modulusLength - 2], 0x01];
                writer.WriteByteString(modulus);
            }),
        });

        var result = await test.RunAsync();

        if (result.Failure is not null)
        {
            throw result.Failure;
        }

        Assert.True(result.Succeeded);
        Assert.Equal(test.AttestedCredentialDataArgs.GetValue().CredentialPublicKey.ToArray(), result.Passkey.PublicKey);
    }

    [Theory]
    [InlineData(-1, 255, 0xFF, "RSA modulus must be at least 2048 bits.")]
    [InlineData(-1, 256, 0x7F, "RSA modulus must be at least 2048 bits.")]
    [InlineData(-1, 2049, 0x01, "RSA modulus cannot exceed 16384 bits.")]
    [InlineData(-2, 33, 0x01, "RSA public exponent cannot exceed 256 bits.")]
    public async Task Fails_WhenRsaKeyParameterSizeIsOutOfRange(int parameter, int parameterLength, byte leadingByte, string expectedMessage)
    {
        var test = new AttestationTest { Algorithm = COSEAlgorithmIdentifier.RS256 };
        test.AttestedCredentialDataArgs.Transform(args => args with
        {
            CredentialPublicKey = TransformCredentialPublicKey(args.CredentialPublicKey, parameter, (writer, _) =>
            {
                byte[] value = [leadingByte, .. new byte[parameterLength - 1]];
                writer.WriteByteString(value);
            }),
        });

        var result = await test.RunAsync();

        AssertInvalidCredentialPublicKey(result, expectedMessage);
    }

    [Theory]
    [InlineData((int)COSEAlgorithmIdentifier.ES256, -2, 31)]
    [InlineData((int)COSEAlgorithmIdentifier.ES256, -3, 33)]
    [InlineData((int)COSEAlgorithmIdentifier.ES384, -2, 49)]
    [InlineData((int)COSEAlgorithmIdentifier.ES384, -3, 47)]
    [InlineData((int)COSEAlgorithmIdentifier.ES512, -2, 67)]
    [InlineData((int)COSEAlgorithmIdentifier.ES512, -3, 65)]
    public async Task Fails_WhenEcCoordinateLengthDoesNotMatchCurve(int algorithm, int parameter, int length)
    {
        var test = new AttestationTest { Algorithm = (COSEAlgorithmIdentifier)algorithm };
        test.AttestedCredentialDataArgs.Transform(args => args with
        {
            CredentialPublicKey = TransformCredentialPublicKey(args.CredentialPublicKey, parameter, (writer, parameters) =>
            {
                var coordinate = new CborReader(parameters[parameter]).ReadByteString();
                writer.WriteByteString(length > coordinate.Length
                    ? [0, .. coordinate]
                    : coordinate.AsSpan(1));
            }),
        });

        var result = await test.RunAsync();

        string coordinate = parameter switch
        {
            -2 => "X",
            -3 => "Y",
            _ => throw new UnreachableException(),
        };

        AssertInvalidCredentialPublicKey(result, $"Invalid EC public key (Q) length for {coordinate}-coordinate.");
    }

    [Fact]
    public async Task Succeeds_WithLeadingZeroEcCoordinate()
    {
        // The P-521 generator has a leading zero octet in its fixed-width X coordinate.
        var x = Convert.FromHexString(
            "00C6858E06B70404E9CD9E3ECB662395B4429C648139053FB521F828AF606B4D3DBAA14B5E77EFE75928FE1DC127A2FFA8DE3348B3C1856A429BF97E7E31C2E5BD66");
        var y = Convert.FromHexString(
            "011839296A789A3BC0045C8A5FB42C7D1BD998F54449579B446817AFBD17273E662C97EE72995EF42640C550B9013FAD0761353C7086A272C24088BE94769FD16650");
        var test = new AttestationTest { Algorithm = COSEAlgorithmIdentifier.ES512 };
        test.AttestedCredentialDataArgs.Transform(args =>
        {
            var publicKey = TransformCredentialPublicKey(args.CredentialPublicKey, -2, (writer, _) => writer.WriteByteString(x));
            publicKey = TransformCredentialPublicKey(publicKey, -3, (writer, _) => writer.WriteByteString(y));
            return args with { CredentialPublicKey = publicKey };
        });

        var result = await test.RunAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(test.AttestedCredentialDataArgs.GetValue().CredentialPublicKey.ToArray(), result.Passkey.PublicKey);
    }

    [Theory]
    [InlineData((int)COSEAlgorithmIdentifier.ES256, (int)COSEAlgorithmIdentifier.RS256, "EC2")]
    [InlineData((int)COSEAlgorithmIdentifier.RS256, (int)COSEAlgorithmIdentifier.ES256, "RSA")]
    public async Task Fails_WhenCredentialPublicKeyAlgorithmDoesNotMatchKeyType(int algorithm, int mismatchedAlgorithm, string keyType)
    {
        var test = new AttestationTest { Algorithm = (COSEAlgorithmIdentifier)algorithm };
        test.AttestedCredentialDataArgs.Transform(args => args with
        {
            CredentialPublicKey = TransformCredentialPublicKey(args.CredentialPublicKey, 3, (writer, _) =>
                writer.WriteInt32(mismatchedAlgorithm)),
        });

        var result = await test.RunAsync();

        AssertInvalidCredentialPublicKey(result,
            $"Unsupported algorithm '{(COSEAlgorithmIdentifier)mismatchedAlgorithm}' for key type '{keyType}'.");
    }

    [Fact]
    public async Task Fails_WhenRegisteringWithRs1Algorithm()
    {
        var test = new AttestationTest { Algorithm = COSEAlgorithmIdentifier.RS1 };

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The credential public key algorithm does not match any of the supported algorithms", result.Failure.Message);
        var publicKey = CredentialPublicKey.Decode(test.AttestedCredentialDataArgs.GetValue().CredentialPublicKey);
        Assert.Equal(COSEAlgorithmIdentifier.RS1, publicKey.Alg);
    }

    [Theory]
    [InlineData("duplicate", "The transports sequence is expected to contain unique elements and be valid.")]
    [InlineData("too-many", "The transports sequence is expected to contain at most 10 elements.")]
    [InlineData("first-too-long", "A transport value is expected to be at most of length 50")]
    [InlineData("last-too-long", "A transport value is expected to be at most of length 50")]
    public async Task Fails_WhenTransportsAreInvalid(string scenario, string expectedMessage)
    {
        var transports = Enumerable.Range(0, scenario == "too-many" ? 11 : 10)
            .Select(i => $"future-{i:D2}").ToArray();
        switch (scenario)
        {
            case "duplicate":
                transports[^1] = transports[0];
                break;
            case "first-too-long":
                transports[0] = new string('a', 51);
                break;
            case "last-too-long":
                transports[^1] = new string('z', 51);
                break;
        }
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            credentialJson["response"]!["transports"] = JsonSerializer.SerializeToNode(transports);
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.Equal(expectedMessage, result.Failure.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public async Task Succeeds_WithTransportsWithinSizeLimits(int count)
    {
        var transports = Enumerable.Range(0, count).Select(i => $"{i:D2}{new string('z', 48)}").ToArray();
        var test = new AttestationTest();
        test.CredentialJson.TransformAsJsonObject(credentialJson =>
        {
            credentialJson["response"]!["transports"] = JsonSerializer.SerializeToNode(transports);
        });

        var result = await test.RunAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(transports, result.Passkey.Transports);
    }

    [Fact]
    public async Task Fails_WhenVerifyAttestationStatementAsyncReturnsFalse()
    {
        var test = new AttestationTest();
        test.PasskeyOptions.VerifyAttestationStatement = context => ValueTask.FromResult(false);

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The attestation statement was not valid", result.Failure.Message);
    }

    [Theory]
    [InlineData(1024)]
    [InlineData(2048)]
    public async Task Fails_WhenCredentialIdIsTooLong(int length)
    {
        var test = new AttestationTest
        {
            CredentialId = RandomNumberGenerator.GetBytes(length),
        };

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("Expected the credential ID to have a length between 1 and 1023 bytes", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenCredentialIdDoesNotMatchAttestedCredentialId()
    {
        var test = new AttestationTest();
        test.AttestedCredentialDataArgs.Transform(args =>
        {
            var newCredentialId = args.CredentialId.ToArray();
            newCredentialId[0]++;
            return args with { CredentialId = newCredentialId };
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith(
            "The provided credential ID does not match the credential ID in the attested credential data",
            result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenCredentialIdAlreadyExistsForAnotherUser()
    {
        var test = new AttestationTest
        {
            DoesCredentialAlreadyExistForAnotherUser = true,
        };

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The credential is already registered for a user", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenUserIsNotPresent()
    {
        var test = new AttestationTest();
        test.AuthenticatorDataArgs.Transform(args => args with
        {
            Flags = args.Flags & ~AuthenticatorDataFlags.UserPresent,
        });

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("The authenticator data flags did not include the 'UserPresent' flag", result.Failure.Message);
    }

    [Fact]
    public async Task Fails_WhenUserIsNotVerifiedAndUserVerificationIsRequired()
    {
        var test = new AttestationTest();
        test.PasskeyOptions.UserVerificationRequirement = "required";

        var result = await test.RunAsync();

        Assert.False(result.Succeeded);
        Assert.StartsWith("User verification is required", result.Failure.Message);
    }

    [Fact]
    public async Task CanSucceed_WhenConditionallyMediatedAndUserIsNotPresentOrVerified()
    {
        var test = new AttestationTest
        {
            IsConditionallyMediated = true,
        };
        test.PasskeyOptions.UserVerificationRequirement = "required";
        test.AuthenticatorDataArgs.Transform(args => args with
        {
            Flags = args.Flags & ~(AuthenticatorDataFlags.UserPresent | AuthenticatorDataFlags.UserVerified),
        });

        var result = await test.RunAsync();

        Assert.True(result.Succeeded);
        Assert.False(result.Passkey.IsUserVerified);
    }

    [Theory]
    [InlineData("required", false, "required")]
    [InlineData("required", true, "preferred")]
    [InlineData("preferred", true, "preferred")]
    [InlineData("discouraged", true, "discouraged")]
    public async Task ReducesRequiredUserVerification_WhenConditionallyMediated(
        string configuredRequirement,
        bool isConditionallyMediated,
        string expectedRequirement)
    {
        var test = new AttestationTest
        {
            IsConditionallyMediated = isConditionallyMediated,
        };
        test.PasskeyOptions.UserVerificationRequirement = configuredRequirement;

        await test.RunAsync();

        var creationOptions = test.CreationOptionsJson.GetValueAsJsonElement();
        var userVerification = creationOptions
            .GetProperty("authenticatorSelection")
            .GetProperty("userVerification")
            .GetString();
        Assert.Equal(expectedRequirement, userVerification);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConditionalMediationRoundTripsThroughAttestationState(bool isConditionallyMediated)
    {
        var test = new AttestationTest
        {
            IsConditionallyMediated = isConditionallyMediated,
        };

        await test.RunAsync();

        var attestationState = test.AttestationStateJson.GetValueAsJsonElement();
        Assert.Equal(isConditionallyMediated, attestationState.GetProperty("isConditionallyMediated").GetBoolean());
    }

    private static void AssertInvalidCredentialPublicKey(PasskeyAttestationResult result, string expectedMessage)
    {
        Assert.False(result.Succeeded);
        Assert.Equal("The credential public key was invalid.", result.Failure.Message);
        var exception = Assert.IsType<CborContentException>(result.Failure.InnerException);
        Assert.Equal(expectedMessage, exception.Message);
    }

    private static ReadOnlyMemory<byte> TransformCredentialPublicKey(
        ReadOnlyMemory<byte> publicKey,
        int parameter,
        Action<CborWriter, IReadOnlyDictionary<int, ReadOnlyMemory<byte>>> writeValue)
    {
        var reader = new CborReader(publicKey, CborConformanceMode.Ctap2Canonical);
        var count = reader.ReadStartMap()!.Value;
        var parameters = new Dictionary<int, ReadOnlyMemory<byte>>();
        for (var i = 0; i < count; i++)
        {
            parameters.Add(reader.ReadInt32(), reader.ReadEncodedValue());
        }
        reader.ReadEndMap();
        parameters.TryAdd(parameter, ReadOnlyMemory<byte>.Empty);

        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(parameters.Count);
        foreach (var (label, value) in parameters.OrderBy(p => p.Key < 0).ThenBy(p => p.Key < 0 ? ~p.Key : p.Key))
        {
            writer.WriteInt32(label);
            if (label == parameter)
            {
                writeValue(writer, parameters);
            }
            else
            {
                writer.WriteEncodedValue(value.Span);
            }
        }
        writer.WriteEndMap();
        return writer.Encode();
    }

    private static string GetInvalidBase64UrlValue(string base64UrlValue)
    {
        var rawValue = Base64Url.DecodeFromChars(base64UrlValue);
        return Convert.ToBase64String(rawValue) + "==";
    }

    private static ReadOnlyMemory<byte> AppendDuplicateAuthData(
        ReadOnlyMemory<byte> attestationObject,
        AuthDataKeyEncoding keyEncodingKind)
    {
        ReadOnlySpan<byte> preferredKeyEncoding = [0x68, .. "authData"u8];
        ReadOnlySpan<byte> nonPreferredKeyEncoding = [0x78, 0x08, .. "authData"u8];
        ReadOnlySpan<byte> chunkedKeyEncoding = [0x7F, 0x64, .. "auth"u8, 0x64, .. "Data"u8, 0xFF];
        var keyEncoding = keyEncodingKind switch
        {
            AuthDataKeyEncoding.Preferred => preferredKeyEncoding,
            AuthDataKeyEncoding.NonPreferred => nonPreferredKeyEncoding,
            AuthDataKeyEncoding.Chunked => chunkedKeyEncoding,
            _ => throw new InvalidOperationException($"Unexpected key encoding '{keyEncodingKind}'."),
        };

        if (attestationObject.Span[0] != 0xA3)
        {
            throw new InvalidOperationException("Expected an attestation object containing a three-entry CBOR map.");
        }

        var reader = new CborReader(attestationObject);
        _ = reader.ReadStartMap();
        ReadOnlyMemory<byte> encodedAuthData = default;
        while (reader.PeekState() != CborReaderState.EndMap)
        {
            var key = reader.ReadTextString();
            if (key == "authData")
            {
                encodedAuthData = reader.ReadEncodedValue();
            }
            else
            {
                reader.SkipValue();
            }
        }

        if (encodedAuthData.IsEmpty)
        {
            throw new InvalidOperationException("Expected an attestation object containing an 'authData' value.");
        }

        var result = new byte[attestationObject.Length + keyEncoding.Length + encodedAuthData.Length];
        result[0] = 0xA4;
        attestationObject.Span[1..].CopyTo(result.AsSpan(1));
        keyEncoding.CopyTo(result.AsSpan(attestationObject.Length));
        encodedAuthData.Span.CopyTo(result.AsSpan(attestationObject.Length + keyEncoding.Length));
        return result;
    }

    private static ReadOnlyMemory<byte> UseNonPreferredAuthDataKeyEncoding(ReadOnlyMemory<byte> attestationObject)
    {
        ReadOnlySpan<byte> preferredKeyEncoding = [0x68, .. "authData"u8];
        ReadOnlySpan<byte> nonPreferredKeyEncoding = [0x78, 0x08, .. "authData"u8];
        var keyOffset = attestationObject.Span.IndexOf(preferredKeyEncoding);

        if (keyOffset < 0)
        {
            throw new InvalidOperationException("Expected an attestation object containing an 'authData' key.");
        }

        var result = new byte[attestationObject.Length + 1];
        attestationObject.Span[..keyOffset].CopyTo(result);
        nonPreferredKeyEncoding.CopyTo(result.AsSpan(keyOffset));
        attestationObject.Span[(keyOffset + preferredKeyEncoding.Length)..]
            .CopyTo(result.AsSpan(keyOffset + nonPreferredKeyEncoding.Length));
        return result;
    }

    private enum AuthDataKeyEncoding
    {
        Preferred,
        NonPreferred,
        Chunked,
    }

    private sealed class AttestationTest : PasskeyScenarioTest<PasskeyAttestationResult>
    {
        private static readonly byte[] _defaultCredentialId = [1, 2, 3, 4, 5, 6, 7, 8];
        private static readonly byte[] _defaultAaguid = new byte[16];
        private static readonly byte[] _defaultAttestationStatement = [0xA0]; // Empty CBOR map

        public IdentityPasskeyOptions PasskeyOptions { get; } = new()
        {
            UserVerificationRequirement = "preferred",
        };
        public string? UserId { get; set; } = "df0a3af4-bd65-440f-82bd-5b839e300dcd";
        public string? UserName { get; set; } = "johndoe";
        public string? UserDisplayName { get; set; } = "John Doe";
        public string? Origin { get; set; } = "https://example.com";
        public bool IsConditionallyMediated { get; set; }
        public bool DoesCredentialAlreadyExistForAnotherUser { get; set; }
        public COSEAlgorithmIdentifier Algorithm { get; set; } = COSEAlgorithmIdentifier.ES256;
        public ReadOnlyMemory<byte> CredentialId { get; set; } = _defaultCredentialId;
        public ComputedValue<AttestedCredentialDataArgs> AttestedCredentialDataArgs { get; } = new();
        public ComputedValue<AuthenticatorDataArgs> AuthenticatorDataArgs { get; } = new();
        public ComputedValue<AttestationObjectArgs> AttestationObjectArgs { get; } = new();
        public ComputedValue<ReadOnlyMemory<byte>> AttestedCredentialData { get; } = new();
        public ComputedValue<ReadOnlyMemory<byte>> AuthenticatorData { get; } = new();
        public ComputedValue<ReadOnlyMemory<byte>> AttestationObject { get; } = new();
        public ComputedJsonObject AttestationStateJson { get; } = new();
        public ComputedJsonObject CreationOptionsJson { get; } = new();
        public ComputedJsonObject ClientDataJson { get; } = new();
        public ComputedJsonObject CredentialJson { get; } = new();

        protected override async Task<PasskeyAttestationResult> RunCoreAsync()
        {
            var httpContext = new Mock<HttpContext>();
            httpContext.Setup(c => c.Request.Headers.Origin).Returns(new StringValues(Origin));

            var userManager = MockHelpers.MockUserManager<PocoUser>();

            if (DoesCredentialAlreadyExistForAnotherUser)
            {
                var existingUser = new PocoUser(userName: "existing_user");
                userManager
                    .Setup(m => m.FindByPasskeyIdAsync(It.IsAny<byte[]>()))
                    .Returns((byte[] credentialId) =>
                    {
                        if (CredentialId.Span.SequenceEqual(credentialId))
                        {
                            return Task.FromResult<PocoUser?>(existingUser);
                        }

                        return Task.FromResult<PocoUser?>(null);
                    });
            }

            var passkeyOptions = Options.Create(PasskeyOptions);
            var handler = new PasskeyHandler<PocoUser>(userManager.Object, passkeyOptions);
            var userEntity = new PasskeyUserEntity()
            {
                Id = UserId!,
                Name = UserName!,
                DisplayName = UserDisplayName!,
            };

            var creationOptionsResult = await handler.MakeCreationOptionsAsync(
                userEntity,
                IsConditionallyMediated,
                httpContext.Object);
            var creationOptionsJson = CreationOptionsJson.Compute(creationOptionsResult.CreationOptionsJson);
            var creationOptions = JsonSerializer.Deserialize(
                creationOptionsJson!,
                IdentityJsonSerializerContext.Default.PublicKeyCredentialCreationOptions)
                ?? throw new InvalidOperationException("Failed to deserialize creation options JSON.");

            var attestationState = AttestationStateJson.Compute(creationOptionsResult.AttestationState);
            var credential = CredentialKeyPair.Generate(Algorithm);
            var credentialPublicKey = credential.EncodePublicKeyCbor();
            var attestedCredentialDataArgs = AttestedCredentialDataArgs.Compute(new()
            {
                Aaguid = _defaultAaguid,
                CredentialId = CredentialId,
                CredentialPublicKey = credentialPublicKey,
            });
            var attestedCredentialData = AttestedCredentialData.Compute(MakeAttestedCredentialData(attestedCredentialDataArgs));
            var authenticatorDataArgs = AuthenticatorDataArgs.Compute(new()
            {
                SignCount = 1,
                RpIdHash = SHA256.HashData(Encoding.UTF8.GetBytes(creationOptions.Rp.Id ?? string.Empty)),
                AttestedCredentialData = attestedCredentialData,
                Flags = AuthenticatorDataFlags.UserPresent | AuthenticatorDataFlags.HasAttestedCredentialData,
            });
            var authenticatorData = AuthenticatorData.Compute(MakeAuthenticatorData(authenticatorDataArgs));
            var attestationObjectArgs = AttestationObjectArgs.Compute(new()
            {
                CborMapLength = 3, // Format, AuthenticatorData, AttestationStatement
                Format = "none",
                AuthenticatorData = authenticatorData,
                AttestationStatement = _defaultAttestationStatement,
            });
            var attestationObject = AttestationObject.Compute(MakeAttestationObject(attestationObjectArgs));
            var clientDataJson = ClientDataJson.Compute($$"""
                {
                  "challenge": {{ToBase64UrlJsonValue(creationOptions.Challenge.AsMemory())}},
                  "origin": {{ToJsonValue(Origin)}},
                  "type": "webauthn.create"
                }
                """);
            var credentialJson = CredentialJson.Compute($$"""
                {
                  "id": {{ToBase64UrlJsonValue(CredentialId)}},
                  "response": {
                    "attestationObject": {{ToBase64UrlJsonValue(attestationObject)}},
                    "clientDataJSON": {{ToBase64UrlJsonValue(clientDataJson)}},
                    "transports": [
                      "internal"
                    ]
                  },
                  "type": "public-key",
                  "clientExtensionResults": {},
                  "authenticatorAttachment": "platform"
                }
                """);
            var context = new PasskeyAttestationContext
            {
                CredentialJson = credentialJson!,
                HttpContext = httpContext.Object,
                AttestationState = attestationState,
            };

            return await handler.PerformAttestationAsync(context);
        }
    }
}
