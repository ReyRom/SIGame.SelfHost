using System.Collections.Concurrent;
using System.IO.Compression;
using SIPackages;
using SIPackages.Containers;

namespace SelfHost;

/// <summary>Stores bounded, validated SIQ archives; never fetches arbitrary client URLs.</summary>
public sealed class PackageStore
{
    public const int MaxPackageSizeMb = 512;
    public const long MaxBytes = MaxPackageSizeMb * 1024L * 1024;
    public const long MaxUnpackedBytes = 2L * 1024 * 1024 * 1024;
    private readonly ConcurrentDictionary<string, byte[]> packages = new();

    public async Task<string> UploadAsync(Stream source, CancellationToken cancellation)
    {
        if (packages.Count >= 32) throw new InvalidDataException("Prototype package limit reached; restart the server.");
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int length;
        while ((length = await source.ReadAsync(chunk, cancellation)) > 0)
        {
            if (buffer.Length + length > MaxBytes)
                throw new InvalidDataException($"Package exceeds {MaxPackageSizeMb} MiB.");
            await buffer.WriteAsync(chunk.AsMemory(0, length), cancellation);
        }
        var bytes = buffer.ToArray();
        using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        {
            if (zip.Entries.Count > 10000 || zip.Entries.Sum(e => e.Length) > MaxUnpackedBytes)
                throw new InvalidDataException("Too much unpacked package content.");
            if (zip.GetEntry("content.xml") is null) throw new InvalidDataException("Missing content.xml.");
            foreach (var entry in zip.Entries)
                if (entry.FullName.Contains('\\') || entry.FullName.StartsWith('/') || entry.FullName.Split('/').Contains(".."))
                    throw new InvalidDataException("Invalid archive entry path.");
        }
        using (var document = SIDocument.Load(new MemoryStream(bytes)))
            if (document.Package.Rounds.Count == 0) throw new InvalidDataException("Package has no rounds.");
        var id = Guid.NewGuid().ToString("N");
        packages[id] = bytes;
        return id;
    }

    public SIDocument Open(string id, string publicUri)
    {
        if (!packages.TryGetValue(id, out var bytes)) throw new InvalidDataException("Unknown package ID. Upload a .siq first.");
        var container = new WebPackageContainer(PackageContainerFactory.GetPackageContainer(new MemoryStream(bytes)),
            $"{publicUri.TrimEnd('/')}/media/{id}/");
        try { return SIDocument.Load(container); }
        catch { container.Dispose(); throw; }
    }

    public byte[]? ReadMedia(string id, string path)
    {
        // Do not expose content.xml: it contains all correct answers.
        if (!packages.TryGetValue(id, out var bytes) ||
            !(path.StartsWith("Images/", StringComparison.Ordinal) ||
              path.StartsWith("Audio/", StringComparison.Ordinal) ||
              path.StartsWith("Video/", StringComparison.Ordinal) ||
              path.StartsWith("Html/", StringComparison.Ordinal))) return null;
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var entry = zip.GetEntry(path) ?? zip.Entries.FirstOrDefault(e => Uri.UnescapeDataString(e.FullName) == path);
        if (entry is null) return null;
        using var output = new MemoryStream();
        using var input = entry.Open();
        input.CopyTo(output);
        return output.ToArray();
    }
}
