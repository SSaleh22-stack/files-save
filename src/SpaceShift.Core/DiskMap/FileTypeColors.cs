namespace SpaceShift.Core.DiskMap;

/// <summary>Gives the file types that take the most space a colour each; the rest are grey.</summary>
public sealed class FileTypeColors
{
    public const int Other = 0x7D7D7D, Folder = 0x5A5A5A, Hidden = 0x4A4F57, Recycled = 0x6A5A48;

    // Far apart in hue, and in turn lighter and darker, so neighbours in the list are easy to tell apart.
    private static readonly int[] Palette =
    [
        0xE07B28, 0x3E8EDE, 0x3FAE5A, 0xB658D6, 0xE3C22F, 0xD9455F, 0x2BB5B0, 0x8A7BF0,
        0xA5C93B, 0xE86FB4, 0x9C6B3F, 0x6FC3F5, 0x2F7F56, 0xF2A07B, 0x7A3FA0, 0xC9B37E,
    ];

    private readonly Dictionary<string, int> _colors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> _bySpan;

    public FileTypeColors(IEnumerable<FileTypeTotal> biggestFirst)
    {
        foreach (var (type, color) in biggestFirst.Zip(Palette)) _colors[type.Extension] = color;
        _bySpan = _colors.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    public int Of(string extension) => _colors.GetValueOrDefault(extension, Other);

    public int Of(DiskNode node) => node.Kind switch
    {
        DiskNodeKind.Folder => Folder,
        DiskNodeKind.Hidden => Hidden,
        DiskNodeKind.Recycled => Recycled,
        _ => _bySpan.TryGetValue(DiskScanner.ExtensionOf(node.Name), out int color) ? color : Other,
    };
}
