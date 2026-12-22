namespace SpaceShift.Core.DiskMap;

/// <summary>A block on the map, in pixels. Folders with <see cref="Header"/> &gt; 0 show their name in a strip of that height.</summary>
public readonly record struct TreemapTile(DiskNode Node, int X, int Y, int Width, int Height, int Header, bool IsLeaf);

/// <summary>
/// Lays a folder out as nested blocks whose areas follow the space they take ("squarified": as close to
/// squares as possible, so they are easy to see and point at).
/// </summary>
public sealed class Treemap
{
    private readonly int[] _tileAt;

    private Treemap(int width, int height, List<TreemapTile> tiles, int[] tileAt)
    {
        (Width, Height, Tiles, _tileAt) = (width, height, tiles, tileAt);
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>Folders come before what is in them.</summary>
    public IReadOnlyList<TreemapTile> Tiles { get; }

    /// <summary>The innermost block at a pixel, or null outside the map.</summary>
    public TreemapTile? At(int x, int y) =>
        x < 0 || y < 0 || x >= Width || y >= Height || Tiles.Count == 0 ? null : Tiles[_tileAt[y * Width + x]];

    /// <param name="scale">Screen scale (1.5 at 150%), so names and edges keep their size.</param>
    public static Treemap Layout(DiskNode top, int width, int height, double scale = 1, CancellationToken ct = default)
    {
        var tiles = new List<TreemapTile>();
        var tileAt = new int[Math.Max(0, width) * Math.Max(0, height)];
        if (width <= 0 || height <= 0) return new Treemap(0, 0, tiles, []);

        int header = (int)Math.Round(17 * scale), edge = Math.Max(1, (int)Math.Round(scale));
        int minHeaderWidth = (int)(48 * scale), minHeaderHeight = header * 2, minInside = Math.Max(3, (int)(4 * scale));

        var pending = new Stack<(DiskNode Node, int X, int Y, int W, int H)>();
        pending.Push((top, 0, 0, width, height));
        while (pending.TryPop(out var at))
        {
            ct.ThrowIfCancellationRequested();
            var (node, x, y, w, h) = at;
            bool open = node.IsFolder && node.Bytes > 0 && w >= minInside && h >= minInside;
            int strip = open && w >= minHeaderWidth && h >= minHeaderHeight ? header : 0;
            int index = tiles.Count;
            tiles.Add(new TreemapTile(node, x, y, w, h, strip, !open));
            for (int row = y; row < y + h; row++) tileAt.AsSpan(row * width + x, w).Fill(index);
            if (!open) continue;

            // An edge only where there's room for it, so small folders don't turn into frames.
            int pad = strip > 0 ? edge : 0;
            var (ix, iy, iw, ih) = (x + pad, y + strip + (strip > 0 ? 0 : pad), w - 2 * pad, h - strip - pad);
            foreach (var (child, cx, cy, cw, ch) in Squarify(node.Items, node.Bytes, ix, iy, iw, ih))
                pending.Push((child, cx, cy, cw, ch));
        }
        return new Treemap(width, height, tiles, tileAt);
    }

    /// <summary>Splits a rectangle among items (biggest first). Items too small for a pixel are left out; their space shows the folder.</summary>
    internal static List<(DiskNode Node, int X, int Y, int W, int H)> Squarify(DiskNode[] items, long total, int x, int y, int w, int h)
    {
        var placed = new List<(DiskNode, int, int, int, int)>();
        if (total <= 0 || w <= 0 || h <= 0) return placed;
        double left = x, topEdge = y, width = w, height = h, perByte = (double)w * h / total;
        int next = 0;
        while (next < items.Length && width > 0.5 && height > 0.5)
        {
            if (items[next].Bytes * perByte < 0.5) break; // Sorted, so the rest are smaller still.
            double side = Math.Min(width, height);
            // Add items to this row for as long as that makes its blocks squarer.
            double sum = 0, worst = double.MaxValue, biggest = items[next].Bytes * perByte;
            int end = next;
            while (end < items.Length)
            {
                double area = items[end].Bytes * perByte;
                if (area <= 0) break;
                double with = sum + area, ratio = Math.Max(side * side * biggest / (with * with), with * with / (side * side * area));
                if (ratio > worst) break;
                (sum, worst) = (with, ratio);
                end++;
            }
            double thick = sum / side, along = 0;
            bool column = width >= height;
            for (; next < end; next++)
            {
                double length = items[next].Bytes * perByte / thick;
                var (rx, ry, rw, rh) = column ? (left, topEdge + along, thick, length) : (left + along, topEdge, length, thick);
                along += length;
                // Rounding both edges the same way everywhere leaves no gaps and no overlaps.
                int x1 = Snap(rx, x, w), y1 = Snap(ry, y, h), x2 = Snap(rx + rw, x, w), y2 = Snap(ry + rh, y, h);
                if (x2 > x1 && y2 > y1) placed.Add((items[next], x1, y1, x2 - x1, y2 - y1));
            }
            if (column) (left, width) = (left + thick, width - thick);
            else (topEdge, height) = (topEdge + thick, height - thick);
        }
        return placed;

        static int Snap(double value, int start, int size) => Math.Clamp((int)Math.Round(value), start, start + size);
    }

    // ---- drawing

    private const int Background = 0x454545, Header = 0x2B2B2B; // The background shows where files are too small to draw.

    /// <summary>
    /// Draws the map as BGRA pixels, each block shaded like a small cushion so neighbours of one colour stay apart.
    /// </summary>
    /// <param name="colorOf">0xRRGGBB for a block.</param>
    /// <param name="isDimmed">Blocks to fade, when one file type is picked out.</param>
    public byte[] Draw(Func<DiskNode, int> colorOf, Func<DiskNode, bool>? isDimmed = null, CancellationToken ct = default)
    {
        var pixels = new byte[Width * Height * 4];
        // Blocks never overlap except a folder with what is inside it, and those go first.
        foreach (var tile in Tiles)
            if (!tile.IsLeaf) FillFolder(pixels, tile);
        Parallel.For(0, Tiles.Count, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 8) }, i =>
        {
            var tile = Tiles[i];
            if (tile.IsLeaf) FillCushion(pixels, tile, colorOf(tile.Node), isDimmed?.Invoke(tile.Node) == true ? 0.22 : 1);
        });
        return pixels;
    }

    private void FillFolder(byte[] pixels, TreemapTile tile)
    {
        for (int y = tile.Y; y < tile.Y + tile.Height; y++)
        {
            int color = y < tile.Y + tile.Header ? Header : Background;
            for (int x = tile.X; x < tile.X + tile.Width; x++) Set(pixels, x, y, color, 1);
        }
    }

    private void FillCushion(byte[] pixels, TreemapTile tile, int color, double dim)
    {
        const double Bulge = 0.85, LightX = -0.41, LightY = -0.41, LightZ = 0.815, Ambient = 0.35;
        for (int y = 0; y < tile.Height; y++)
        {
            double ny = tile.Height < 3 ? 0 : ((y + 0.5) * 2 / tile.Height - 1) * Bulge;
            for (int x = 0; x < tile.Width; x++)
            {
                double nx = tile.Width < 3 ? 0 : ((x + 0.5) * 2 / tile.Width - 1) * Bulge;
                double light = Math.Max(0, (nx * LightX + ny * LightY + LightZ) / Math.Sqrt(nx * nx + ny * ny + 1));
                Set(pixels, tile.X + x, tile.Y + y, color, (Ambient + (1 - Ambient) * light) * dim);
            }
        }
    }

    private void Set(byte[] pixels, int x, int y, int color, double light)
    {
        int at = (y * Width + x) * 4;
        pixels[at] = (byte)((color & 0xFF) * light);
        pixels[at + 1] = (byte)(((color >> 8) & 0xFF) * light);
        pixels[at + 2] = (byte)(((color >> 16) & 0xFF) * light);
        pixels[at + 3] = 255;
    }
}
