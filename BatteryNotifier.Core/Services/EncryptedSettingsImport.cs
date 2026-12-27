using System.Security.Cryptography;

namespace BatteryNotifier.Core.Services;

// Compat: app 4.2.1 and earlier encrypted the settings. Delete this class and the ProtectedData package when
// they are out of use.
internal static class EncryptedSettingsImport
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    internal static byte[] Decrypt(byte[] file, string settingsDirectory)
    {
        var keyPath = Path.Combine(settingsDirectory, ".settings.key");
#if WINDOWS
        // Compat: older Windows versions used the key file too. Later ones deleted it and used DPAPI.
        if (OperatingSystem.IsWindows() && !File.Exists(keyPath))
            return ProtectedData.Unprotect(file, null, DataProtectionScope.CurrentUser);
#endif
        // Compat: the file holds the nonce, the tag, then the ciphertext.
        var data = file.AsSpan();
        var json = new byte[Math.Max(0, data.Length - NonceSize - TagSize)];
        using var aes = new AesGcm(File.ReadAllBytes(keyPath), TagSize);
        aes.Decrypt(data[..NonceSize], data[(NonceSize + TagSize)..], data.Slice(NonceSize, TagSize), json);
        return json;
    }
}
