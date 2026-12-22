using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace Cheapskate.AITranslator.Services;

public sealed class AiTranslationApiKeyProtector
{
    public const string ConfigurationKey = "CheapskateAiTranslator:EncryptionKey";

    private const string EncryptedPrefix = "enc:v1:";
    private const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private static readonly byte[] AssociatedData = Encoding.UTF8.GetBytes("Cheapskate.AITranslator.ApiKey.v1");
    private readonly byte[] _key;

    public AiTranslationApiKeyProtector(IConfiguration configuration)
    {
        var configuredKey = configuration[ConfigurationKey];
        if (string.IsNullOrWhiteSpace(configuredKey))
        {
            throw new InvalidOperationException(
                $"The required configuration value '{ConfigurationKey}' is missing. Supply a Base64-encoded 32-byte encryption key through protected runtime configuration.");
        }

        try
        {
            _key = Convert.FromBase64String(configuredKey);
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException(
                $"The configuration value '{ConfigurationKey}' must be Base64 encoded.",
                exception);
        }

        if (_key.Length != KeySize)
        {
            throw new InvalidOperationException(
                $"The configuration value '{ConfigurationKey}' must decode to exactly {KeySize} bytes.");
        }
    }

    public string Encrypt(string? apiKey)
    {
        if (string.IsNullOrEmpty(apiKey))
            return string.Empty;

        var plaintext = Encoding.UTF8.GetBytes(apiKey);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSize];
        try
        {
            using var aes = new AesGcm(_key, TagSize);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, AssociatedData);

            var payload = new byte[NonceSize + TagSize + ciphertext.Length];
            nonce.CopyTo(payload, 0);
            tag.CopyTo(payload, NonceSize);
            ciphertext.CopyTo(payload, NonceSize + TagSize);
            return EncryptedPrefix + Convert.ToBase64String(payload);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public string Decrypt(string? protectedApiKey)
    {
        if (string.IsNullOrEmpty(protectedApiKey))
            return string.Empty;

        if (!protectedApiKey.StartsWith(EncryptedPrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "A saved AI provider API key is not encrypted. Re-enter that provider's configuration.");
        }

        byte[] payload;
        try
        {
            payload = Convert.FromBase64String(protectedApiKey[EncryptedPrefix.Length..]);
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException("A saved AI provider API key has invalid encrypted data.", exception);
        }

        if (payload.Length < NonceSize + TagSize)
            throw new InvalidOperationException("A saved AI provider API key has incomplete encrypted data.");

        var plaintext = new byte[payload.Length - NonceSize - TagSize];
        try
        {
            using var aes = new AesGcm(_key, TagSize);
            aes.Decrypt(
                payload.AsSpan(0, NonceSize),
                payload.AsSpan(NonceSize + TagSize),
                payload.AsSpan(NonceSize, TagSize),
                plaintext,
                AssociatedData);
            return Encoding.UTF8.GetString(plaintext);
        }
        catch (CryptographicException exception)
        {
            throw new InvalidOperationException(
                $"Could not decrypt a saved AI provider API key. Verify that '{ConfigurationKey}' matches the key used to encrypt it, or re-enter the provider configuration.",
                exception);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public bool TryDecrypt(string? protectedApiKey, out string apiKey)
    {
        try
        {
            apiKey = Decrypt(protectedApiKey);
            return true;
        }
        catch (InvalidOperationException)
        {
            apiKey = string.Empty;
            return false;
        }
    }
}
