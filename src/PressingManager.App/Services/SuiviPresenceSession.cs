using PressingManager.Infrastructure.Organisation;

namespace PressingManager.App.Services;

internal sealed class SuiviPresenceSession : IAsyncDisposable
{
    private static readonly TimeSpan IntervalleBattement = TimeSpan.FromSeconds(25);
    private readonly SessionPresenceDepot _depot;
    private readonly Guid _sessionId = Guid.NewGuid();
    private readonly CancellationTokenSource _arret = new();
    private Task? _boucle;

    private SuiviPresenceSession(SessionPresenceDepot depot) => _depot = depot;

    public static async Task<SuiviPresenceSession> DemarrerAsync(SessionPresenceDepot depot)
    {
        var suivi = new SuiviPresenceSession(depot);
        await depot.DemarrerAsync(suivi._sessionId, Environment.MachineName);
        suivi._boucle = suivi.BouclerAsync();
        return suivi;
    }

    private async Task BouclerAsync()
    {
        using var timer = new PeriodicTimer(IntervalleBattement);
        try
        {
            while (await timer.WaitForNextTickAsync(_arret.Token))
            {
                try { await _depot.BattementAsync(_sessionId, _arret.Token); }
                catch (OperationCanceledException) when (_arret.IsCancellationRequested) { break; }
                catch { /* Une panne temporaire laisse le délai d'expiration SQL déclarer la session inactive. */ }
            }
        }
        catch (OperationCanceledException) when (_arret.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        _arret.Cancel();
        if (_boucle is not null)
        {
            try { await _boucle; }
            catch (OperationCanceledException) { }
        }
        try { await _depot.TerminerAsync(_sessionId); }
        catch { /* En cas de panne réseau, le battement expire après 75 secondes. */ }
        _arret.Dispose();
    }
}
