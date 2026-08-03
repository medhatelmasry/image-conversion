using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using svg2png_web.Services;

namespace svg2png_web.Pages;

public class IndexModel(ImageConversionService converter) : PageModel
{
    public static IReadOnlyList<ImageFormat> AllFormats => ImageConversionService.AllFormats;

    private static readonly HashSet<string> AllowedExtensions =
        AllFormats.SelectMany(f => f.Extensions).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public string CurrentDirectory { get; private set; } = string.Empty;
    public string? ParentDirectory { get; private set; }
    public List<DirectoryInfo> SubDirectories { get; private set; } = [];
    public List<FileInfo> ImageFiles { get; private set; } = [];
    public string? SelectedFile { get; private set; }
    public string SelectedFileName => SelectedFile is null ? string.Empty : Path.GetFileName(SelectedFile);
    public List<Breadcrumb> Breadcrumbs { get; private set; } = [];
    public IEnumerable<ImageFormat> AvailableFormats { get; private set; } = [];
    public bool IsSvgSelected { get; private set; }
    public ImageFormat? SelectedFormat { get; private set; }
    public IReadOnlyList<ImageTag> SelectedTags { get; private set; } = [];
    public string? SelectedTagsError { get; private set; }

    public void OnGet(string? dir, string? file)
    {
        CurrentDirectory = ResolveDirectory(dir);
        PopulateEntries();

        if (!string.IsNullOrEmpty(file) && System.IO.File.Exists(file))
        {
            var fmt = ImageConversionService.GetFormatByExtension(file);
            if (fmt?.CanBeInput == true)
            {
                SelectedFile = file;
                SelectedFormat = fmt;
                AvailableFormats = ImageConversionService.GetAvailableOutputFormats(file);
                IsSvgSelected = ImageConversionService.IsSvg(file);
                try
                {
                    SelectedTags = converter.ReadTags(file);
                }
                catch (Exception ex)
                {
                    SelectedTagsError = ex.Message;
                    SelectedTags = [];
                }
            }
        }

        BuildBreadcrumbs();
    }

    public IActionResult OnPostConvert(string inputPath, string outputFormat, float scale = 1.0f, string? tag = null)
    {
        if (!System.IO.File.Exists(inputPath))
            return BadRequest("File not found.");

        try
        {
            var result = converter.Convert(inputPath, outputFormat, scale, tag);
            string baseName = Path.GetFileNameWithoutExtension(inputPath);
            string downloadName = baseName + result.FileExtension;
            return new FileContentResult(result.Data, result.ContentType)
            {
                FileDownloadName = downloadName
            };
        }
        catch (Exception ex)
        {
            return BadRequest(ex.Message);
        }
    }

    private static string ResolveDirectory(string? dir)
    {
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            return dir;
        return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    private void PopulateEntries()
    {
        try
        {
            var di = new DirectoryInfo(CurrentDirectory);
            ParentDirectory = di.Parent?.FullName;

            SubDirectories = di.GetDirectories()
                .Where(d => !d.Name.StartsWith('.'))
                .OrderBy(d => d.Name)
                .ToList();

            ImageFiles = di.GetFiles()
                .Where(f => AllowedExtensions.Contains(f.Extension))
                .OrderBy(f => f.Name)
                .ToList();
        }
        catch
        {
            SubDirectories = [];
            ImageFiles = [];
        }
    }

    private void BuildBreadcrumbs()
    {
        var parts = CurrentDirectory.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var crumbs = new List<Breadcrumb>();
        string accumulated = Path.IsPathRooted(CurrentDirectory) ? Path.DirectorySeparatorChar.ToString() : "";

        foreach (var part in parts)
        {
            accumulated = Path.Combine(accumulated, part);
            crumbs.Add(new Breadcrumb(part, accumulated));
        }

        Breadcrumbs = crumbs;
    }

    public record Breadcrumb(string Label, string Path);
}


