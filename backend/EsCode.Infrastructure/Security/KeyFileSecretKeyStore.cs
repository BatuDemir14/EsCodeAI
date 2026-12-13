using System.Security.Cryptography;

namespace EsCode.Infrastructure.Security;

/// <summary>
/// Master key in a file only its owner can read (mode 0600). Used on Linux, and on macOS when the Keychain is
/// not available. The file is created atomically, so two processes starting together end up with the same key.
/// </summary>
public sealed class KeyFileSecretKeyStore : ISecretKeyStore
{
    public const string FileName = "secret-master.key";
    private const int KeySize = 32;
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private readonly string _path;
    private readonly object _gate = new();
    private byte[]? _key;

    public KeyFileSecretKeyStore(string directory)
    {
        _path = Path.Combine(directory, FileName);
    }

    public string Tag => "file";

    public byte[]? GetOrCreateKey()
    {
        lock (_gate)
        {
            try
            {
                return _key ??= Read() ?? Create();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    private byte[]? Read()
    {
        if (!File.Exists(_path))
        {
            return null;
        }

        if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(_path) != OwnerOnly)
        {
            File.SetUnixFileMode(_path, OwnerOnly);
        }

        var key = File.ReadAllBytes(_path);
        // A file of the wrong size is not ours to overwrite: refuse rather than orphan existing ciphertexts.
        return key.Length == KeySize ? key : throw new IOException($"Unexpected key file size: {_path}");
    }

    private byte[] Create()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = $"{_path}.{Guid.NewGuid():N}.tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = OwnerOnly;
        }

        try
        {
            using (var stream = new FileStream(temp, options))
            {
                stream.Write(RandomNumberGenerator.GetBytes(KeySize));
            }

            try
            {
                File.Move(temp, _path, overwrite: false);
            }
            catch (IOException) when (File.Exists(_path))
            {
                // Another process created the key first; use theirs.
            }
        }
        finally
        {
            File.Delete(temp);
        }

        return Read() ?? throw new IOException($"Key file disappeared: {_path}");
    }
}
