using System.Security.Cryptography;
using System.Text;
using Ancorhash.Infrastructure.Configuration;
using Ancorhash.Infrastructure.Security;
using Ancorhash.Tests.Fakes;
using Microsoft.Extensions.Options;

namespace Ancorhash.Tests.Infrastructure;

/// <summary>
/// Le chiavi API: la configurazione degli hash, validata all'avvio, e il confronto
/// dello SHA-256 della chiave presentata con quegli hash.
/// </summary>
public sealed class ApiKeyValidationTests
{
    private readonly ApiKeyOptionsValidator _optionsValidator = new();

    [Fact]
    public void TheSampleKeyHashesAsTheReadmeCommandsSay()
    {
        // Lo stesso hash di printf '%s' "$API_KEY" | openssl dgst -sha256 -r.
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(TestApiKeys.Key)));

        Assert.Equal(TestApiKeys.Hash, hash);
    }

    [Fact]
    public void AConfiguredKey_IsValid_AndItsIdIsTheStartOfItsHash()
    {
        var validator = TestApiKeys.Validator();

        Assert.True(validator.TryValidate(TestApiKeys.Key, out var keyId));
        Assert.Equal(TestApiKeys.Id, keyId);
        Assert.True(validator.TryValidate(TestApiKeys.OtherKey, out var otherId));
        Assert.Equal(TestApiKeys.OtherHash[..Sha256ApiKeyValidator.KeyIdLength], otherId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(TestApiKeys.Hash)]
    [InlineData(" " + TestApiKeys.Key)]
    [InlineData(TestApiKeys.Key + "\n")]
    [InlineData("AHK_B63441D0928A8B62DF5D2C7027AE1AB65897C16574DBAF424DB7C48C216AEA81")]
    public void AnythingElse_IsNotValid(string? apiKey)
    {
        Assert.False(TestApiKeys.Validator().TryValidate(apiKey, out var keyId));
        Assert.Null(keyId);
    }

    [Fact]
    public void TheKeyIsHashedAsUtf8()
    {
        // printf '%s' 'chiave-però-€' | openssl dgst -sha256 -r
        const string Hash = "17ced58753cd6e54698c9d4067d6b8b3b28c5cc66f72a62b2c9e495ff1af6eef";
        var validator = new Sha256ApiKeyValidator(Options.Create(new ApiKeyOptions { KeyHashes = Hash }));

        Assert.True(validator.TryValidate("chiave-però-€", out _));
    }

    [Theory]
    [InlineData(TestApiKeys.Hash + "," + TestApiKeys.OtherHash)]
    [InlineData(TestApiKeys.Hash + ", " + TestApiKeys.OtherHash)]
    [InlineData(TestApiKeys.Hash + "\n" + TestApiKeys.OtherHash + "\n")]
    [InlineData(TestApiKeys.Hash + ";" + TestApiKeys.OtherHash + "," + TestApiKeys.Hash)]
    [InlineData("79C8C3FA9928A777ED572E3B3BCBCFDDD9816EEF009DBDB9C3129E1976EB4CBB," + TestApiKeys.OtherHash)]
    public void HashesSeparatedByCommasOrWhitespace_InAnyCase_AreValidAndAccepted(string keyHashes)
    {
        var options = new ApiKeyOptions { KeyHashes = keyHashes };
        var validator = new Sha256ApiKeyValidator(Options.Create(options));

        Assert.True(_optionsValidator.Validate(null, options).Succeeded);
        Assert.True(validator.TryValidate(TestApiKeys.Key, out var keyId));
        Assert.Equal(TestApiKeys.Id, keyId);
        Assert.True(validator.TryValidate(TestApiKeys.OtherKey, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" , ")]
    public void NoHashes_FailsAtStartup(string? keyHashes)
    {
        var result = _optionsValidator.Validate(null, new ApiKeyOptions { KeyHashes = keyHashes });

        Assert.True(result.Failed);
        Assert.Contains("Api:KeyHashes", result.FailureMessage);
        Assert.Contains("Api--KeyHashes", result.FailureMessage);
    }

    [Theory]
    [InlineData(TestApiKeys.Key)]
    [InlineData("0x" + TestApiKeys.Hash)]
    [InlineData("79c8c3fa9928a777ed572e3b3bcbcfddd9816eef009dbdb9c3129e1976eb4cb")]
    [InlineData("79c8c3fa9928a777ed572e3b3bcbcfddd9816eef009dbdb9c3129e1976eb4cbg")]
    public void AnEntryThatIsNotASha256_FailsAtStartup_NamingItsPositionButNotItsValue(string entry)
    {
        var result = _optionsValidator.Validate(
            null, new ApiKeyOptions { KeyHashes = $"{TestApiKeys.OtherHash},{entry}" });

        Assert.True(result.Failed);
        var failure = Assert.Single(result.Failures!);
        Assert.Contains("voce 2", failure);
        Assert.DoesNotContain(entry, failure);
        Assert.DoesNotContain(entry[..8], failure);
    }

    [Fact]
    public void AKeyPastedInPlaceOfItsHash_IsNotEchoedInTheStartupError()
    {
        var result = _optionsValidator.Validate(null, new ApiKeyOptions { KeyHashes = TestApiKeys.Key });

        Assert.True(result.Failed);
        Assert.DoesNotContain("ahk_", result.FailureMessage);
        Assert.Contains("hash della chiave, non la chiave", result.FailureMessage);
    }
}
