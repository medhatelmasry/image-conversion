using svg2png_web.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorPages();
builder.Services.AddSingleton<ImageConversionService>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthorization();

// Inline preview endpoint – serves image files directly for <img> preview tags
app.MapGet("/api/preview", (string path, HttpContext ctx) =>
{
    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        return Results.NotFound();

    var ext = Path.GetExtension(path).ToLowerInvariant();
    var contentType = ext switch
    {
        ".svg"          => "image/svg+xml",
        ".png"          => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        _               => null
    };

    if (contentType is null) return Results.BadRequest("Unsupported file type.");
    return Results.File(File.ReadAllBytes(path), contentType);
});

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();

