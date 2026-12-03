using SIPackages.Containers;
using SIPackages.Core;

namespace SelfHost;

/// <summary>
/// Keeps ZIP-backed reads but supplies public media URIs expected by the game engine.
/// The upstream ZIP container exposes streams only, which is insufficient for remote players.
/// </summary>
internal sealed class WebPackageContainer(ISIPackageContainer inner, string mediaBaseUri) : ISIPackageContainer
{
    public MediaInfo? TryGetMedia(string category, string name)
    {
        var media = inner.TryGetMedia(category, name);
        if (!media.HasValue) return null;
        var path = string.Join('/', (category + "/" + name).Split('/')
            .Select(Uri.EscapeDataString));
        return new MediaInfo(() => media.Value.Stream!, media.Value.StreamLength ?? 0, new Uri(mediaBaseUri + path));
    }

    public IEnumerable<string> GetEntries(string category) => inner.GetEntries(category);
    public long GetStreamLength(string name) => inner.GetStreamLength(name);
    public long GetStreamLength(string category, string name) => inner.GetStreamLength(category, name);
    public StreamInfo? GetStream(string name, bool read = true) => inner.GetStream(name, read);
    public StreamInfo? GetStream(string category, string name, bool read = true) => inner.GetStream(category, name, read);
    public void CreateStream(string name) => inner.CreateStream(name);
    public void CreateStream(string category, string name) => inner.CreateStream(category, name);
    public Task CreateStreamAsync(string category, string name, Stream stream, CancellationToken cancellationToken = default) =>
        inner.CreateStreamAsync(category, name, stream, cancellationToken);
    public bool DeleteStream(string name) => inner.DeleteStream(name);
    public bool DeleteStream(string category, string name) => inner.DeleteStream(category, name);
    public ISIPackageContainer CopyTo(Stream stream, bool close, out bool isNew) =>
        new WebPackageContainer(inner.CopyTo(stream, close, out isNew), mediaBaseUri);
    public void Flush() => inner.Flush();
    public void Dispose() => inner.Dispose();
}
