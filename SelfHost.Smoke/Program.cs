using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using SelfHost;

if (args.FirstOrDefault() == "--room-lifetime")
{
    await RoomLifetimeChecks.RunAsync();
    return;
}

var uri = args.FirstOrDefault() ?? "http://localhost:5080";
using var handler = new HttpClientHandler();
using var http = new HttpClient(handler) { BaseAddress = new Uri(uri), Timeout = TimeSpan.FromSeconds(15) };
await http.GetStringAsync("/health");

void Check(bool ok, string label)
{
    if (!ok) throw new Exception("FAIL: " + label);
    Console.WriteLine("PASS: " + label);
}

if (Environment.GetEnvironmentVariable("ACCESS_PASSWORD") is { Length: > 0 } password)
{
    foreach (var path in new[] { "/", "/probe.js", "/config.js", "/api/v1/info/host", "/media/id/Video/test.mp4", "/avatars/id" })
        Check((await http.GetAsync(path)).StatusCode == HttpStatusCode.Unauthorized, $"Protected: {path}");
    foreach (var hub in new[] { "/sionline", "/sihost" })
        Check((await http.PostAsync(hub + "/negotiate", null)).StatusCode == HttpStatusCode.Unauthorized, $"Protected: {hub}");
    Check((await http.PostAsJsonAsync("/_login", "")).StatusCode == HttpStatusCode.Unauthorized, "Wrong password");
    Check((await http.PostAsJsonAsync("/_login", password)).StatusCode == HttpStatusCode.NoContent, "Site login");
}

Check((await http.GetStringAsync("/probe")).Contains("GameRunner"), "Browser probe page served");
Check((await http.GetStringAsync("/probe.js")).Contains("negotiateVersion=1"), "Browser probe script served");
Check((await http.GetStringAsync("/")).Contains("reactHost"), "SIOnline SPA served");
Check((await http.GetStringAsync("/config.js")).Contains("selfHosted: true"), "Same-origin self-hosted configuration served");
var avatarBytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+afo0AAAAASUVORK5CYII=");
var avatarUpload = await http.PostAsync("/api/local/avatars", new ByteArrayContent(avatarBytes));
Check(avatarUpload.IsSuccessStatusCode, "Local avatar upload");
var avatarUri = (await avatarUpload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("uri").GetString()!;
using (var avatarImage = await http.GetAsync(avatarUri))
    Check(avatarImage.Content.Headers.ContentType?.MediaType == "image/png" &&
        (await avatarImage.Content.ReadAsByteArrayAsync()).SequenceEqual(avatarBytes), "Avatar is served to other participants");
Check((await http.PostAsync("/api/local/avatars", new StringContent("<svg></svg>"))).StatusCode == HttpStatusCode.BadRequest,
    "Non-image avatar is rejected");
Check((await http.PostAsync("/api/local/avatars", new ByteArrayContent(new byte[1024 * 1024 + 1]))).StatusCode == HttpStatusCode.BadRequest,
    "Oversized avatar is rejected");

async Task<OutgoingMessage> WaitMessage(Channel<OutgoingMessage> inbox, Func<OutgoingMessage, bool> predicate)
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    while (await inbox.Reader.WaitToReadAsync(deadline.Token))
        while (inbox.Reader.TryRead(out var message))
            if (predicate(message)) return message;
    throw new Exception("Message not received");
}

HubConnection Connect(string path)
{
    var connection = new HubConnectionBuilder().WithUrl(uri + path, o => o.Cookies = handler.CookieContainer).AddMessagePackProtocol().Build();
    connection.ServerTimeout = TimeSpan.FromSeconds(20);
    return connection;
}
await using var lobby = Connect("/sionline");
await lobby.StartAsync();
Check((await lobby.InvokeAsync<GamesSlice>("GetGamesSlice", 0)).IsLastSlice, "MessagePack lobby slice");
await using var jsonLobby = new HubConnectionBuilder().WithUrl(uri + "/sionline", o => o.Cookies = handler.CookieContainer).Build();
await jsonLobby.StartAsync();
Check((await jsonLobby.InvokeAsync<GamesSlice>("GetGamesSlice", 0)).IsLastSlice, "JSON transport for browser probe");

using var package = new MemoryStream();
using (var zip = new ZipArchive(package, ZipArchiveMode.Create, true))
{
    using (var writer = new StreamWriter(zip.CreateEntry("content.xml").Open()))
        writer.Write("""
            <?xml version="1.0" encoding="utf-8"?>
            <package name="Smoke Package" version="4" id="smoke" xmlns="http://vladimirkhil.com/siq">
              <rounds><round name="Round 1" type="standart"><themes><theme name="Math"><questions>
                <question price="100"><scenario><atom type="text">2 + 2?</atom></scenario><right><answer>4</answer></right></question>
              </questions></theme></themes></round></rounds>
            </package>
            """);
    using (var image = zip.CreateEntry("Images/test.txt").Open())
        image.Write("media-check"u8);
    using (var html = new StreamWriter(zip.CreateEntry("Html/test%20question.html").Open()))
        html.Write("<!doctype html><meta charset=utf-8><script>document.title='HTML question';</script>");
    using var percentImage = zip.CreateEntry("Images/literal%2520.txt").Open();
    percentImage.Write("percent-check"u8);
}
package.Position = 0;
var upload = await http.PostAsync("/api/local/packages", new StreamContent(package));
var uploadText = await upload.Content.ReadAsStringAsync();
Check(upload.IsSuccessStatusCode, "SIQ upload and validation: " + uploadText);
var packageId = JsonDocument.Parse(uploadText).RootElement.GetProperty("packageId").GetString()!;
var localPackages = new PackageStore();
package.Position = 0;
var localId = await localPackages.UploadAsync(package, CancellationToken.None);
using (var document = localPackages.Open(localId, uri))
{
    var media = document.TryGetMedia(new SIPackages.ContentItem
        { Type = "image", Value = "test.txt", IsRef = true });
    Check(media?.Uri?.AbsoluteUri == $"{uri}/media/{localId}/Images/test.txt", "ZIP package media exposes a URI to GameRunner");
    var percentMedia = document.TryGetMedia(new SIPackages.ContentItem
        { Type = "image", Value = "literal%20.txt", IsRef = true });
    Check(percentMedia?.Uri?.AbsoluteUri == $"{uri}/media/{localId}/Images/literal%2520.txt",
        "Logical media filenames preserve literal percent sequences");
}
Check(await http.GetStringAsync($"/media/{packageId}/Images/test.txt") == "media-check", "Package media serving");
foreach (var (range, expected) in new[] { ("bytes=2-5", "dia-"), ("bytes=-5", "check"), ("bytes=11-", "") })
{
    using var get = new HttpRequestMessage(HttpMethod.Get, $"/media/{packageId}/Images/test.txt");
    get.Headers.Range = System.Net.Http.Headers.RangeHeaderValue.Parse(range);
    using var result = await http.SendAsync(get);
    Check(result.StatusCode == (expected == "" ? HttpStatusCode.RequestedRangeNotSatisfiable : HttpStatusCode.PartialContent)
        && result.Content.Headers.ContentRange?.Length == 11 && await result.Content.ReadAsStringAsync() == expected, range);
}
Check(await http.GetStringAsync($"/media/{packageId}/Images/literal%2520.txt") == "percent-check",
    "Escaped media filename round trip");
Check((await http.GetAsync($"/media/{packageId}/content.xml")).StatusCode == HttpStatusCode.NotFound, "Answers are not exposed as media");
using (var htmlResponse = await http.GetAsync($"/media/{packageId}/Html/test%20question.html"))
{
    Check(htmlResponse.IsSuccessStatusCode && htmlResponse.Content.Headers.ContentType?.MediaType == "text/html",
        "HTML package questions are served with their content type");
    var policy = string.Join(";", htmlResponse.Headers.GetValues("Content-Security-Policy"));
    Check(policy.Contains("sandbox allow-scripts") && !policy.Contains("allow-same-origin") &&
        policy.Contains("'unsafe-inline'") && policy.Contains("'unsafe-eval'"),
        "HTML scripts run in an isolated sandbox");
}
Check((await http.PostAsync("/api/local/packages", new StringContent("not a zip"))).StatusCode == HttpStatusCode.BadRequest, "Malformed upload rejected");

var request = new
{
    roomSettings = new { hostName = "Host", showman = new { name = "Host", type = "Human", gender = "Male", avatarUri = "" },
        players = new[] { new { name = "", type = "Human", gender = "Male", avatarUri = "" } },
        name = "Smoke room", password = "secret", voiceChatUri = "", isPrivate = false, isAutomatic = false },
    rulesSettings = new { preloadRoundContent = false, readingSpeed = 100, managed = true },
    timeSettings = new { }, language = "en-US",
    packageInfo = new { type = "LibraryItem", uri = packageId }, computerAccounts = Array.Empty<object>()
};
var createdEvent = new TaskCompletionSource<GameInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
lobby.On<GameInfo>("GameCreated", value => createdEvent.TrySetResult(value));
var created = await http.PostAsJsonAsync("/api/v2/games", request);
var createdText = await created.Content.ReadAsStringAsync();
Check(created.StatusCode == HttpStatusCode.Created, "Real GameRunner game creation: " + createdText);
var id = JsonDocument.Parse(createdText).RootElement.GetProperty("gameId").GetInt32();
Check((await createdEvent.Task.WaitAsync(TimeSpan.FromSeconds(10))).GameID == id, "Lobby GameCreated event");
Check((await lobby.InvokeAsync<GamesSlice>("GetGamesSlice", id)).Data.First().Mode == "Tv", "Lobby mode matches SIOnline contract");

await using var host = Connect("/sihost");
await using var player = Connect("/sihost");
var hostInbox = Channel.CreateUnbounded<OutgoingMessage>();
var playerInbox = Channel.CreateUnbounded<OutgoingMessage>();
host.On<OutgoingMessage>("Receive", msg => hostInbox.Writer.TryWrite(msg));
player.On<OutgoingMessage>("Receive", msg => playerInbox.Writer.TryWrite(msg));
await host.StartAsync();
await player.StartAsync();
Check(await host.InvokeAsync<string>("JoinGame2", new JoinRequest(id, "Host", "Showman", "Male", "bad")) == "WrongPassword", "Wrong password rejected");
Check(await host.InvokeAsync<string>("JoinGame2", new JoinRequest(id, "Host", "Showman", "Male", "secret")) == "Success", "Showman joined real engine");
Check(await player.InvokeAsync<string>("JoinGame2", new JoinRequest(id, "Player", "Player", "Male", "secret")) == "Success", "Player joined real engine");
Check((await host.InvokeAsync<GameInfo>("TryGetGameInfo", id)).Persons.Any(p => p.Name == "Player" && p.IsOnline), "Engine person snapshot");
await player.InvokeAsync("SendMessage", new IncomingMessage($"AVATAR\nimage\n{avatarUri}", true, "Player", "@"));
await WaitMessage(hostInbox, msg => msg.Text.Contains(avatarUri));
Console.WriteLine("PASS: Player avatar is broadcast by GameRunner");

await host.InvokeAsync("SendMessage", new IncomingMessage("INFO", true, "forged", "@"));
await WaitMessage(hostInbox, msg => msg.Text.StartsWith("OPTIONS2\n"));
Console.WriteLine("PASS: Real engine INFO -> OPTIONS2 response");
await player.InvokeAsync("SendMessage", new IncomingMessage("hello", false, "Host", "*"));
var chat = await WaitMessage(hostInbox, msg => !msg.IsSystem && msg.Text == "hello");
Check(chat.Sender == "Player", "Spoofed sender ignored");
await player.InvokeAsync("SendMessage", new IncomingMessage("DISCONNECT\nHost\n+", false, "Host", "@"));
await WaitMessage(hostInbox, msg => !msg.IsSystem && msg.Text.StartsWith("DISCONNECT"));
Check((await host.InvokeAsync<GameInfo>("TryGetGameInfo", id)).Persons.Any(p => p.Name == "Host" && p.IsOnline), "Chat text cannot execute engine commands");
await host.InvokeAsync("SendMessage", new IncomingMessage("PIN", true, "Host", "@"));
var pinMessage = await WaitMessage(hostInbox, msg => msg.Text.StartsWith("PIN\n"));
var pin = int.Parse(pinMessage.Text.Split('\n')[1]);
Check(pin is >= 100000 and < 1000000 && (await http.GetFromJsonAsync<JsonElement>($"/api/v1/games?pin={pin}")).GetProperty("gameId").GetInt32() == id,
    "Engine PIN matches REST lookup");
try
{
    await player.InvokeAsync("SendMessage", new IncomingMessage("DISCONNECT\nHost\n+", true, "Host", "@"));
    throw new Exception("Internal command was accepted");
}
catch (HubException) { Console.WriteLine("PASS: Internal DISCONNECT command rejected"); }
await host.InvokeAsync("SendMessage", new IncomingMessage("SET_OPTIONS\nHideImageOnAnswerAndPause\ntrue", true, "Host", "@"));
await WaitMessage(playerInbox, msg => msg.Text.Contains("HideImageOnAnswerAndPause\ntrue"));
Console.WriteLine("PASS: GameRunner settings broadcast to another player");

await player.StopAsync();
await player.StartAsync();
Check(await player.InvokeAsync<string>("JoinGame2", new JoinRequest(id, "Player", "Player", "Male", "secret")) == "Success", "Disconnect and rejoin");
await host.InvokeAsync("SendMessage", new IncomingMessage("START", true, "Host", "@"));
await WaitMessage(hostInbox, msg => msg.Text.StartsWith("STAGE\n") && !msg.Text.Contains("Before"));
Console.WriteLine("PASS: Original engine starts the game");
Console.WriteLine("ALL SMOKE CHECKS PASSED");
