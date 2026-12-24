using System.IO;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using PhotoTo3mf.Api.Controllers;
using PhotoTo3mf.Application.Interfaces;
using PhotoTo3mf.Application.Services;
using PhotoTo3mf.Infrastructure.Export;
using PhotoTo3mf.Infrastructure.Geometry;
using PhotoTo3mf.Infrastructure.Imaging;

namespace PhotoTo3mf.Desktop;

public sealed class EmbeddedServerHost : IAsyncDisposable
{
    private WebApplication? _app;
    private string? _pendingStartupFile;

    public string BaseUrl { get; private set; } = string.Empty;

    public async Task StartAsync(string? startupFilePath)
    {
        if (!string.IsNullOrWhiteSpace(startupFilePath) && File.Exists(startupFilePath))
        {
            _pendingStartupFile = startupFilePath;
        }

        string wwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        Directory.CreateDirectory(wwwroot);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = wwwroot
        });

        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        // Bind to an ephemeral free localhost port (127.0.0.1:0)
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Limits.MaxRequestBodySize = 100 * 1024 * 1024;
        });

        builder.Services
            .AddControllers()
            .AddApplicationPart(typeof(ConversionController).Assembly)
            .AddJsonOptions(opts =>
            {
                opts.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            });

        builder.Services.Configure<FormOptions>(opts =>
        {
            opts.MultipartBodyLengthLimit = 100 * 1024 * 1024;
        });

        builder.Services.AddSingleton<IImageProcessingService, ImageProcessingService>();
        builder.Services.AddSingleton<IMeshGeneratorService, MeshGeneratorService>();
        builder.Services.AddSingleton<IThreeMfExporter, ThreeMfExporter>();
        builder.Services.AddSingleton<IThreeMfRemapperService, ThreeMfRemapperService>();
        builder.Services.AddSingleton<IFilamentPresetService, FilamentPresetService>();
        builder.Services.AddScoped<IPhotoTo3mfPipeline, PhotoTo3mfPipeline>();

        _app = builder.Build();

        var fileProvider = new PhysicalFileProvider(wwwroot);
        _app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
        _app.UseStaticFiles(new StaticFileOptions { FileProvider = fileProvider });

        _app.MapControllers();
        _app.MapGet("/api/health", () => Results.Ok(new { status = "ok", service = "PhotoTo3mf.Desktop" }));

        // One-shot startup file delivery when user opens a .3mf or photo via "Open with" / drag-onto-exe
        _app.MapGet("/api/desktop/startup-file", async (HttpContext ctx) =>
        {
            string? path = Interlocked.Exchange(ref _pendingStartupFile, null);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return Results.NoContent();

            string name = Path.GetFileName(path);
            ctx.Response.Headers["X-Startup-Filename"] = Uri.EscapeDataString(name);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string contentType = ext switch
            {
                ".3mf" => "model/3mf",
                ".png" => "image/png",
                ".jpg" or ".jpeg" or ".jfif" => "image/jpeg",
                ".webp" => "image/webp",
                ".bmp" => "image/bmp",
                _ => "application/octet-stream"
            };

            byte[] bytes = await File.ReadAllBytesAsync(path);
            return Results.File(bytes, contentType, name);
        });

        await _app.StartAsync();

        var server = _app.Services.GetRequiredService<IServer>();
        var addresses = server.Features.Get<IServerAddressesFeature>();
        BaseUrl = addresses?.Addresses.FirstOrDefault()
            ?? throw new InvalidOperationException("Failed to resolve embedded HTTP server address.");
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _app.StopAsync(cts.Token);
            }
            catch
            {
                // Ignore shutdown exceptions
            }
            await _app.DisposeAsync();
            _app = null;
        }
    }
}
