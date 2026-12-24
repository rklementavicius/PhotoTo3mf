using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using PhotoTo3mf.Application.Interfaces;
using PhotoTo3mf.Application.Services;
using PhotoTo3mf.Infrastructure.Export;
using PhotoTo3mf.Infrastructure.Geometry;
using PhotoTo3mf.Infrastructure.Imaging;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddControllers()
    .AddJsonOptions(opts =>
    {
        opts.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.Configure<FormOptions>(opts =>
{
    opts.MultipartBodyLengthLimit = 100 * 1024 * 1024; // 100 MB max photo / .3mf upload
});

builder.Services.AddCors(opts =>
{
    opts.AddPolicy("LocalDev", policy =>
        policy.WithOrigins("http://localhost:5174", "http://127.0.0.1:5174")
              .AllowAnyHeader()
              .AllowAnyMethod()
              .WithExposedContentDisposition());
});

builder.Services.AddSingleton<IImageProcessingService, ImageProcessingService>();
builder.Services.AddSingleton<IMeshGeneratorService, MeshGeneratorService>();
builder.Services.AddSingleton<IThreeMfExporter, ThreeMfExporter>();
builder.Services.AddSingleton<IThreeMfRemapperService, ThreeMfRemapperService>();
builder.Services.AddSingleton<IFilamentPresetService, FilamentPresetService>();
builder.Services.AddScoped<IPhotoTo3mfPipeline, PhotoTo3mfPipeline>();

var app = builder.Build();

app.UseCors("LocalDev");
app.MapControllers();
app.MapGet("/api/health", () => Results.Ok(new { status = "ok", service = "PhotoTo3mf.Api" }));

app.Run();

internal static class CorsExtensions
{
    public static Microsoft.AspNetCore.Cors.Infrastructure.CorsPolicyBuilder WithExposedContentDisposition(
        this Microsoft.AspNetCore.Cors.Infrastructure.CorsPolicyBuilder policy) =>
        policy.WithExposedHeaders("Content-Disposition");
}
