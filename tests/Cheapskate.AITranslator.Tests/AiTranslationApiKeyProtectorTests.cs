using System.Security.Cryptography;
using Cheapskate.AITranslator.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Cheapskate.AITranslator.Tests;

public sealed class AiTranslationApiKeyProtectorTests
{
    [Fact]
    public void Encrypt_UsesRandomizedAuthenticatedCiphertextThatCanBeDecrypted()
    {
        var protector = CreateProtector(RandomNumberGenerator.GetBytes(32));

        var encrypted = protector.Encrypt("provider-api-key");
        var encryptedAgain = protector.Encrypt("provider-api-key");

        Assert.StartsWith("enc:v1:", encrypted);
        Assert.NotEqual("provider-api-key", encrypted);
        Assert.NotEqual(encrypted, encryptedAgain);
        Assert.Equal("provider-api-key", protector.Decrypt(encrypted));
    }

    [Fact]
    public void Decrypt_RejectsCiphertextProtectedWithAnotherKey()
    {
        var protector = CreateProtector(RandomNumberGenerator.GetBytes(32));
        var otherProtector = CreateProtector(RandomNumberGenerator.GetBytes(32));
        var encrypted = protector.Encrypt("provider-api-key");

        var exception = Assert.Throws<InvalidOperationException>(() => otherProtector.Decrypt(encrypted));

        Assert.Contains(AiTranslationApiKeyProtector.ConfigurationKey, exception.Message);
    }

    [Fact]
    public void TryDecrypt_ReturnsFalseForCiphertextProtectedWithAnotherKey()
    {
        var protector = CreateProtector(RandomNumberGenerator.GetBytes(32));
        var otherProtector = CreateProtector(RandomNumberGenerator.GetBytes(32));
        var encrypted = protector.Encrypt("provider-api-key");

        var decrypted = otherProtector.TryDecrypt(encrypted, out var apiKey);

        Assert.False(decrypted);
        Assert.Equal(string.Empty, apiKey);
    }

    [Fact]
    public void TryDecrypt_ReturnsDecryptedValueForValidCiphertext()
    {
        var protector = CreateProtector(RandomNumberGenerator.GetBytes(32));
        var encrypted = protector.Encrypt("provider-api-key");

        var decrypted = protector.TryDecrypt(encrypted, out var apiKey);

        Assert.True(decrypted);
        Assert.Equal("provider-api-key", apiKey);
    }

    [Fact]
    public void Constructor_RequiresBase64Encoded32ByteKey()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [AiTranslationApiKeyProtector.ConfigurationKey] = Convert.ToBase64String(new byte[16])
            })
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(() => new AiTranslationApiKeyProtector(configuration));

        Assert.Contains("32 bytes", exception.Message);
    }

    [Fact]
    public void Decrypt_RejectsUnencryptedLegacyValues()
    {
        var protector = CreateProtector(RandomNumberGenerator.GetBytes(32));

        var exception = Assert.Throws<InvalidOperationException>(() => protector.Decrypt("legacy-plaintext-key"));

        Assert.Contains("Re-enter", exception.Message);
    }

    private static AiTranslationApiKeyProtector CreateProtector(byte[] key)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [AiTranslationApiKeyProtector.ConfigurationKey] = Convert.ToBase64String(key)
            })
            .Build();
        return new AiTranslationApiKeyProtector(configuration);
    }
}
