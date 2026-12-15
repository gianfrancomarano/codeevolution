using System;
using System.Security.Cryptography;
using System.Text;

namespace CodeMasterAI.Helper;

/// <summary>
/// Helper semplice per cifrare/decifrare stringhe usando DPAPI (ProtectedData).
/// I dati cifrati vengono codificati in base64.
/// Protegge solo rispetto ad accesso diretto al file system: la decifratura è legata all'utente/host.
/// </summary>
public static class Crypto
{
    private static readonly byte[] AdditionalEntropy = Encoding.UTF8.GetBytes("CodeMasterAI-Entropy-v1");

    public static string ProtectString(string plain)
    {
        if (plain == null)
            return string.Empty;
        var bytes = Encoding.UTF8.GetBytes(plain);
        var encrypted = ProtectedData.Protect(bytes, AdditionalEntropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(encrypted);
    }

    public static string? UnprotectString(string base64Encrypted)
    {
        if (string.IsNullOrWhiteSpace(base64Encrypted))
            return null;
        try
        {
            var enc = Convert.FromBase64String(base64Encrypted);
            var dec = ProtectedData.Unprotect(enc, AdditionalEntropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(dec);
        }
        catch
        {
            return null;
        }
    }

    public static byte[] ProtectBytes(byte[] plain)
    {
        if (plain == null || plain.Length == 0)
            return Array.Empty<byte>();
        return ProtectedData.Protect(plain, AdditionalEntropy, DataProtectionScope.CurrentUser);
    }

    public static byte[]? UnprotectBytes(byte[] encrypted)
    {
        if (encrypted == null || encrypted.Length == 0)
            return null;
        try
        {
            return ProtectedData.Unprotect(encrypted, AdditionalEntropy, DataProtectionScope.CurrentUser);
        }
        catch
        {
            return null;
        }
    }
}
