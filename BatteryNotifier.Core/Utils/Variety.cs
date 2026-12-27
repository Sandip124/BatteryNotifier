namespace BatteryNotifier.Core.Utils;

public static class Variety
{
    private static int _rotation;

    public static int NextIndex(int count) =>
        count <= 1 ? 0 : (int)((uint)Interlocked.Increment(ref _rotation) % (uint)count);

    public static T Pick<T>(IReadOnlyList<T> items) => items[NextIndex(items.Count)];
}
