using Microsoft.AspNetCore.SignalR;
using SI.GameServer.Contract;
using SICore;
using SICore.Network.Clients;
using SICore.Network.Configuration;
using SICore.Network.Servers;
using SIData;
using SIPackages;

namespace SelfHost;

/// <summary>Bridges authenticated hub connections to one real SICore game.</summary>
public sealed class GameRoom : IAsyncDisposable
{
    private readonly PrimaryNode node = new(new NodeConfiguration());
    private readonly Game game;
    private readonly SIDocument document;
    private readonly IHubContext<HostHub> hostHub;
    private readonly IHubContext<LobbyHub> lobbyHub;
    private readonly ILogger logger;
    private readonly SemaphoreSlim membership = new(1);
    private readonly SemaphoreSlim notifications = new(1);
    private readonly Dictionary<string, Client> clients = new();
    private readonly TimeProvider clock;
    private long? emptySince;
    private volatile GameInfo info;
    private bool disposed;
    public int Id { get; }
    public int Pin { get; }
    public bool IsPrivate { get; }
    public string HostName { get; }
    public string Password { get; }
    public GameInfo Info => info;

    public GameRoom(int id, int pin, string publicUri, string packageId, SIDocument document,
        RunGameRequest2 request, IHubContext<HostHub> hostHub, IHubContext<LobbyHub> lobbyHub, ILoggerFactory logs, TimeProvider clock)
    {
        Id = id;
        Pin = pin;
        IsPrivate = request.RoomSettings.IsPrivate;
        HostName = request.RoomSettings.HostName;
        Password = request.RoomSettings.Password;
        this.document = document;
        this.hostHub = hostHub;
        this.lobbyHub = lobbyHub;
        this.clock = clock;
        emptySince = clock.GetTimestamp();
        logger = logs.CreateLogger<GameRoom>();
        node.Error += (error, warning) => logger.LogError(error, "Engine node error in game {Id}", Id);
        var rules = string.Join(", ", new[] { request.RulesSettings.FalseStart ? "FalseStart" : null,
            request.RulesSettings.Oral ? "Oral" : null }.Where(rule => rule is not null));
        info = new(publicUri, id, request.RoomSettings.Name, request.Language, "Tv", HostName,
            document.Package.Name, !string.IsNullOrEmpty(Password), [], 0, 0, "", rules, "Created", "", false,
            DateTime.UtcNow.ToString("O"));
        game = GameRunner.CreateGame(node, request.RoomSettings, request.TimeSettings, request.RulesSettings,
            request.Language, document, new EngineHost(logs.CreateLogger<EngineHost>()),
            new PackageShare($"{publicUri}media/{packageId}/"), [], [], [], new NoAvatars(), new RoomPin(pin), null,
            request.RoomSettings.Name);
        game.PersonsChanged += (_, _, _) => UpdatePersons();
        game.Controller.StageChanged += (controller, stage, name, current, total) =>
        {
            info = info with { Stage = stage.ToString(), StageName = name, Started = stage.ToString() != "Created",
                ProgressCurrent = current, ProgressTotal = total };
            _ = NotifyChangedAsync();
        };
        // Dispatch outside the engine lock; disconnecting takes that same lock.
        game.DisconnectRequested += (senderGame, name) => { _ = Task.Run(() => KickAsync(name)); };
        game.Run();
        UpdatePersons();
    }

    private void UpdatePersons()
    {
        info = info with { Persons = game.GetInfo()
            .Select(p => new PersonInfo(p.IsOnline, p.Name, p.Role.ToString(), p.AuthSource?.ToString() ?? "", p.UserId ?? "")).ToArray() };
        _ = NotifyChangedAsync();
    }

    private async Task NotifyChangedAsync()
    {
        await notifications.WaitAsync();
        try
        {
            if (disposed) return;
            await hostHub.Clients.Group($"game:{Id}").SendAsync("GamePersonsChanged", Id, info.Persons);
            if (!IsPrivate) await lobbyHub.Clients.All.SendAsync("GameChanged", info);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Could not publish game update"); }
        finally { notifications.Release(); }
    }

    public async Task<string> JoinAsync(string connectionId, JoinRequest request)
    {
        if (!Enum.TryParse<GameRole>(request.Role, out var role) || !Enum.IsDefined(role)) return "InvalidRole";
        if (string.IsNullOrWhiteSpace(request.UserName) || request.UserName.Length > 40 ||
            request.UserName.Any(char.IsControl) || request.UserName is "@" or "*" || request.UserName.StartsWith('_')) return "InvalidUserName";
        if (request.Sex is not ("Male" or "Female")) return "InvalidUserName";
        if (request.AuthorizationMode is not (null or "None")) return "AuthorizationModeNotSupported";
        if (IsPrivate && request.UserName != HostName) return "Forbidden";
        // In this LAN prototype a matching PIN is an alternative to the room password.
        var password = request.Pin == Pin ? Password : request.Password;
        await membership.WaitAsync();
        try
        {
            if (disposed) return "GameNotFound";
            if (clients.TryGetValue(connectionId, out var existing))
                return existing.Name == request.UserName ? "Success" : "NameIsOccupied";
            if (node.Contains(request.UserName)) return "NameIsOccupied";
            var client = new Client(request.UserName);
            client.MessageReceived += message => new ValueTask(hostHub.Clients.Client(connectionId)
                .SendAsync("Receive", new OutgoingMessage(message.Text, message.IsSystem, message.Sender)));
            client.ConnectTo(node);
            var result = await game.AuthenticateAsync(request.UserName, request.Sex == "Male", role, password);
            if (result != AuthenticationResult.Ok)
            {
                node.DeleteClient(request.UserName);
                return result.ToString();
            }
            clients.Add(connectionId, client);
            emptySince = null;
            await hostHub.Groups.AddToGroupAsync(connectionId, $"game:{Id}");
            return "Success";
        }
        finally { membership.Release(); }
    }

    // Reject engine-internal messages, including legacy CONNECT/DISCONNECT impersonation.
    private static readonly HashSet<string> Commands = new(StringComparer.Ordinal)
    {
        "ANSWER", "ANSWER_VERSION", "APELLATE", "ATOM", "AVATAR", "BAN", "CHANGE", "CHOICE", "CONFIG",
        "DELETE", "I", "INFO", "ISRIGHT", "LEADERBOARD", "MARK", "MEDIALOADED", "MEDIA_PRELOAD_PROGRESS",
        "MOVE", "MOVEABLE", "PASS", "PAUSE", "PIN", "READY", "REPORT", "SEAT", "SELECT_PLAYER", "SETCHOOSER",
        "SETHOST", "SETJOINMODE", "SET_OPTIONS", "SET_STAKE", "START", "TOGGLE", "UNBAN", "VALIDATE"
    };

    public async Task SendAsync(string connectionId, IncomingMessage message)
    {
        if (message.Text is null || message.Text.Length > 16384 || string.IsNullOrWhiteSpace(message.Receiver))
            throw new HubException("Invalid message");
        await membership.WaitAsync();
        try
        {
            if (!clients.TryGetValue(connectionId, out var client)) throw new HubException("Join a game first");
            if (!message.IsSystem)
            {
                if (message.Text.Length > 250) throw new HubException("Chat message exceeds 250 characters");
                // SICore treats message text as commands even for chat. Keep chat out of the engine.
                await hostHub.Clients.GroupExcept($"game:{Id}", connectionId)
                    .SendAsync("Receive", new OutgoingMessage(message.Text, false, client.Name));
                return;
            }
            if (message.IsSystem && !Commands.Contains(message.Text.Split('\n')[0])) throw new HubException("Unsupported command");
            // Identity is bound to the connection; never trust the supplied Sender.
            client.SendMessage(message.Text, message.IsSystem, message.Receiver);
        }
        finally { membership.Release(); }
    }

    public async Task LeaveAsync(string connectionId)
    {
        await membership.WaitAsync();
        try
        {
            if (!clients.Remove(connectionId, out var client)) return;
            if (clients.Count == 0) emptySince = clock.GetTimestamp();
            node.DeleteClient(client.Name);
            await game.OnMessageReceivedAsync(new SIData.Message($"DISCONNECT\n{client.Name}\n+", "@", "@"));
            await hostHub.Groups.RemoveFromGroupAsync(connectionId, $"game:{Id}");
        }
        finally { membership.Release(); }
    }

    private async Task KickAsync(string name)
    {
        string? connectionId;
        await membership.WaitAsync();
        try { connectionId = clients.FirstOrDefault(p => p.Value.Name == name).Key; }
        finally { membership.Release(); }
        if (connectionId is null) return;
        await hostHub.Clients.Client(connectionId).SendAsync("Disconnect");
        await LeaveAsync(connectionId);
    }

    public async Task<bool> TryCloseIfEmptyAsync(TimeSpan timeout)
    {
        await membership.WaitAsync();
        try
        {
            if (disposed) return true;
            if (clients.Count != 0 || emptySince is not { } since || clock.GetElapsedTime(since) < timeout) return false;
            await CloseCoreAsync();
            return true;
        }
        finally { membership.Release(); }
    }

    // Called under membership: joining and closing cannot win the same race.
    private async Task CloseCoreAsync()
    {
        disposed = true;
        try { await node.DisposeAsync(); }
        finally
        {
            document.Dispose();
            clients.Clear();
            // Drain earlier GameChanged sends before the registry broadcasts GameDeleted.
            await notifications.WaitAsync();
            notifications.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await membership.WaitAsync();
        try
        {
            if (disposed) return;
            await CloseCoreAsync();
        }
        finally { membership.Release(); }
    }
}
