using Avalonia;
using Avalonia.Media;

namespace BatteryNotifier.Avalonia.Utils;

/// <summary>Shared lookups for app resources.</summary>
public static class ResourceHelper
{
    /// <summary>Resolves a <see cref="Geometry"/> resource by key from app + merged dictionaries.</summary>
    public static Geometry? ResolveGeometry(string key)
    {
        var app = Application.Current;
        if (app?.Resources.TryGetResource(key, null, out var res) == true && res is Geometry geo)
            return geo;

        foreach (var dict in app?.Resources.MergedDictionaries ?? [])
            if (dict.TryGetResource(key, null, out var r) && r is Geometry g)
                return g;

        return null;
    }
}
