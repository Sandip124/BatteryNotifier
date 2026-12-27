using System.Security.Cryptography;

namespace BatteryNotifier.Core.Services;

/// <summary>
/// Reads the settings file of app 4.2.1 and earlier, which was encrypted, so an upgrade keeps the
/// user's alerts. The next save writes plain JSON. Delete this once those versions are out of use,
/// together with the ProtectedData package.
/// </summary>
internal static class EncryptedSettingsImport
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    internal static byte[] Decrypt(byte[] file, string settingsDirectory)
    {
        var keyPath = Path.Combine(settingsDirectory, ".settings.key");
#if WINDOWS
        // Older Windows versions used the key file too; later ones deleted it and used DPAPI.
        if (!File.Exists(keyPath))
            return ProtectedData.Unprotect(file, null, DataProtectionScope.CurrentUser);
#endif
        // Layout: nonce, tag, ciphertext.
        var data = file.AsSpan();
        var json = new byte[Math.Max(0, data.Length - NonceSize - TagSize)];
        using var aes = new AesGcm(File.ReadAllBytes(keyPath), TagSize);
        aes.Decrypt(data[..NonceSize], data[(NonceSize + TagSize)..], data.Slice(NonceSize, TagSize), json);
        return json;
    }
}
