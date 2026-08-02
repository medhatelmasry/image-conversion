using Svg.Skia;
using SkiaSharp;

if (args.Length < 1)
{
    Console.Error.WriteLine("Usage: svg2png <input.svg> [output.png] [--scale <factor>]");
    Console.Error.WriteLine();
    Console.Error.WriteLine("Arguments:");
    Console.Error.WriteLine("  input.svg       Path to the source SVG file");
    Console.Error.WriteLine("  output.png      Path for the output PNG file (optional, defaults to same name as input)");
    Console.Error.WriteLine("  --scale <n>     Scale factor (optional, default: 1.0)");
    return 1;
}

string inputPath = args[0];
string outputPath = string.Empty;
float scale = 1.0f;

// Parse remaining arguments
for (int i = 1; i < args.Length; i++)
{
    if (args[i] == "--scale" && i + 1 < args.Length)
    {
        if (!float.TryParse(args[i + 1], out scale) || scale <= 0)
        {
            Console.Error.WriteLine($"Error: Invalid scale value '{args[i + 1]}'. Must be a positive number.");
            return 1;
        }
        i++; // skip next arg
    }
    else if (string.IsNullOrEmpty(outputPath))
    {
        outputPath = args[i];
    }
}

if (string.IsNullOrEmpty(outputPath))
{
    outputPath = Path.ChangeExtension(inputPath, ".png");
}

if (!File.Exists(inputPath))
{
    Console.Error.WriteLine($"Error: Input file not found: {inputPath}");
    return 1;
}

if (!inputPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Warning: Input file does not have a .svg extension.");
}

try
{
    using var svg = new SKSvg();
    var picture = svg.Load(inputPath);

    if (picture is null || svg.Picture is null)
    {
        Console.Error.WriteLine("Error: Failed to load SVG file.");
        return 1;
    }

    var bounds = svg.Picture.CullRect;
    int width = (int)Math.Ceiling(bounds.Width * scale);
    int height = (int)Math.Ceiling(bounds.Height * scale);

    if (width <= 0 || height <= 0)
    {
        Console.Error.WriteLine("Error: SVG has invalid dimensions.");
        return 1;
    }

    using var bitmap = new SKBitmap(width, height);
    using var canvas = new SKCanvas(bitmap);

    canvas.Clear(SKColors.Transparent);
    canvas.Scale(scale);
    canvas.DrawPicture(svg.Picture);
    canvas.Flush();

    using var image = SKImage.FromBitmap(bitmap);
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);

    string? outputDir = Path.GetDirectoryName(outputPath);
    if (!string.IsNullOrEmpty(outputDir))
        Directory.CreateDirectory(outputDir);

    using var stream = File.OpenWrite(outputPath);
    data.SaveTo(stream);

    Console.WriteLine($"Converted: {inputPath} → {outputPath}");
    Console.WriteLine($"  Size: {width}x{height} px (scale: {scale}x)");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 1;
}
