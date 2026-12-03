namespace SelfHost;

// PascalCase names are part of the SIOnline SignalR protocol.
public sealed record JoinRequest(int GameId, string UserName, string Role, string Sex,
    string? Password = null, int? Pin = null, string? AuthorizationMode = null);
public sealed record IncomingMessage(string Text, bool IsSystem, string? Sender, string Receiver);
public sealed record OutgoingMessage(string Text, bool IsSystem, string Sender);
public sealed record PersonInfo(bool IsOnline, string Name, string Role, string AuthSource, string UserId);
public sealed record GameInfo(string HostUri, int GameID, string GameName, string Language,
    string Mode, string Owner, string PackageName, bool PasswordRequired, PersonInfo[] Persons,
    int ProgressCurrent, int ProgressTotal, string RealStartTime, string Rules,
    string Stage, string StageName, bool Started, string StartTime);
public sealed record GamesSlice(GameInfo[] Data, bool IsLastSlice);
