namespace SpaceShift.Core;

/// <summary>Formats byte counts for people: 16.4 GB.</summary>
public static class Bytes
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    public static string Format(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double value = bytes;
        int unit = 0;
        while (value >= 1000 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:0.0} {Units[unit]}";
    }

    public static string Format(long? bytes) => bytes is null ? "—" : Format(bytes.Value);
}

/// <summary>Reports progress on the calling thread, in order (unlike Progress&lt;T&gt;).</summary>
public sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
