using System.Text.Json.Serialization;
using Microsoft.AspNetCore.StaticFiles;
using SI.GameServer.Contract;
using SelfHost;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddSignalR(o => o.MaximumReceiveMessageSize = 32768)
    .AddJsonProtocol(o => o.PayloadSerializerOptions.PropertyNamingPolicy = null)
    .AddMessagePackProtocol();
builder.Services.AddSingleton<PackageStore>();
builder.Services.AddSingleton<AvatarStore>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<GameRegistry>();
builder.Services.AddHostedService<EmptyRoomCleanup>();
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = PackageStore.MaxBytes);
var app = builder.Build();
// Use a configured, trusted base URL; do not generate game links from arbitrary Host headers.
var publicUri = (builder.Configuration["PublicUrl"] ?? "http://localhost:5080").TrimEnd('/') + "/";
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    if (context.Request.Path.StartsWithSegments("/media"))
    {
        // HTML questions need inline scripts (some packages decode scripts using Function).
        // Omit allow-same-origin even when the client iframe requests it: package code must
        // never share the app's origin or gain access to its DOM/storage.
        context.Response.Headers.ContentSecurityPolicy =
            "sandbox allow-scripts allow-presentation; default-src 'none'; " +
            "script-src 'unsafe-inline' 'unsafe-eval' http: https: blob:; " +
            "style-src 'unsafe-inline' http: https:; img-src http: https: data: blob:; " +
            "media-src http: https: data: blob:; font-src http: https: data:; " +
            "connect-src http: https:; worker-src blob:";
    }
    await next();
});
app.UseSitePassword(publicUri);
app.UseSIOnline();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/health", () => Results.Ok(new { status = "ok", prototype = true }));
app.MapGet("/api/si/servers/", () => new[] { new { uri = publicUri.TrimEnd('/'), protocolVersion = 2 } });
app.MapGet("/api/v1/info/bots", () => Array.Empty<string>());
app.MapGet("/api/v1/info/storage-filter/{storageId}", () => new { packages = new { }, tags = Array.Empty<string>() });
app.MapGet("/api/v1/info/host", () => new
{
    name = "Local SIGame prototype", host = new Uri(publicUri).Host, port = 0,
    siHosts = new Dictionary<string, string>(), contentPublicBaseUrls = new[] { publicUri + "media/", publicUri + "avatars/" },
    license = "Experimental self-host using the original SI engine. LAN/VPN use only.",
    maxPackageSizeMb = PackageStore.MaxPackageSizeMb, contentInfos = Array.Empty<object>(), storageInfos = Array.Empty<object>()
});
app.MapGet("/api/v1/games", (int pin, GameRegistry games) => games.FindPin(pin) is { IsPrivate: false } game
    ? Results.Ok(new { hostUri = publicUri, gameId = game.Id }) : Results.NotFound());
app.MapPost("/api/local/packages", async (HttpRequest request, PackageStore packages, CancellationToken cancellation) =>
{
    try { return Results.Ok(new { packageId = await packages.UploadAsync(request.Body, cancellation, request.ContentLength) }); }
    catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException or ArgumentException or FormatException)
    { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapPost("/api/local/avatars", async (HttpRequest request, AvatarStore avatars, CancellationToken cancellation) =>
{
    if (request.ContentLength > AvatarStore.MaxBytes) return Results.BadRequest(new { error = "Avatar exceeds 1 MiB." });
    try { return Results.Ok(new { uri = publicUri + "avatars/" + await avatars.UploadAsync(request.Body, cancellation) }); }
    catch (InvalidDataException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapGet("/avatars/{id}", (string id, AvatarStore avatars) =>
    avatars.Find(id) is { } avatar ? Results.File(avatar.Bytes, avatar.ContentType) : Results.NotFound());
app.MapPost("/api/v2/games", async (RunGameRequest2 request, GameRegistry games) =>
{
    try
    {
        var game = await games.CreateAsync(request, publicUri);
        return Results.Created($"/api/local/games/{game.Id}", new { hostUri = publicUri, gameId = game.Id, isHost = true });
    }
    catch (Exception ex) when (ex is InvalidDataException or ArgumentException or NotSupportedException)
    { return Results.BadRequest(new { code = (int)GameCreationResultCode.WrongGameSettings, detail = ex.Message }); }
});
// Separate local endpoint exposes a room PIN only to someone who knows its password.
app.MapPost("/api/local/games/{id:int}/pin", (int id, PinRequest request, GameRegistry games) =>
    games.Find(id) is { } game && request.Password == game.Password
        ? Results.Ok(new { pin = game.Pin }) : Results.NotFound());
var mediaTypes = new FileExtensionContentTypeProvider();
app.MapGet("/media/{packageId}/{**path}", (string packageId, string path, PackageStore packages, HttpResponse response) =>
{
    var stream = packages.OpenMedia(packageId, path, response);
    if (stream is null) return Results.NotFound();
    mediaTypes.TryGetContentType(path, out var mime);
    return Results.File(stream, mime ?? "application/octet-stream", enableRangeProcessing: true);
});
app.MapHub<LobbyHub>("/sionline");
app.MapHub<HostHub>("/sihost");
app.Run();

internal sealed record PinRequest(string Password);
