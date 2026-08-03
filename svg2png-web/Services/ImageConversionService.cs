using ImageMagick;
using Svg.Skia;
using SkiaSharp;

namespace svg2png_web.Services;

/// <summary>
/// Describes a supported image format with its file extensions, MIME type, and display name.
/// </summary>
public record ImageFormat(
    string Id,           // used in URLs / form values  e.g. "png"
    string DisplayName,  // shown in UI                 e.g. "PNG"
    string[] Extensions, // file extensions             e.g. [".png"]
    string ContentType,  // MIME type                   e.g. "image/png"
    bool CanBeOutput,    // can be a conversion target?
    bool CanBeInput      // can be a conversion source?
);

public record ConversionResult(byte[] Data, string ContentType, string FileExtension);
public record ImageTag(string Name, string Value);

public class ImageConversionService
{
    // All supported formats. SVG is handled specially (vector vs raster pipeline).
    public static readonly IReadOnlyList<ImageFormat> AllFormats =
    [
        new("svg",  "SVG",           [".svg"],          "image/svg+xml",   CanBeOutput: true,  CanBeInput: true),
        new("png",  "PNG",           [".png"],           "image/png",       CanBeOutput: true,  CanBeInput: true),
        new("jpg",  "JPEG",          [".jpg", ".jpeg"],  "image/jpeg",      CanBeOutput: true,  CanBeInput: true),
        new("webp", "WebP",          [".webp"],          "image/webp",      CanBeOutput: true,  CanBeInput: true),
        new("bmp",  "BMP",           [".bmp"],           "image/bmp",       CanBeOutput: true,  CanBeInput: true),
        new("gif",  "GIF",           [".gif"],           "image/gif",       CanBeOutput: true,  CanBeInput: true),
        new("tiff", "TIFF",          [".tiff", ".tif"],  "image/tiff",      CanBeOutput: true,  CanBeInput: true),
        new("ico",  "ICO",           [".ico"],           "image/x-icon",    CanBeOutput: true,  CanBeInput: true),
        new("tga",  "TGA",           [".tga"],           "image/x-tga",     CanBeOutput: true,  CanBeInput: true),
        new("avif", "AVIF",          [".avif"],          "image/avif",      CanBeOutput: true,  CanBeInput: true),
        new("heic", "HEIC",          [".heic", ".heif"], "image/heic",      CanBeOutput: false, CanBeInput: true),
        new("ppm",  "PPM",           [".ppm"],           "image/x-ppm",     CanBeOutput: true,  CanBeInput: true),
        new("pgm",  "PGM",           [".pgm"],           "image/x-pgm",     CanBeOutput: true,  CanBeInput: true),
        new("pbm",  "PBM",           [".pbm"],           "image/x-pbm",     CanBeOutput: true,  CanBeInput: true),
        new("pcx",  "PCX",           [".pcx"],           "image/x-pcx",     CanBeOutput: true,  CanBeInput: true),
        new("dds",  "DDS",           [".dds"],           "image/vnd.ms-dds", CanBeOutput: true, CanBeInput: true),
        new("xbm",  "XBM",           [".xbm"],           "image/x-xbm",     CanBeOutput: true,  CanBeInput: true),
    ];

    private static readonly Dictionary<string, ImageFormat> ByExtension =
        AllFormats
            .SelectMany(f => f.Extensions.Select(ext => (ext, f)))
            .ToDictionary(x => x.ext, x => x.f, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, ImageFormat> ById =
        AllFormats.ToDictionary(f => f.Id, StringComparer.OrdinalIgnoreCase);

    public static ImageFormat? GetFormatByExtension(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        return ByExtension.GetValueOrDefault(ext);
    }

    public static ImageFormat? GetFormatById(string id) => ById.GetValueOrDefault(id);

    public static bool IsSvg(string filePath) =>
        Path.GetExtension(filePath).Equals(".svg", StringComparison.OrdinalIgnoreCase);

    public static bool IsSupportedInput(string filePath) =>
        GetFormatByExtension(filePath)?.CanBeInput ?? false;

    /// <summary>Returns valid output formats for the given input file (excludes same format).</summary>
    public static IEnumerable<ImageFormat> GetAvailableOutputFormats(string inputPath)
    {
        var inputFmt = GetFormatByExtension(inputPath);
        if (inputFmt is null) yield break;

        foreach (var fmt in AllFormats)
        {
            if (!fmt.CanBeOutput) continue;
            if (fmt.Id == inputFmt.Id) continue;  // skip same format
            yield return fmt;
        }
    }

    public ConversionResult Convert(string inputPath, string outputFormatId, float scale = 1.0f, string? tag = null)
    {
        var outputFmt = GetFormatById(outputFormatId)
            ?? throw new InvalidOperationException($"Unknown output format: {outputFormatId}");

        if (!outputFmt.CanBeOutput)
            throw new InvalidOperationException($"{outputFmt.DisplayName} cannot be used as an output format.");

        bool inputIsSvg = IsSvg(inputPath);

        var result = (inputIsSvg, outputFmt.Id) switch
        {
            (true, "svg")  => throw new InvalidOperationException("Input is already SVG."),
            (true, _)      => SvgToRaster(inputPath, outputFmt, scale),
            (false, "svg") => RasterToSvg(inputPath),
            (false, _)     => RasterToRaster(inputPath, outputFmt),
        };

        if (!string.IsNullOrWhiteSpace(tag) && outputFmt.Id != "svg")
            result = ApplyTag(result, outputFmt, tag.Trim());

        return result;
    }

    public IReadOnlyList<ImageTag> ReadTags(string inputPath)
    {
        if (!File.Exists(inputPath))
            throw new FileNotFoundException("File not found.", inputPath);

        using var magick = new MagickImage(inputPath);

        var tags = new List<ImageTag>();
        AddTagIfPresent(tags, "comment", magick.GetAttribute("comment"));
        AddTagIfPresent(tags, "description", magick.GetAttribute("description"));
        AddTagIfPresent(tags, "label", magick.GetAttribute("label"));
        AddTagIfPresent(tags, "caption", magick.GetAttribute("caption"));
        AddTagIfPresent(tags, "title", magick.GetAttribute("title"));

        // Keep one value per key and avoid duplicate values repeated under different keys.
        return tags
            .GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .GroupBy(t => t.Value, StringComparer.Ordinal)
            .Select(g => g.First())
            .ToList();
    }

    // ── SVG → Raster ────────────────────────────────────────────────────────

    private static ConversionResult SvgToRaster(string inputPath, ImageFormat outputFmt, float scale)
    {
        using var svg = new SKSvg();
        svg.Load(inputPath);

        if (svg.Picture is null)
            throw new InvalidOperationException("Failed to parse SVG file.");

        var bounds = svg.Picture.CullRect;
        int width  = Math.Max(1, (int)Math.Ceiling(bounds.Width  * scale));
        int height = Math.Max(1, (int)Math.Ceiling(bounds.Height * scale));

        // Render SVG to a SkiaSharp bitmap (PNG intermediate)
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        bool needsWhite = RequiresWhiteBackground(outputFmt.Id);
        canvas.Clear(needsWhite ? SKColors.White : SKColors.Transparent);
        canvas.Scale(scale);
        canvas.DrawPicture(svg.Picture);
        canvas.Flush();

        using var skImage = SKImage.FromBitmap(bitmap);
        using var pngData = skImage.Encode(SKEncodedImageFormat.Png, 100);

        // Hand off to Magick.NET for final encoding into target format
        using var magick = new MagickImage(pngData.AsStream());
        return EncodeMagick(magick, outputFmt);
    }

    // ── Raster → Raster ─────────────────────────────────────────────────────

    private static ConversionResult RasterToRaster(string inputPath, ImageFormat outputFmt)
    {
        using var magick = new MagickImage(inputPath);
        return EncodeMagick(magick, outputFmt);
    }

    // ── Raster → SVG ────────────────────────────────────────────────────────

    private static ConversionResult RasterToSvg(string inputPath)
    {
        using var magick = new MagickImage(inputPath);

        // Normalise to a reasonable size for SVG tracing
        const int maxDimension = 512;
        if (magick.Width > maxDimension || magick.Height > maxDimension)
        {
            var size = new MagickGeometry(maxDimension, maxDimension) { IgnoreAspectRatio = false };
            magick.Resize(size);
        }

        // Convert to SkiaSharp bitmap for the SVG tracer
        using var ms = new MemoryStream();
        magick.Write(ms, MagickFormat.Png);
        ms.Seek(0, SeekOrigin.Begin);

        using var skBitmap = SKBitmap.Decode(ms)
            ?? throw new InvalidOperationException("Could not decode image for SVG tracing.");

        var svg = BitmapToSvg(skBitmap);
        var bytes = System.Text.Encoding.UTF8.GetBytes(svg);
        return new ConversionResult(bytes, "image/svg+xml", ".svg");
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static ConversionResult ApplyTag(ConversionResult result, ImageFormat outputFmt, string tag)
    {
        using var magick = new MagickImage(result.Data);
        magick.SetAttribute("comment", tag);
        magick.SetAttribute("description", tag);

        var magickFmt = outputFmt.Id switch
        {
            "png"  => MagickFormat.Png,
            "jpg"  => MagickFormat.Jpeg,
            "webp" => MagickFormat.WebP,
            "bmp"  => MagickFormat.Bmp,
            "gif"  => MagickFormat.Gif,
            "tiff" => MagickFormat.Tiff,
            "ico"  => MagickFormat.Ico,
            "tga"  => MagickFormat.Tga,
            "avif" => MagickFormat.Avif,
            "ppm"  => MagickFormat.Ppm,
            "pgm"  => MagickFormat.Pgm,
            "pbm"  => MagickFormat.Pbm,
            "pcx"  => MagickFormat.Pcx,
            "dds"  => MagickFormat.Dds,
            "xbm"  => MagickFormat.Xbm,
            _      => throw new InvalidOperationException($"No Magick mapping for format: {outputFmt.Id}")
        };

        using var ms = new MemoryStream();
        magick.Write(ms, magickFmt);
        return new ConversionResult(ms.ToArray(), result.ContentType, result.FileExtension);
    }

    private static void AddTagIfPresent(List<ImageTag> tags, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            tags.Add(new ImageTag(name, value.Trim()));
    }

    private static ConversionResult EncodeMagick(MagickImage magick, ImageFormat outputFmt)
    {
        var magickFmt = outputFmt.Id switch
        {
            "png"  => MagickFormat.Png,
            "jpg"  => MagickFormat.Jpeg,
            "webp" => MagickFormat.WebP,
            "bmp"  => MagickFormat.Bmp,
            "gif"  => MagickFormat.Gif,
            "tiff" => MagickFormat.Tiff,
            "ico"  => MagickFormat.Ico,
            "tga"  => MagickFormat.Tga,
            "avif" => MagickFormat.Avif,
            "ppm"  => MagickFormat.Ppm,
            "pgm"  => MagickFormat.Pgm,
            "pbm"  => MagickFormat.Pbm,
            "pcx"  => MagickFormat.Pcx,
            "dds"  => MagickFormat.Dds,
            "xbm"  => MagickFormat.Xbm,
            _      => throw new InvalidOperationException($"No Magick mapping for format: {outputFmt.Id}")
        };

        // Flatten alpha channel for formats that don't support transparency
        if (RequiresWhiteBackground(outputFmt.Id))
        {
            magick.Alpha(AlphaOption.Remove);
            magick.BackgroundColor = MagickColors.White;
        }

        using var ms = new MemoryStream();
        magick.Write(ms, magickFmt);
        return new ConversionResult(ms.ToArray(), outputFmt.ContentType, outputFmt.Extensions[0]);
    }

    private static bool RequiresWhiteBackground(string formatId) =>
        formatId is "jpg" or "bmp" or "gif" or "ico" or "ppm" or "pgm" or "pbm" or "pcx";

    /// <summary>
    /// RLE pixel-rectangle SVG tracer. Produces scalable SVG from a SkiaSharp bitmap.
    /// </summary>
    private static string BitmapToSvg(SKBitmap bitmap)
    {
        int w = bitmap.Width;
        int h = bitmap.Height;

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"""<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="0 0 {w} {h}">""");

        for (int y = 0; y < h; y++)
        {
            int x = 0;
            while (x < w)
            {
                var color = bitmap.GetPixel(x, y);
                if (color.Alpha == 0) { x++; continue; }

                int runEnd = x + 1;
                while (runEnd < w && bitmap.GetPixel(runEnd, y) == color) runEnd++;

                int runLen = runEnd - x;
                string fill    = $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}";
                string opacity = color.Alpha < 255 ? $""" opacity="{color.Alpha / 255.0:F2}" """ : " ";
                sb.AppendLine($"""  <rect x="{x}" y="{y}" width="{runLen}" height="1" fill="{fill}"{opacity}/>""");
                x = runEnd;
            }
        }

        sb.AppendLine("</svg>");
        return sb.ToString();
    }
}
