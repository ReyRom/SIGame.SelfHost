using Microsoft.AspNetCore.SignalR;

namespace SelfHost;

public sealed class LobbyHub(GameRegistry games) : Hub
{
    public GamesSlice GetGamesSlice(int fromId) => games.Slice(fromId);
}

public sealed class HostHub(GameRegistry games) : Hub
{
    private const string RoomKey = "room";
    public GameInfo? TryGetGameInfo(int gameId) => games.Find(gameId) is { IsPrivate: false } room ? room.Info : null;

    public async Task<string> JoinGame2(JoinRequest request)
    {
        var room = games.Find(request.GameId);
        if (room is null) return "GameNotFound";
        if (Context.Items.TryGetValue(RoomKey, out var old) && !ReferenceEquals(old, room))
            return "CommonJoinError";
        var result = await room.JoinAsync(Context.ConnectionId, request);
        if (result == "Success") Context.Items[RoomKey] = room;
        return result;
    }

    public Task SendMessage(IncomingMessage message) => Context.Items.TryGetValue(RoomKey, out var room)
        ? ((GameRoom)room!).SendAsync(Context.ConnectionId, message)
        : throw new HubException("Join a game first");

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.Items.TryGetValue(RoomKey, out var room)) await ((GameRoom)room!).LeaveAsync(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }
}
