using Svg.Skia;
using SkiaSharp;

namespace svg2png_web.Services;

public enum ConversionFormat { Png, Jpg, Svg }

public record ConversionResult(byte[] Data, string ContentType, string FileExtension);

public class ImageConversionService
{
    private static readonly string[] RasterExtensions = [".png", ".jpg", ".jpeg"];
    private static readonly string[] SvgExtensions = [".svg"];

    public static bool IsSvg(string filePath) =>
        SvgExtensions.Contains(Path.GetExtension(filePath).ToLowerInvariant());

    public static bool IsRaster(string filePath) =>
        RasterExtensions.Contains(Path.GetExtension(filePath).ToLowerInvariant());

    public static IEnumerable<ConversionFormat> GetAvailableOutputFormats(string inputPath)
    {
        if (IsSvg(inputPath))
        {
            yield return ConversionFormat.Png;
            yield return ConversionFormat.Jpg;
        }
        else if (IsRaster(inputPath))
        {
            yield return ConversionFormat.Svg;
        }
    }

    public ConversionResult Convert(string inputPath, ConversionFormat outputFormat, float scale = 1.0f)
    {
        if (IsSvg(inputPath))
        {
            return outputFormat switch
            {
                ConversionFormat.Png => SvgToRaster(inputPath, SKEncodedImageFormat.Png, scale),
                ConversionFormat.Jpg => SvgToRaster(inputPath, SKEncodedImageFormat.Jpeg, scale),
                _ => throw new InvalidOperationException("Cannot convert SVG to SVG.")
            };
        }
        else if (IsRaster(inputPath))
        {
            if (outputFormat == ConversionFormat.Svg)
                return RasterToSvg(inputPath);

            throw new InvalidOperationException("Cannot convert raster image to raster.");
        }

        throw new InvalidOperationException("Unsupported input format.");
    }

    private static ConversionResult SvgToRaster(string inputPath, SKEncodedImageFormat format, float scale)
    {
        using var svg = new SKSvg();
        var picture = svg.Load(inputPath) ?? throw new InvalidOperationException("Failed to load SVG.");

        var bounds = svg.Picture!.CullRect;
        int width = Math.Max(1, (int)Math.Ceiling(bounds.Width * scale));
        int height = Math.Max(1, (int)Math.Ceiling(bounds.Height * scale));

        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);

        // Fill white background for JPEG (no alpha)
        canvas.Clear(format == SKEncodedImageFormat.Jpeg ? SKColors.White : SKColors.Transparent);
        canvas.Scale(scale);
        canvas.DrawPicture(svg.Picture);
        canvas.Flush();

        using var image = SKImage.FromBitmap(bitmap);
        int quality = format == SKEncodedImageFormat.Jpeg ? 90 : 100;
        using var data = image.Encode(format, quality);

        var (contentType, ext) = format == SKEncodedImageFormat.Jpeg
            ? ("image/jpeg", ".jpg")
            : ("image/png", ".png");

        return new ConversionResult(data.ToArray(), contentType, ext);
    }

    private static ConversionResult RasterToSvg(string inputPath)
    {
        using var bitmap = LoadBitmap(inputPath);
        var svg = BitmapToSvg(bitmap);
        var bytes = System.Text.Encoding.UTF8.GetBytes(svg);
        return new ConversionResult(bytes, "image/svg+xml", ".svg");
    }

    private static SKBitmap LoadBitmap(string path)
    {
        using var stream = File.OpenRead(path);
        var bitmap = SKBitmap.Decode(stream) ?? throw new InvalidOperationException("Failed to decode image.");
        return bitmap;
    }

    /// <summary>
    /// Converts a raster bitmap to SVG using color-region tracing.
    /// Groups pixels into color blocks and emits SVG rectangles per pixel row-run (RLE),
    /// producing a compact, scalable SVG representation of the image.
    /// For best results, images should be relatively small (≤ 800px wide/tall).
    /// </summary>
    private static string BitmapToSvg(SKBitmap bitmap)
    {
        // Downscale very large images to keep SVG size reasonable
        const int maxDimension = 512;
        SKBitmap workBitmap = bitmap;
        bool needsDispose = false;

        if (bitmap.Width > maxDimension || bitmap.Height > maxDimension)
        {
            float ratio = Math.Min((float)maxDimension / bitmap.Width, (float)maxDimension / bitmap.Height);
            int newW = Math.Max(1, (int)(bitmap.Width * ratio));
            int newH = Math.Max(1, (int)(bitmap.Height * ratio));
            var info = new SKImageInfo(newW, newH, SKColorType.Rgba8888);
            workBitmap = bitmap.Resize(info, SKSamplingOptions.Default)!;
            needsDispose = true;
        }

        try
        {
            int w = workBitmap.Width;
            int h = workBitmap.Height;

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"""<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="0 0 {w} {h}">""");

            // Emit run-length encoded rectangles row by row
            for (int y = 0; y < h; y++)
            {
                int x = 0;
                while (x < w)
                {
                    var color = workBitmap.GetPixel(x, y);

                    // Skip fully transparent pixels
                    if (color.Alpha == 0) { x++; continue; }

                    // Find run length of same color
                    int runEnd = x + 1;
                    while (runEnd < w && workBitmap.GetPixel(runEnd, y) == color)
                        runEnd++;

                    int runLen = runEnd - x;
                    string fill = $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}";
                    string opacity = color.Alpha < 255 ? $""" opacity="{color.Alpha / 255.0:F2}" """ : " ";

                    sb.AppendLine($"""  <rect x="{x}" y="{y}" width="{runLen}" height="1" fill="{fill}"{opacity}/>""");

                    x = runEnd;
                }
            }

            sb.AppendLine("</svg>");
            return sb.ToString();
        }
        finally
        {
            if (needsDispose) workBitmap.Dispose();
        }
    }
}
