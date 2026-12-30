using MudBlazor.Services;
using SamsungFumoScraper.Components;
using SamsungFumoScraper.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddMudServices();
builder.Services.AddSingleton<FumoScraperService>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStaticFiles();
app.UseAntiforgery();

app.MapGet("/api/download-ota/{token:guid}", async (
    Guid token,
    FumoScraperService scraperService,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    if (!scraperService.TryGetDownload(token, out var entry) || entry == null)
    {
        return Results.NotFound(new { error = "Token de download inválido ou expirado." });
    }

    using var upstream = await scraperService.OpenDownloadStreamAsync(entry, cancellationToken);
    if (!upstream.IsSuccessStatusCode)
    {
        return Results.StatusCode((int) upstream.StatusCode);
    }

    httpContext.Response.ContentType = "application/octet-stream";
    httpContext.Response.Headers.ContentDisposition = $"attachment; filename=\"{entry.FileName}\"";
    if (upstream.Content.Headers.ContentLength.HasValue)
    {
        httpContext.Response.ContentLength = upstream.Content.Headers.ContentLength.Value;
    }

    await using var stream = await upstream.Content.ReadAsStreamAsync(cancellationToken);
    await stream.CopyToAsync(httpContext.Response.Body, 256 * 1024, cancellationToken);
    return Results.Empty;
});

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();