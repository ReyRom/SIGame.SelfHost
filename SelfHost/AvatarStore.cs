using System.Security.Cryptography;

namespace SelfHost;

/// <summary>Bounded in-memory PNG/JPEG storage, addressed by content hash.</summary>
public sealed class AvatarStore
{
    public const int MaxBytes = 1024 * 1024;
    private readonly Dictionary<string, Avatar> avatars = new();
    public sealed record Avatar(byte[] Bytes, string ContentType);

    public async Task<string> UploadAsync(Stream source, CancellationToken cancellation)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int length;
        while ((length = await source.ReadAsync(chunk, cancellation)) > 0)
        {
            if (buffer.Length + length > MaxBytes) throw new InvalidDataException("Avatar exceeds 1 MiB.");
            await buffer.WriteAsync(chunk.AsMemory(0, length), cancellation);
        }
        var bytes = buffer.ToArray();
        var png = bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var jpeg = bytes.Length >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255;
        if (!png && !jpeg) throw new InvalidDataException("Only PNG and JPEG are supported.");
        var id = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        lock (avatars)
        {
            if (!avatars.ContainsKey(id))
            {
                if (avatars.Count >= 256) throw new InvalidDataException("Avatar storage is full.");
                avatars[id] = new(bytes, png ? "image/png" : "image/jpeg");
            }
        }
        return id;
    }

    public Avatar? Find(string id)
    {
        lock (avatars) return avatars.GetValueOrDefault(id);
    }
}
