using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using SkiaSharp;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor;

/// <summary>
/// Clients 11 and newer: <c>catalog-content.json</c> lists the files of the assets folder, the things are one
/// protobuf file (<c>appearances-*.dat</c>) and the sprites sit in LZMA compressed 384×384 sheets
/// (<c>sprites-*.bmp.lzma</c>). Only the catalog and the appearances are copied into the app; the sheets are
/// read when a picture needs them (from the picked folder, or from the workspace when copied there over USB)
/// and the last ones are kept in memory.
/// </summary>
public static class ModernAssets
{
    public const string CatalogFile = "catalog-content.json";

    public sealed class Entry
    {
        [JsonPropertyName("type")] public string Type { get; set; } = "";
        [JsonPropertyName("file")] public string File { get; set; } = "";
        [JsonPropertyName("spritetype")] public int SpriteType { get; set; } = -1;
        [JsonPropertyName("firstspriteid")] public int FirstSpriteId { get; set; }
        [JsonPropertyName("lastspriteid")] public int LastSpriteId { get; set; }
    }

    // sprite sizes by the catalog's "spritetype", as in the desktop editor (DatEditor.SpriteSizes)
    private static readonly (int W, int H)[] SpriteSizes =
    [
        (32, 32), (32, 64), (64, 32), (64, 64),
        (32, 96), (32, 128), (32, 192), (32, 384),
        (64, 96), (64, 128), (64, 192), (64, 384),
        (96, 32), (96, 64), (96, 96), (96, 128), (96, 192), (96, 384),
        (128, 32), (128, 64), (128, 96), (128, 128), (128, 192), (128, 384),
        (192, 32), (192, 64), (192, 96), (192, 128), (192, 192), (192, 384),
        (384, 32), (384, 64), (384, 96), (384, 128), (384, 192), (384, 384),
    ];
    private const int SheetSize = 384;

    public static List<Entry> ReadCatalog(Stream json) =>
        JsonSerializer.Deserialize<List<Entry>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];

    /// <summary>The appearances file named in a catalog.</summary>
    public static string AppearancesFile(IEnumerable<Entry> catalog) =>
        catalog.FirstOrDefault(e => e.Type.Equals("appearances", StringComparison.OrdinalIgnoreCase))?.File
        ?? throw new InvalidDataException($"{CatalogFile} names no appearances file.");

    // ---- loaded client ----

    private static Entry[] _sheets = [];
    private static Func<string, Stream?>? _open;
    public static int SpriteCount { get; private set; }

    /// <summary>The sprite sheets of a loaded catalog (they are opened as <see cref="SetOpener"/> says).</summary>
    public static void Use(List<Entry> catalog)
    {
        _sheets = catalog.Where(e => e.Type.Equals("sprite", StringComparison.OrdinalIgnoreCase) && e.LastSpriteId >= e.FirstSpriteId)
            .OrderBy(e => e.FirstSpriteId).ToArray();
        SpriteCount = _sheets.Sum(e => e.LastSpriteId - e.FirstSpriteId + 1);
        lock (Cache) { Cache.Clear(); Order.Clear(); }
    }

    /// <summary>Sets where the sheets are read from (the picked folder can come back after the client was loaded).</summary>
    public static void SetOpener(Func<string, Stream?>? open)
    {
        _open = open;
        lock (Cache) { Cache.Clear(); Order.Clear(); }
    }

    public static bool CanReadSheets => _open != null;

    // decoded sheets: sheet file -> one PNG per sprite; the oldest go first
    private const int CachedSheets = 32;
    private static readonly Dictionary<string, byte[][]> Cache = new();
    private static readonly LinkedList<string> Order = new();

    private static Entry? SheetOf(int spriteId)
    {
        int lo = 0, hi = _sheets.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            Entry e = _sheets[mid];
            if (spriteId < e.FirstSpriteId) hi = mid - 1;
            else if (spriteId > e.LastSpriteId) lo = mid + 1;
            else return e;
        }
        return null;
    }

    /// <summary>A sprite as PNG bytes, or null when it is not in the catalog or its sheet cannot be read.</summary>
    public static byte[]? SpritePng(uint spriteId)
    {
        Entry? sheet = SheetOf((int)spriteId);
        if (sheet == null) return null;
        byte[][]? tiles;
        lock (Cache)
        {
            if (Cache.TryGetValue(sheet.File, out tiles))
            {
                Order.Remove(sheet.File);
                Order.AddFirst(sheet.File);
            }
        }
        if (tiles == null)
        {
            tiles = DecodeSheet(sheet);
            if (tiles == null) return null;
            lock (Cache)
            {
                if (!Cache.ContainsKey(sheet.File))
                {
                    Cache[sheet.File] = tiles;
                    Order.AddFirst(sheet.File);
                    while (Order.Count > CachedSheets)
                    {
                        Cache.Remove(Order.Last!.Value);
                        Order.RemoveLast();
                    }
                }
            }
        }
        int index = (int)spriteId - sheet.FirstSpriteId;
        return index >= 0 && index < tiles.Length ? tiles[index] : null;
    }

    private static byte[][]? DecodeSheet(Entry sheet)
    {
        try
        {
            using Stream? source = _open?.Invoke(sheet.File);
            if (source == null) return null;
            // a document provider stream may not seek or know its length; the decoder needs both
            using var buffer = new MemoryStream();
            source.CopyTo(buffer);
            buffer.Position = 0;
            using SKBitmap bitmap = LZMA.DecompressLZMA(buffer);
            var (w, h) = sheet.SpriteType >= 0 && sheet.SpriteType < SpriteSizes.Length ? SpriteSizes[sheet.SpriteType] : SpriteSizes[0];
            int cols = SheetSize / w, rows = SheetSize / h;
            int count = Math.Min(sheet.LastSpriteId - sheet.FirstSpriteId + 1, cols * rows);
            var tiles = new byte[count][];
            for (int i = 0; i < count; i++)
            {
                using var tile = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
                using (var canvas = new SKCanvas(tile))
                {
                    canvas.Clear(SKColors.Transparent);
                    canvas.DrawBitmap(bitmap, SKRect.Create(i % cols * w, i / cols * h, w, h), SKRect.Create(0, 0, w, h));
                }
                using var image = SKImage.FromBitmap(tile);
                using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                tiles[i] = data.ToArray();
            }
            return tiles;
        }
        catch (Exception ex)
        {
            AppLog.Add($"Sprite sheet {sheet.File} could not be read: {ex.Message}");
            return null;
        }
    }

    // ---- pictures of things ----

    /// <summary>Animation phases of a frame group (modern clients keep them in the animation, not in a frame count).</summary>
    public static int Frames(SpriteInfo? info) => Math.Max(1, info?.Animation?.SpritePhase.Count ?? 1);

    // the desktop editor's DatEditor.GetSpriteIndex
    private static int SpriteIndex(SpriteInfo info, int layer, int x, int y, int z, int frame)
    {
        int index = info.Animation != null && info.Animation.SpritePhase.Count > 0 ? frame % info.Animation.SpritePhase.Count : 0;
        index = index * (int)Math.Max(1, info.PatternDepth) + z;
        index = index * (int)Math.Max(1, info.PatternHeight) + y;
        index = index * (int)Math.Max(1, info.PatternWidth) + x;
        index = index * (int)Math.Max(1, info.Layers) + layer;
        return index;
    }

    /// <summary>
    /// One position as PNG (empty when it has no sprite): pattern x (outfits: 0 north, 1 east, 2 south, 3 west) and
    /// frame of a frame group. Outfits are drawn without the colour template (layer 1), other things with all layers.
    /// </summary>
    public static byte[] RenderPng(Appearance appearance, bool outfit, int group, int x, int frame)
    {
        if (appearance.FrameGroup.Count == 0) return [];
        SpriteInfo info = appearance.FrameGroup[Math.Clamp(group, 0, appearance.FrameGroup.Count - 1)].SpriteInfo;
        if (info == null || info.SpriteId.Count == 0) return [];
        x = Math.Clamp(x, 0, (int)Math.Max(1, info.PatternWidth) - 1);
        int layers = outfit ? 1 : (int)Math.Max(1, info.Layers);

        SKBitmap? composed = null;
        try
        {
            for (int layer = 0; layer < layers; layer++)
            {
                int index = SpriteIndex(info, layer, x, 0, 0, frame);
                if (index < 0 || index >= info.SpriteId.Count) continue;
                byte[]? png = SpritePng(info.SpriteId[(int)index]);
                if (png == null) continue;
                using SKBitmap? sprite = SKBitmap.Decode(png);
                if (sprite == null) continue;
                composed ??= new SKBitmap(sprite.Width, sprite.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                using var canvas = new SKCanvas(composed);
                if (layer == 0) canvas.Clear(SKColors.Transparent);
                canvas.DrawBitmap(sprite, composed.Width - sprite.Width, composed.Height - sprite.Height);
            }
            if (composed == null) return [];
            using var image = SKImage.FromBitmap(composed);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
        finally
        {
            composed?.Dispose();
        }
    }
}
