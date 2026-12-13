namespace EsCode.Infrastructure.Security;

/// <summary>Holds the random 256-bit master key that encrypts stored secrets on macOS and Linux.</summary>
public interface ISecretKeyStore
{
    /// <summary>Short name written into each ciphertext so it can be decrypted with the store that produced it.</summary>
    string Tag { get; }

    /// <summary>Returns the key, creating it on first use; <c>null</c> when this store cannot be used right now.</summary>
    byte[]? GetOrCreateKey();
}
