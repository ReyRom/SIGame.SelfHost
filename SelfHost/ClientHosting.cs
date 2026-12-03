using Microsoft.Extensions.FileProviders;

namespace SelfHost;

/// <summary>Hosts the built SIOnline SPA and injects a same-origin local-server configuration.</summary>
internal static class ClientHosting
{
    public static void UseSIOnline(this WebApplication app)
    {
        app.MapGet("/probe", () => Results.File(Path.Combine(app.Environment.WebRootPath, "index.html"), "text/html"));
        var source = Path.GetFullPath(app.Configuration["ClientPath"] ??
            Path.Combine(app.Environment.ContentRootPath, "..", "SIOnline", "dist"));

        if (!File.Exists(Path.Combine(source, "index.html")))
        {
            app.Logger.LogWarning("SIOnline client not built. Run npm run build-dev in SIOnline. Serving the probe only.");
            return;
        }

        var clientFiles = new PhysicalFileProvider(source);
        app.Lifetime.ApplicationStopped.Register(clientFiles.Dispose);
        app.MapGet("/config.js", (HttpResponse response) =>
        {
            response.Headers.CacheControl = "no-store";
            return Results.Text("""
                var config = {
                  selfHosted: true,
                  serverUri: window.location.origin,
                  rootUri: '/',
                  rewriteUrl: true,
                  registerServiceWorker: false,
                  enableNoSleep: false,
                  askForConsent: false,
                  siStatisticsServiceUri: '',
                  appRegistryServiceUri: ''
                };
                var firebaseConfig = null;
                var onLoad = function () {};
                """, "application/javascript");
        });
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = clientFiles });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = clientFiles });

        var assetsPath = Path.GetFullPath(Path.Combine(source, "..", "assets"));
        if (Directory.Exists(assetsPath))
        {
            var assets = new PhysicalFileProvider(assetsPath);
            app.Lifetime.ApplicationStopped.Register(assets.Dispose);
            app.UseStaticFiles(new StaticFileOptions { FileProvider = assets, RequestPath = "/assets" });
        }

        app.MapFallbackToFile("index.html", new StaticFileOptions { FileProvider = clientFiles });
    }
}
