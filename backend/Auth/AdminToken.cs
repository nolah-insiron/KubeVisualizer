using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace KubeVisualizer.Api.Auth;

/// <summary>
/// The single admin token, read once from configuration (<c>Auth:Token</c>, env var
/// <c>Auth__Token</c>). The app never generates or stores it. When it is missing or too
/// short the app fails closed: nothing matches, so nobody can log in.
/// </summary>
public sealed class AdminToken
{
    public const int MinLength = 20;

    private readonly byte[]? _hash;

    public AdminToken(IConfiguration configuration)
    {
        var token = configuration["Auth:Token"]?.Trim();
        if (token is { Length: >= MinLength })
        {
            var bytes = Encoding.UTF8.GetBytes(token);
            _hash = SHA256.HashData(bytes);
            CookieKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, bytes, 32, info: "kube-visualizer session cookie"u8.ToArray());
        }
        else
        {
            CookieKey = RandomNumberGenerator.GetBytes(32);
        }
    }

    public bool IsConfigured => _hash is not null;

    /// <summary>
    /// Key the session cookie is encrypted with. Derived from the token, so sessions
    /// survive a restart without any key storage, and rotating the token invalidates
    /// every existing session.
    /// </summary>
    public byte[] CookieKey { get; }

    /// <summary>Constant-time comparison (both sides hashed to the same length first).</summary>
    public bool Matches(string? candidate) =>
        _hash is not null
        && candidate is not null
        && CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(candidate.Trim())), _hash);
}

/// <summary>
/// AES-GCM with a fixed key, in the shape cookie authentication expects. Replaces the
/// default Data Protection key ring, which would need writable, persistent storage
/// (the container's root filesystem is read-only) to keep sessions across restarts.
/// </summary>
public sealed class FixedKeyDataProtector(byte[] key) : IDataProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public IDataProtector CreateProtector(string purpose) => this;

    public byte[] Protect(byte[] plaintext)
    {
        var output = new byte[NonceSize + plaintext.Length + TagSize];
        var nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plaintext, output.AsSpan(NonceSize, plaintext.Length), output.AsSpan(NonceSize + plaintext.Length));
        return output;
    }

    public byte[] Unprotect(byte[] protectedData)
    {
        if (protectedData.Length < NonceSize + TagSize) throw new CryptographicException("Malformed payload.");
        var plaintext = new byte[protectedData.Length - NonceSize - TagSize];
        using var aes = new AesGcm(key, TagSize);
        // Throws when the payload was tampered with or encrypted under another key.
        aes.Decrypt(
            protectedData.AsSpan(0, NonceSize),
            protectedData.AsSpan(NonceSize, plaintext.Length),
            protectedData.AsSpan(NonceSize + plaintext.Length),
            plaintext);
        return plaintext;
    }
}
