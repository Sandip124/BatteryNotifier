using System;

namespace BatteryNotifier.Avalonia.Services;

internal static class PlatformHelper
{
    public static string SanitizeExternalText(string input, int maxLength = 100)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        var chars = new char[Math.Min(input.Length, maxLength)];
        int j = 0;
        for (int i = 0; i < input.Length && j < chars.Length; i++)
        {
            if (!char.IsControl(input[i]))
                chars[j++] = input[i];
        }
        return new string(chars, 0, j);
    }
}
