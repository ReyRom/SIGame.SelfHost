using SICore.Clients;
using SICore.Contracts;
using SICore.Models;
using SICore.Results;

namespace SelfHost;

internal sealed class EngineHost(ILogger<EngineHost> logger) : IGameHost
{
    public SICore.Models.HostOptions Options { get; } = new();
    public int MaxImageSizeKb => 10240;
    public int MaxAudioSizeKb => 51200;
    public int MaxVideoSizeKb => 102400;
    public bool AreCustomAvatarsSupported => false;
    public void SendError(Exception exc, bool isWarning = false) => logger.LogError(exc, "Game engine error");
    public void SaveReport(GameResult result) => logger.LogInformation("Game report received");
    public string? GetAd(string localization, out int adId) { adId = 0; return null; }
    public void LogWarning(string message) => logger.LogWarning("{Message}", message);
}

internal sealed class PackageShare(string baseUri) : IFileShare
{
    public string CreateResourceUri(ResourceKind resourceKind, Uri relativePath) =>
        resourceKind == ResourceKind.Package
            ? baseUri + string.Join('/', relativePath.OriginalString.Split('/').Select(segment => Uri.EscapeDataString(Uri.UnescapeDataString(segment))))
            : "";
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class NoAvatars : IAvatarHelper
{
    public bool FileExists(string fileName) => false;
    public (ErrorCode, string)? ExtractAvatarData(string base64data, string fileName) => null;
    public void AddFile(string sourceFilePath, string fileName) => throw new NotSupportedException("Custom avatars are not supported by this prototype.");
}

internal sealed class RoomPin(int pin) : IPinHelper
{
    public int? Pin => pin;
    public int GeneratePin() => pin;
}
