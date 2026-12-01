using System.Collections.Generic;
using System.IO;
using Tibia.Protobuf.Appearances;
using System;
using ImageMagick;
using SkiaSharp;

namespace Assets_Editor;

/// <summary>
/// Exports individual assets as GIFs or PNGs.
/// Every public Save* method returns the number of images that failed (0 = success);
/// details go to the log.
/// </summary>
public static class ImageExporter
{
    private static uint SafeGetFrameDuration(FrameGroup frameGroup, int index)
    {
        var animation = frameGroup.SpriteInfo.Animation;
        if (animation == null || animation.SpritePhase.Count == 0) return 30;
        if (index >= animation.SpritePhase.Count)
            index = animation.SpritePhase.Count - 1;
        return Math.Max(30, frameGroup.SpriteInfo.Animation.SpritePhase[index].DurationMin);
    }

    // Number of animation phases; at least 1 so a static sprite still exports one frame.
    private static int SafeGetAnimationFrameCount(FrameGroup frameGroup)
    {
        var animation = frameGroup.SpriteInfo.Animation;
        if (animation == null) return 1;
        return Math.Max(1, animation.SpritePhase.Count);
    }

    private static SKBitmap StreamToTransparentBitmap(MemoryStream? stream)
    {
        if (stream == null) throw new InvalidOperationException("sprite not found");
        using var original = SKBitmap.Decode(stream.ToArray())
                             ?? throw new InvalidOperationException("sprite data could not be decoded");
        var result = new SKBitmap(original.Width, original.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.Transparent);
        canvas.DrawBitmap(original, 0, 0);
        return result;
    }

    // One frame: every layer of the pattern position drawn over the first one (items such as
    // pickupables or containers with an overlay keep their layers stacked, not one after another).
    private static SKBitmap ComposeLayers(FrameGroup frameGroup, int layerCount, int x, int y, int z, int frame)
    {
        var spriteInfo = frameGroup.SpriteInfo;
        SKBitmap? composed = null;
        for (int layer = 0; layer < Math.Max(1, layerCount); ++layer)
        {
            int spriteIndex = DatEditor.GetSpriteIndex(frameGroup, layer, x, y, z, frame);
            var bitmap = StreamToTransparentBitmap(MainWindow.getSpriteStream((int)spriteInfo.SpriteId[spriteIndex]));
            if (composed == null) { composed = bitmap; continue; }
            using (bitmap)
            using (var canvas = new SKCanvas(composed))
                canvas.DrawBitmap(bitmap, composed.Width - bitmap.Width, composed.Height - bitmap.Height);
        }
        return composed!;
    }

    private static int SaveItemAsGIFBasic(string exportPath, Appearance appearance)
    {
        int failed = 0;
        for (int group = 0; group < appearance.FrameGroup.Count; ++group)
        {
            var frameGroup = appearance.FrameGroup[group];
            var spriteInfo = frameGroup.SpriteInfo;
            string prefix = appearance.FrameGroup.Count > 1 && group > 0 ? $"group{group}_" : "";
            for (int width = 0; width < spriteInfo.PatternWidth; ++width)
            {
                for (int height = 0; height < spriteInfo.PatternHeight; ++height)
                {
                    for (int depth = 0; depth < spriteInfo.PatternDepth; ++depth)
                    {
                        List<(SKBitmap, uint)> frames = [];
                        try
                        {
                            int frameCount = SafeGetAnimationFrameCount(frameGroup);
                            for (int frame = 0; frame < frameCount; ++frame)
                            {
                                try
                                {
                                    frames.Add((ComposeLayers(frameGroup, (int)spriteInfo.Layers, width, height, depth, frame),
                                        SafeGetFrameDuration(frameGroup, frame)));
                                }
                                catch (Exception ex)
                                {
                                    failed++;
                                    MainWindow.Log($"Failed to save image for object {appearance.Id}: {ex.Message}", "Error");
                                }
                            }

                            int subTypeIndex = height * (int)spriteInfo.PatternWidth + width;
                            string fileName = $"{prefix}{subTypeIndex}{(depth > 0 ? ("_" + depth) : "")}.gif";
                            SaveFramesAsGIF(frames, Path.Combine(exportPath, fileName));
                        }
                        catch (Exception ex)
                        {
                            failed++;
                            MainWindow.Log($"Failed to write GIF for object {appearance.Id}: {ex.Message}", "Error");
                        }
                        finally { foreach (var (frame, _) in frames) frame.Dispose(); }
                    }
                }
            }
        }
        return failed;
    }

    /// <summary>
    /// Exports one appearance of the given category into <c>root/&lt;category&gt;s/</c> (outfits, items, effects,
    /// missiles), so an item and an outfit with the same id do not share a folder. Returns the failed images.
    /// </summary>
    public static int Save(string root, Appearance appearance, string category)
    {
        string dir = Path.Combine(root, category + "s");
        Directory.CreateDirectory(dir);
        return category switch
        {
            "outfit" => SaveOutfitAsImages(dir, appearance),
            "item" => SaveItemAsGIF(dir, appearance),
            "effect" => SaveEffectAsGIF(dir, appearance),
            "missile" => SaveMissileAsGIF(dir, appearance),
            _ => 0,
        };
    }

    private static readonly string[] DirectionNames = ["north", "east", "south", "west"];

    // An animated GIF per frame group (idle / walk), direction, addon and mount, like the items get:
    // idle_south.gif, walk_south.gif, walk_south_addon1.gif, walk_south_mount1.gif. Layer 1 (the colour
    // template) is not drawn; the figure keeps its uncoloured base.
    private static int SaveOutfitAsGIFs(string outfitPath, Appearance appearance)
    {
        int failed = 0;
        var used = new HashSet<string>();
        for (int group = 0; group < appearance.FrameGroup.Count; ++group)
        {
            var frameGroup = appearance.FrameGroup[group];
            var spriteInfo = frameGroup.SpriteInfo;
            string name = appearance.FrameGroup.Count == 1 ? "" : frameGroup.FixedFrameGroup switch
            {
                FIXED_FRAME_GROUP.OutfitIdle => "idle_",
                FIXED_FRAME_GROUP.OutfitMoving => "walk_",
                _ => $"group{group}_",
            };
            if (!used.Add(name)) name = $"group{group}_";
            int frameCount = SafeGetAnimationFrameCount(frameGroup);
            for (int height = 0; height < spriteInfo.PatternHeight; ++height)
            {
                for (int depth = 0; depth < spriteInfo.PatternDepth; ++depth)
                {
                    for (int width = 0; width < spriteInfo.PatternWidth; ++width)
                    {
                        string dir = spriteInfo.PatternWidth == 4 ? DirectionNames[width] : $"x{width}";
                        string fileName = $"{name}{dir}{(height > 0 ? $"_addon{height}" : "")}{(depth > 0 ? $"_mount{depth}" : "")}.gif";
                        List<(SKBitmap, uint)> frames = [];
                        try
                        {
                            for (int frame = 0; frame < frameCount; ++frame)
                            {
                                int index = DatEditor.GetSpriteIndex(frameGroup, 0, width, height, depth, frame);
                                frames.Add((StreamToTransparentBitmap(MainWindow.getSpriteStream((int)spriteInfo.SpriteId[index])),
                                    SafeGetFrameDuration(frameGroup, frame)));
                            }
                            SaveFramesAsGIF(frames, Path.Combine(outfitPath, fileName));
                        }
                        catch (Exception ex)
                        {
                            failed++;
                            MainWindow.Log($"Failed to write GIF {fileName} for outfit {appearance.Id}: {ex.Message}", "Error");
                        }
                        finally { foreach (var (frame, _) in frames) frame.Dispose(); }
                    }
                }
            }
        }
        return failed;
    }

    public static int SaveItemAsGIF(string exportPath, Appearance appearance)
    {
        string itemPath = Path.Combine(exportPath, Convert.ToString(appearance.Id));
        Directory.CreateDirectory(itemPath);
        return SaveItemAsGIFBasic(itemPath, appearance);
    }

    public static int SaveOutfitAsImages(string exportPath, Appearance appearance)
    {
        string outfitPath = Path.Combine(exportPath, Convert.ToString(appearance.Id));
        Directory.CreateDirectory(outfitPath);

        int failed = 0;
        for (int group = 0; group < appearance.FrameGroup.Count; ++group)
        {
            var frameGroup = appearance.FrameGroup[group];
            var spriteInfo = frameGroup.SpriteInfo;
            int frameCount = SafeGetAnimationFrameCount(frameGroup);
            for (int height = 0; height < spriteInfo.PatternHeight; ++height)
            {
                for (int depth = 0; depth < spriteInfo.PatternDepth; ++depth)
                {
                    for (int width = 0; width < spriteInfo.PatternWidth; ++width)
                    {
                        for (int frames = 0; frames < frameCount; ++frames)
                        {
                            for (int layers = 0; layers < spriteInfo.Layers; ++layers)
                            {
                                try
                                {
                                    int index = DatEditor.GetSpriteIndex(frameGroup, layers, width, height, depth, frames);
                                    // group index (0 idle, 1 walking): FrameGroup.Id is unset in the client
                                    // files, so both groups used to be written to the same 0_* names
                                    string fileName = $"{group}_{height + 1}_{depth + 1}_{width + 1}_{frames + 1}{(layers == 1 ? "_template" : "")}.png";

                                    var stream = MainWindow.getSpriteStream((int)spriteInfo.SpriteId[index]);
                                    using var bitmap = StreamToTransparentBitmap(stream);
                                    using var image = SKImage.FromBitmap(bitmap);
                                    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                                    // File.Create truncates; OpenWrite would leave stale bytes
                                    // behind when overwriting a larger file from an earlier export.
                                    using var fs = File.Create(Path.Combine(outfitPath, fileName));
                                    data.SaveTo(fs);
                                }
                                catch (Exception ex)
                                {
                                    failed++;
                                    MainWindow.Log($"Failed to save image for outfit {appearance.Id}: {ex.Message}", "Error");
                                }
                            }
                        }
                    }
                }
            }
        }
        return failed + SaveOutfitAsGIFs(outfitPath, appearance);
    }

    public static int SaveEffectAsGIF(string exportPath, Appearance appearance)
    {
        if (appearance.FrameGroup.Count == 0) return 0;
        List<(SKBitmap, uint)> frames = [];
        var frameGroup = appearance.FrameGroup[0];
        int depth = 0, height = 0, width = 0;

        try
        {
            // one GIF frame per animation phase, all layers stacked (the old loop walked every sprite id,
            // which repeats the animation once per pattern and plays layers as separate frames)
            int frameCount = SafeGetAnimationFrameCount(frameGroup);
            for (int animationFrame = 0; animationFrame < frameCount; animationFrame++)
                frames.Add((ComposeLayers(frameGroup, (int)frameGroup.SpriteInfo.Layers, width, height, depth, animationFrame),
                    SafeGetFrameDuration(frameGroup, animationFrame)));
            SaveFramesAsGIF(frames, Path.Combine(exportPath, "" + appearance.Id + ".gif"));
            return 0;
        }
        catch (Exception ex)
        {
            MainWindow.Log($"Invalid animation for effect {appearance.Id}: {ex.Message}", "Error");
            return 1;
        }
        finally { foreach (var (frame, _) in frames) frame.Dispose(); }
    }

    public static int SaveMissileAsGIF(string exportPath, Appearance appearance)
    {
        if (appearance.FrameGroup.Count == 0) return 0;
        int[] frameOrder = [1, 2, 5, 8, 7, 6, 3, 0];
        List<(SKBitmap, uint)> frames = [];

        try
        {
            var spriteInfo = appearance.FrameGroup[0].SpriteInfo;
            foreach (int frameIndex in frameOrder)
            {
                if (frameIndex < spriteInfo.SpriteId.Count)
                {
                    var stream = MainWindow.getSpriteStream((int)spriteInfo.SpriteId[frameIndex]);
                    var bitmap = StreamToTransparentBitmap(stream);
                    frames.Add((bitmap, 100));
                }
            }
            SaveFramesAsGIF(frames, Path.Combine(exportPath, "" + appearance.Id + ".gif"));
            return 0;
        }
        catch (Exception ex)
        {
            MainWindow.Log($"Invalid animation for missile {appearance.Id}: {ex.Message}", "Error");
            return 1;
        }
        finally { foreach (var (frame, _) in frames) frame.Dispose(); }
    }

    // Writes the frames as an animated GIF. Does not take ownership of the bitmaps.
    public static void SaveFramesAsGIF(List<(SKBitmap, uint)> frames, string fullFilePath)
    {
        if (frames.Count == 0) return;

        using var collection = new MagickImageCollection();
        foreach (var (bitmap, duration) in frames)
        {
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            using var ms = new MemoryStream(data.ToArray());
            ms.Position = 0;

            MagickImage magickImage = new(ms);
            magickImage.AnimationDelay = duration / 10;
            magickImage.GifDisposeMethod = GifDisposeMethod.Background;
            collection.Add(magickImage);
        }

        collection[0].AnimationIterations = 0;
        collection.Optimize();
        // MagickImageCollection.Write(string) creates/truncates the file.
        collection.Write(fullFilePath);
    }
}
