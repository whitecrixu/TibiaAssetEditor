using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Media.Imaging;
using SkiaSharp;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor
{
    /// <summary>List and header pictures of creatures (monsters, NPCs) from the client loaded in the main window.</summary>
    public static class OutfitPreview
    {
        /// <summary>
        /// The whole outfit facing south in the given colours; on legacy clients its colour mask (layer 1) is painted,
        /// elsewhere the first sprite is used.
        /// </summary>
        public static Bitmap? Outfit(Appearance outfit, int head, int body, int legs, int feet) =>
            ToBitmap(OutfitPng(outfit, head, body, legs, feet));

        /// <summary>The whole object on legacy clients (items used as a creature's look), else its first sprite.</summary>
        public static Bitmap? Item(Appearance item) => ToBitmap(ItemPng(item));

        /// <summary>PNG bytes of <see cref="Outfit"/>, or null when the outfit has no picture.</summary>
        public static byte[]? OutfitPng(Appearance outfit, int head, int body, int legs, int feet) =>
            LegacyOutfitPng(outfit, head, body, legs, feet) ?? FirstSpritePng(outfit);

        /// <summary>PNG bytes of <see cref="Item"/>, or null when the object has no picture.</summary>
        public static byte[]? ItemPng(Appearance item)
        {
            if (MainWindow.LegacyClient && MainWindow.MainSprStorage != null && item.FrameGroup.Count > 0)
            {
                try
                {
                    var png = LegacyAppearance.GetObjectImage(item, MainWindow.MainSprStorage, 0, 0, 0, 0, 0, -1).ToArray();
                    if (png.Length > 0)
                        return png;
                }
                catch
                {
                    // fall back to the first sprite
                }
            }
            return FirstSpritePng(item);
        }

        private static byte[]? LegacyOutfitPng(Appearance outfit, int head, int body, int legs, int feet)
        {
            if (!MainWindow.LegacyClient || MainWindow.MainSprStorage == null || outfit.FrameGroup.Count == 0)
                return null;
            try
            {
                var info = outfit.FrameGroup[0].SpriteInfo;
                // legacy sprite info: PatternX = directions, PatternLayers = base + colour mask
                int south = info.PatternX > 0 ? (int)(2 % info.PatternX) : 0;
                using var figure = SKBitmap.Decode(LegacyAppearance.GetObjectImage(outfit, MainWindow.MainSprStorage, 0, south, 0, 0, 0, 0).ToArray());
                if (figure == null)
                    return null;
                if (info.PatternLayers > 1)
                {
                    using var mask = SKBitmap.Decode(LegacyAppearance.GetObjectImage(outfit, MainWindow.MainSprStorage, 0, south, 0, 0, 0, 1).ToArray());
                    if (mask != null)
                        Utils.ColorizeOutfit(mask, figure, Utils.GetOutfitColor(head), Utils.GetOutfitColor(body),
                            Utils.GetOutfitColor(legs), Utils.GetOutfitColor(feet));
                }
                using var image = SKImage.FromBitmap(figure);
                using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                return png.ToArray();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Every position of a creature on a legacy client, as files for a folder: each frame of each frame group and
        /// direction (<c>walk_south_3.png</c>), an animated GIF per group and direction with more than one frame
        /// (<c>walk_south.gif</c>) and <c>sheet.png</c> (a row per group and direction, a column per frame).
        /// Outfits are painted in the given colours; an object (<paramref name="outfit"/> false) has no directions.
        /// Empty when the client is not legacy or the appearance has no sprites.
        /// </summary>
        public static Dictionary<string, byte[]> AllPositions(Appearance a, bool outfit, int head, int body, int legs, int feet)
        {
            var files = new Dictionary<string, byte[]>();
            if (!MainWindow.LegacyClient || MainWindow.MainSprStorage == null || a.FrameGroup.Count == 0)
                return files;
            var colours = (Utils.GetOutfitColor(head), Utils.GetOutfitColor(body), Utils.GetOutfitColor(legs), Utils.GetOutfitColor(feet));
            var rows = new List<List<SKBitmap>>();
            try
            {
                for (int g = 0; g < a.FrameGroup.Count; g++)
                {
                    var info = a.FrameGroup[g].SpriteInfo;
                    if (info == null) continue;
                    string group = a.FrameGroup.Count == 1 ? "" : (a.FrameGroup.Count == 2 ? (g == 0 ? "idle_" : "walk_") : $"group{g}_");
                    int dirs = outfit ? Math.Max(1, (int)info.PatternX) : 1;
                    int frames = Math.Max(1, (int)info.PatternFrames);
                    for (int d = 0; d < dirs; d++)
                    {
                        string dir = outfit ? (dirs == 4 ? DirectionNames[d] : $"x{d}") : "frame";
                        string name = outfit ? group + dir : group.TrimEnd('_');
                        if (name.Length == 0) name = "frame";
                        var row = new List<SKBitmap>();
                        for (int f = 0; f < frames; f++)
                        {
                            SKBitmap? bmp = RenderFrame(a, outfit, colours, g, d, f);
                            if (bmp == null) continue;
                            row.Add(bmp);
                            files[$"{name}_{f + 1}.png"] = LegacyAppearance.EncodePng(bmp).ToArray();
                        }
                        if (row.Count > 1)
                            files[$"{name}.gif"] = Gif(row, info);
                        if (row.Count > 0)
                            rows.Add(row);
                    }
                }
                if (rows.Count > 0)
                    files["sheet.png"] = Sheet(rows);
            }
            finally
            {
                foreach (var row in rows)
                    foreach (var bmp in row)
                        bmp.Dispose();
            }
            return files;
        }

        private static readonly string[] DirectionNames = ["north", "east", "south", "west"];

        // one position: outfits are the figure (layer 0) painted through the colour mask (layer 1), objects all layers
        private static SKBitmap? RenderFrame(Appearance a, bool outfit, (SKColor head, SKColor body, SKColor legs, SKColor feet) c, int group, int x, int frame)
        {
            SKBitmap? Decode(uint id) => LegacyAppearance.DecodeSprite(MainWindow.MainSprStorage, id);
            if (!outfit)
                return LegacyAppearance.RenderObject(a, Decode, group, 0, 0, 0, frame, -1);
            SKBitmap? figure = LegacyAppearance.RenderObject(a, Decode, group, x, 0, 0, frame, 0);
            if (figure != null && a.FrameGroup[group].SpriteInfo.PatternLayers > 1)
            {
                using SKBitmap? mask = LegacyAppearance.RenderObject(a, Decode, group, x, 0, 0, frame, 1);
                if (mask != null)
                    Utils.ColorizeOutfit(mask, figure, c.head, c.body, c.legs, c.feet);
            }
            return figure;
        }

        // animated GIF, looping, with the frame durations of the dat (100 ms when it has none)
        private static byte[] Gif(List<SKBitmap> frames, SpriteInfo info)
        {
            using var collection = new ImageMagick.MagickImageCollection();
            for (int f = 0; f < frames.Count; f++)
            {
                uint ms = info.Animation?.SpritePhase.ElementAtOrDefault(f)?.DurationMin ?? 0;
                var image = new ImageMagick.MagickImage(LegacyAppearance.EncodePng(frames[f]).ToArray())
                {
                    AnimationDelay = Math.Max(2u, (ms == 0 ? 100u : ms) / 10),   // centiseconds
                    GifDisposeMethod = ImageMagick.GifDisposeMethod.Background,
                };
                collection.Add(image);
            }
            collection[0].AnimationIterations = 0;
            using var stream = new MemoryStream();
            collection.Write(stream, ImageMagick.MagickFormat.Gif);
            return stream.ToArray();
        }

        private static byte[] Sheet(List<List<SKBitmap>> rows)
        {
            int cellW = rows.SelectMany(r => r).Max(b => b.Width);
            int cellH = rows.SelectMany(r => r).Max(b => b.Height);
            int cols = rows.Max(r => r.Count);
            using var sheet = new SKBitmap(cellW * cols, cellH * rows.Count, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var canvas = new SKCanvas(sheet))
            {
                canvas.Clear(SKColors.Transparent);
                for (int r = 0; r < rows.Count; r++)
                    for (int f = 0; f < rows[r].Count; f++)
                        canvas.DrawBitmap(rows[r][f], f * cellW + cellW - rows[r][f].Width, r * cellH + cellH - rows[r][f].Height);
            }
            return LegacyAppearance.EncodePng(sheet).ToArray();
        }

        public static Bitmap? FirstSprite(Appearance? a) => ToBitmap(FirstSpritePng(a));

        private static byte[]? FirstSpritePng(Appearance? a)
        {
            try
            {
                if (a == null || a.FrameGroup.Count == 0 || a.FrameGroup[0].SpriteInfo.SpriteId.Count == 0) return null;
                var png = MainWindow.getSpriteStream((int)a.FrameGroup[0].SpriteInfo.SpriteId[0])?.ToArray();
                return png is { Length: > 0 } ? png : null;
            }
            catch
            {
                return null;
            }
        }

        private static Bitmap? ToBitmap(byte[]? png)
        {
            if (png == null || png.Length == 0) return null;
            try
            {
                return new Bitmap(new MemoryStream(png));
            }
            catch
            {
                return null;
            }
        }
    }
}
