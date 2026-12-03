using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using SI.GameServer.Contract;
using SelfHost;

internal static class RoomLifetimeChecks
{
    public static async Task RunAsync()
    {
        static void Check(bool condition, string label)
        {
            if (!condition) throw new Exception("FAIL: " + label);
            Console.WriteLine("PASS: " + label);
        }
        var clock = new ManualClock();
        var lobby = new RecordingHub<LobbyHub>();
        var packages = new PackageStore();
        using var package = new MemoryStream();
        using (var zip = new ZipArchive(package, ZipArchiveMode.Create, true))
        using (var writer = new StreamWriter(zip.CreateEntry("content.xml").Open()))
            writer.Write("""
                <package name="Lifetime" version="4" xmlns="http://vladimirkhil.com/siq"><rounds>
                <round name="Round" type="standart"><themes><theme name="Theme"><questions>
                <question price="100"><scenario><atom type="text">Question?</atom></scenario><right><answer>Yes</answer></right></question>
                </questions></theme></themes></round></rounds></package>
                """);
        package.Position = 0;
        var packageId = await packages.UploadAsync(package, default);
        await using var registry = new GameRegistry(packages, new RecordingHub<HostHub>(), lobby, NullLoggerFactory.Instance, clock);
        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        jsonOptions.Converters.Add(new JsonStringEnumConverter());
        async Task<GameRoom> Create(bool isPrivate = false)
        {
            var request = JsonSerializer.Deserialize<RunGameRequest2>($$"""
                {"roomSettings":{"hostName":"Host","name":"Lifetime","password":"secret",
                "showman":{"name":"Host","type":"Human","gender":"Male","avatarUri":""},
                "players":[{"name":"","type":"Human","gender":"Male","avatarUri":""}]},
                "rulesSettings":{},"timeSettings":{},"language":"en-US",
                "packageInfo":{"type":"LibraryItem","uri":"{{packageId}}"},"computerAccounts":[]}
                """, jsonOptions)!;
            request.RoomSettings.IsPrivate = isPrivate;
            return await registry.CreateAsync(request, "http://localhost:5080/");
        }
        Check(GameRegistry.EmptyRoomTimeout == TimeSpan.FromMinutes(5), "Empty-room timeout is five minutes");
        var empty = await Create();
        clock.Advance(TimeSpan.FromSeconds(299));
        await registry.RemoveEmptyRoomsAsync();
        Check(registry.Find(empty.Id) == empty, "New empty room stays open before five minutes");
        clock.Advance(TimeSpan.FromSeconds(1));
        await registry.RemoveEmptyRoomsAsync();
        Check(registry.Find(empty.Id) is null && registry.FindPin(empty.Pin) is null &&
            !registry.Slice(0).Data.Any(g => g.GameID == empty.Id), "Expired room disappears from ID, PIN and lobby lookup");
        await registry.RemoveEmptyRoomsAsync();
        Check(lobby.Messages.Count(m => m.Method == "GameDeleted" && Equals(m.Args[0], empty.Id)) == 1,
            "Lobby receives one GameDeleted event");
        Check(await empty.JoinAsync("late", new(empty.Id, "Host", "Showman", "Male", "secret")) == "GameNotFound",
            "An already captured expired room cannot be rejoined");

        var occupied = await Create();
        Check(await occupied.JoinAsync("host", new(occupied.Id, "Host", "Showman", "Male", "secret")) == "Success",
            "Host joins room");
        Check(await occupied.JoinAsync("viewer", new(occupied.Id, "Viewer", "Viewer", "Male", "secret")) == "Success",
            "Spectator joins room");
        clock.Advance(TimeSpan.FromHours(1));
        await registry.RemoveEmptyRoomsAsync();
        Check(registry.Find(occupied.Id) == occupied, "Occupied room is never expired");
        await occupied.LeaveAsync("host");
        clock.Advance(TimeSpan.FromMinutes(5));
        await registry.RemoveEmptyRoomsAsync();
        Check(registry.Find(occupied.Id) == occupied, "A spectator keeps the room open");
        await occupied.LeaveAsync("viewer");
        clock.Advance(TimeSpan.FromSeconds(299));
        await registry.RemoveEmptyRoomsAsync();
        Check(registry.Find(occupied.Id) == occupied, "Timeout starts when the last participant leaves");
        Check(await occupied.JoinAsync("returning", new(occupied.Id, "Viewer", "Viewer", "Male", "secret")) == "Success",
            "Participant can return during grace period");
        clock.Advance(TimeSpan.FromHours(1));
        await registry.RemoveEmptyRoomsAsync();
        Check(registry.Find(occupied.Id) == occupied, "Returning cancels the previous deadline");
        await occupied.LeaveAsync("returning");
        clock.Advance(TimeSpan.FromSeconds(299));
        await registry.RemoveEmptyRoomsAsync();
        Check(registry.Find(occupied.Id) == occupied, "Leaving again starts a fresh five-minute period");
        clock.Advance(TimeSpan.FromSeconds(1));
        await registry.RemoveEmptyRoomsAsync();
        Check(registry.Find(occupied.Id) is null, "Room closes after the fresh deadline");

        var failedJoin = await Create();
        clock.Advance(TimeSpan.FromMinutes(4));
        Check(await failedJoin.JoinAsync("wrong", new(failedJoin.Id, "Host", "Showman", "Male", "wrong")) == "WrongPassword",
            "Invalid join is rejected");
        clock.Advance(TimeSpan.FromMinutes(1));
        await registry.RemoveEmptyRoomsAsync();
        Check(registry.Find(failedJoin.Id) is null, "A failed join does not postpone expiry");

        var privateRoom = await Create(true);
        clock.Advance(TimeSpan.FromMinutes(5));
        await registry.RemoveEmptyRoomsAsync();
        Check(registry.Find(privateRoom.Id) is null && !lobby.Messages.Any(m => m.Method == "GameDeleted" && Equals(m.Args[0], privateRoom.Id)),
            "Private rooms expire without leaking their IDs to the lobby");
        for (var index = 0; index < 16; index++) await Create();
        clock.Advance(TimeSpan.FromMinutes(5));
        await registry.RemoveEmptyRoomsAsync();
        Check((await Create()).Id > 0, "Expired rooms free the room-capacity limit");
        var blockedChange = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseChange = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lobby.BeforeSend = async method =>
        {
            if (method != "GameChanged") return;
            blockedChange.TrySetResult();
            await releaseChange.Task;
        };
        var delayed = await Create();
        await blockedChange.Task.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromMinutes(5));
        var cleanup = registry.RemoveEmptyRoomsAsync();
        Check(!cleanup.IsCompleted, "Closing drains pending lobby notifications");
        releaseChange.SetResult();
        await cleanup;
        lobby.BeforeSend = null;
        var events = lobby.Messages.ToArray();
        var deleted = Array.FindIndex(events, e => e.Method == "GameDeleted" && Equals(e.Args[0], delayed.Id));
        Check(deleted >= 0 && !events.Skip(deleted + 1).Any(e => e.Method == "GameChanged" && e.Args[0] is SelfHost.GameInfo info && info.GameID == delayed.Id),
            "A late GameChanged cannot restore an expired room in the lobby");
        Console.WriteLine("ALL ROOM LIFETIME CHECKS PASSED");
    }

    private sealed class ManualClock : TimeProvider
    {
        private long timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => timestamp;
        public void Advance(TimeSpan duration) => timestamp += duration.Ticks;
    }

    private sealed class RecordingHub<THub> : IHubContext<THub> where THub : Hub
    {
        private readonly RecordingClients clients = new();
        public ConcurrentQueue<(string Method, object?[] Args)> Messages => clients.Messages;
        public Func<string, Task>? BeforeSend { get => clients.BeforeSend; set => clients.BeforeSend = value; }
        public IHubClients Clients => clients;
        public IGroupManager Groups { get; } = new NoGroups();
    }

    private sealed class RecordingClients : IHubClients, IClientProxy
    {
        public ConcurrentQueue<(string Method, object?[] Args)> Messages { get; } = new();
        public Func<string, Task>? BeforeSend { get; set; }
        public async Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            if (BeforeSend is { } before) await before(method);
            Messages.Enqueue((method, args));
        }
        public IClientProxy All => this;
        public IClientProxy AllExcept(IReadOnlyList<string> ids) => this;
        public IClientProxy Client(string id) => this;
        public IClientProxy Clients(IReadOnlyList<string> ids) => this;
        public IClientProxy Group(string name) => this;
        public IClientProxy GroupExcept(string name, IReadOnlyList<string> ids) => this;
        public IClientProxy Groups(IReadOnlyList<string> names) => this;
        public IClientProxy User(string id) => this;
        public IClientProxy Users(IReadOnlyList<string> ids) => this;
    }

    private sealed class NoGroups : IGroupManager
    {
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
