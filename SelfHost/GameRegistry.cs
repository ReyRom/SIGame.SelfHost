using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using SI.GameServer.Contract;

namespace SelfHost;

public sealed class GameRegistry(PackageStore packages, IHubContext<HostHub> host,
    IHubContext<LobbyHub> lobby, ILoggerFactory logs, TimeProvider clock) : IAsyncDisposable
{
    public static readonly TimeSpan EmptyRoomTimeout = TimeSpan.FromMinutes(5);
    private readonly ConcurrentDictionary<int, GameRoom> games = new();
    private readonly SemaphoreSlim creation = new(1);
    private int nextId;
    public GameRoom? Find(int id) => games.GetValueOrDefault(id);
    public GameRoom? FindPin(int pin) => games.Values.FirstOrDefault(g => g.Pin == pin);
    public GamesSlice Slice(int fromId) => new(games.Values.Where(g => !g.IsPrivate && g.Id >= fromId)
        .OrderBy(g => g.Id).Select(g => g.Info).ToArray(), true);

    public async Task<GameRoom> CreateAsync(RunGameRequest2 request, string publicUri)
    {
        if (request.RoomSettings is null || request.RulesSettings is null || request.TimeSettings is null || request.PackageInfo is null)
            throw new InvalidDataException("Missing game settings.");
        var room = request.RoomSettings;
        if (string.IsNullOrWhiteSpace(room.HostName) || room.HostName.Length > 40 || room.HostName.Any(char.IsControl) ||
            room.HostName is "@" or "*" || room.HostName.StartsWith('_') || room.Showman is null ||
            room.Players is null || room.Players.Length is < 1 or > 12 || room.Players.Any(p => p is null) ||
            room.IsAutomatic || request.ComputerAccounts is { Length: > 0 } ||
            room.Showman.Type != SI.Contracts.Models.AccountType.Human || room.Players.Any(p => p.Type != SI.Contracts.Models.AccountType.Human))
            throw new InvalidDataException("Prototype supports a human host, a human showman and 1–12 human player seats.");
        if (request.Language is not ("ru-RU" or "en-US")) throw new InvalidDataException("Language must be ru-RU or en-US.");
        if (request.RulesSettings.GameMode != SI.Contracts.GameMode.Classic)
            throw new InvalidDataException("Only classic mode is supported by this prototype.");
        var packageId = request.PackageInfo.Uri?.OriginalString ?? "";
        if (!Guid.TryParseExact(packageId, "N", out _)) throw new InvalidDataException("Use an uploaded package ID as packageInfo.uri.");
        await creation.WaitAsync();
        try
        {
            if (games.Count >= 16) throw new InvalidDataException("Room limit reached; empty rooms close automatically after five minutes.");
            // Empty names in SIOnline are free seats; SICore uses a special marker instead.
            if (string.IsNullOrEmpty(room.Showman.Name)) room.Showman.Name = SICore.Constants.FreePlace;
            foreach (var player in room.Players)
                if (string.IsNullOrEmpty(player.Name)) player.Name = SICore.Constants.FreePlace;
            var document = packages.Open(packageId, publicUri);
            try
            {
                int pin;
                do { pin = System.Security.Cryptography.RandomNumberGenerator.GetInt32(100000, 1000000); }
                while (FindPin(pin) is not null);
                var game = new GameRoom(Interlocked.Increment(ref nextId), pin, publicUri,
                    packageId, document, request, host, lobby, logs, clock);
                games[game.Id] = game;
                if (!game.IsPrivate) await lobby.Clients.All.SendAsync("GameCreated", game.Info);
                return game;
            }
            catch { document.Dispose(); throw; }
        }
        finally { creation.Release(); }
    }

    public async Task RemoveEmptyRoomsAsync()
    {
        foreach (var room in games.Values)
        {
            try
            {
                if (!await room.TryCloseIfEmptyAsync(EmptyRoomTimeout) || !games.TryRemove(room.Id, out _)) continue;
                if (!room.IsPrivate) await lobby.Clients.All.SendAsync("GameDeleted", room.Id);
                logs.CreateLogger<GameRegistry>().LogInformation("Closed empty game {Id}", room.Id);
            }
            catch (Exception ex)
            {
                logs.CreateLogger<GameRegistry>().LogError(ex, "Could not clean up empty game {Id}", room.Id);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var game in games.Values) await game.DisposeAsync();
        games.Clear();
    }
}
