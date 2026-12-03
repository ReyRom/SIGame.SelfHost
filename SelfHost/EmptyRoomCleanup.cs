namespace SelfHost;

/// <summary>Reclaims empty games and their engine resources even without lobby traffic.</summary>
internal sealed class EmptyRoomCleanup(GameRegistry games) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await games.RemoveEmptyRoomsAsync();
    }
}
