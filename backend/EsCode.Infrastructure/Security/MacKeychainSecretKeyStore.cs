using System.Diagnostics;
using System.Security.Cryptography;

namespace EsCode.Infrastructure.Security;

/// <summary>
/// Master key as a generic password in the macOS Keychain, through the system <c>security</c> tool. The key is
/// written over the tool's standard input, never on a command line, so it does not show up in process listings.
/// </summary>
public sealed class MacKeychainSecretKeyStore : ISecretKeyStore
{
    public const string ServiceName = "EsCode.SecretMasterKey";
    private const string Account = "master-key";
    private const string SecurityTool = "/usr/bin/security";
    private const int KeySize = 32;
    private const int ItemNotFound = 44;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly string _service;
    private readonly string? _keychainPath;
    private readonly object _gate = new();
    private byte[]? _key;
    private bool _unavailable;

    /// <param name="keychainPath">A specific keychain file; <c>null</c> for the user's default keychain.</param>
    /// <param name="service">Service name of the item; tests use their own.</param>
    public MacKeychainSecretKeyStore(string? keychainPath = null, string service = ServiceName)
    {
        if (keychainPath?.Contains('"') == true || service.Contains('"'))
        {
            throw new ArgumentException("Keychain path and service name must not contain quotes.");
        }

        _keychainPath = keychainPath;
        _service = service;
    }

    public string Tag => "keychain";

    public byte[]? GetOrCreateKey()
    {
        lock (_gate)
        {
            if (_key is not null || _unavailable)
            {
                return _key;
            }

            try
            {
                _key = Find(out var notFound);
                if (_key is null && notFound)
                {
                    // If another process added the item first, the add fails and Find returns their key.
                    Add(RandomNumberGenerator.GetBytes(KeySize));
                    _key = Find(out _);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                _key = null;
            }

            // Remember a failure for this process: a locked or missing keychain would otherwise stall every call.
            _unavailable = _key is null;
            return _key;
        }
    }

    private byte[]? Find(out bool notFound)
    {
        var args = new List<string> { "find-generic-password", "-s", _service, "-a", Account, "-w" };
        if (_keychainPath is not null) args.Add(_keychainPath);

        var (exitCode, output) = Run(args, input: null);
        notFound = exitCode == ItemNotFound;
        if (exitCode != 0)
        {
            return null;
        }

        try
        {
            var key = Convert.FromHexString(output.Trim());
            return key.Length == KeySize ? key : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private void Add(byte[] key)
    {
        var target = _keychainPath is null ? string.Empty : $" \"{_keychainPath}\"";
        var command = $"add-generic-password -s \"{_service}\" -a \"{Account}\" -w {Convert.ToHexString(key)}{target}\n";
        Run(["-i"], command);
    }

    private static (int ExitCode, string Output) Run(IEnumerable<string> args, string? input)
    {
        if (!OperatingSystem.IsMacOS() || !File.Exists(SecurityTool))
        {
            return (-1, string.Empty);
        }

        var psi = new ProcessStartInfo(SecurityTool)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("security tool did not start");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (input is not null) process.StandardInput.Write(input);
        process.StandardInput.Close();

        if (!process.WaitForExit(Timeout))
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            return (-1, string.Empty);
        }

        stderr.Wait(Timeout);
        return (process.ExitCode, stdout.Wait(Timeout) ? stdout.Result : string.Empty);
    }
}
