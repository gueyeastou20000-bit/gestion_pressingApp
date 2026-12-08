using Npgsql;
using PressingManager.Core.Securite;
using PressingManager.Infrastructure.Data;

namespace PressingManager.Infrastructure.Notifications;

/// <summary>Une notification telle qu'affichée dans la liste (EF-130).</summary>
public sealed record Notification(long Id, string Type, string Niveau, string Titre, string Message, long? AgenceId,
    long? CommandeId, long? LivraisonId, DateTimeOffset CreeLe, bool Lue);

/// <summary>
/// Notifications internes (CDC §4.13). La base décide qui voit quoi (utilisateur précis, rôle dans l'agence,
/// ou toute l'agence) en fonction de la session : ce dépôt n'a aucun filtre à faire lui-même.
/// </summary>
public sealed class NotificationDepot : DepotBase
{
    public NotificationDepot(NpgsqlDataSource source, Func<ContexteSession?> contexte) : base(source, contexte) { }

    public Task<List<Notification>> ListerAsync(bool nonLuesSeulement = false, int limite = 50, CancellationToken ct = default) =>
        ListeAsync<Notification>(
            "SELECT * FROM notifications_lister(@a::bigint, @nl::boolean, @lim::integer)",
            r => new Notification(
                r.GetInt64(r.GetOrdinal("notification_id")), r.GetString(r.GetOrdinal("type_notification")),
                r.GetString(r.GetOrdinal("niveau")), r.GetString(r.GetOrdinal("titre")), r.GetString(r.GetOrdinal("message")),
                Entier(r, "agence_id"), Entier(r, "commande_id"), Entier(r, "livraison_id"),
                r.GetFieldValue<DateTimeOffset>(r.GetOrdinal("cree_le")), Booleen(r, "lue")),
            ct, ("a", Session?.AgenceId), ("nl", nonLuesSeulement), ("lim", limite));

    /// <summary>Compteur affiché sur l'icône.</summary>
    public async Task<int> NombreNonLuesAsync(CancellationToken ct = default) =>
        await ValeurAsync<int>("SELECT notifications_non_lues(@a::bigint)", ct, ("a", Session?.AgenceId));

    public Task MarquerLueAsync(long notificationId, CancellationToken ct = default) =>
        ExecuterAsync("SELECT notification_marquer_lue(@n::bigint, @a::bigint)", ct, ("n", notificationId), ("a", Session?.AgenceId));

    public Task ToutMarquerLuesAsync(CancellationToken ct = default) =>
        ExecuterAsync("SELECT notifications_tout_marquer_lues(@a::bigint)", ct, ("a", Session?.AgenceId));

    /// <summary>Contrôles périodiques (retards, paiements incomplets, caisses non fermées, licence). Sans doublon.</summary>
    public async Task<int> GenererAsync(CancellationToken ct = default) =>
        await ValeurAsync<int>("SELECT generer_notifications(NULL::bigint)", ct);
}

/// <summary>
/// Surveillance des notifications pour l'interface : interroge la base toutes les 30 secondes
/// (le CDC prévoit SignalR avec une API ; sans API, on interroge) et lance les contrôles
/// périodiques toutes les 5 minutes. L'événement est déclenché sur un thread de fond :
/// côté WPF, passer par Application.Current.Dispatcher pour mettre à jour l'écran.
/// </summary>
public sealed class SurveillanceNotifications : IAsyncDisposable
{
    private readonly NotificationDepot _depot;
    private readonly TimeSpan _intervalle;
    private readonly CancellationTokenSource _arret = new();
    private Task? _boucle;
    private int _dernierNombre = -1;

    /// <summary>Nombre de notifications non lues, à chaque changement.</summary>
    public event Action<int>? NombreNonLuesChange;

    /// <summary>Erreur de lecture (serveur injoignable…) : l'interface peut afficher un bandeau.</summary>
    public event Action<Exception>? ErreurSurvenue;

    public SurveillanceNotifications(NotificationDepot depot, TimeSpan? intervalle = null)
    {
        _depot = depot;
        _intervalle = intervalle ?? TimeSpan.FromSeconds(30);
    }

    public void Demarrer() => _boucle ??= Task.Run(() => BoucleAsync(_arret.Token));

    /// <summary>À appeler après avoir lu ou marqué des notifications, pour rafraîchir le compteur tout de suite.</summary>
    public async Task RafraichirAsync(CancellationToken ct = default)
    {
        var nombre = await _depot.NombreNonLuesAsync(ct);
        if (nombre != _dernierNombre)
        {
            _dernierNombre = nombre;
            NombreNonLuesChange?.Invoke(nombre);
        }
    }

    private async Task BoucleAsync(CancellationToken ct)
    {
        using var minuterie = new PeriodicTimer(_intervalle);
        var dernierControle = DateTimeOffset.MinValue;
        do
        {
            try
            {
                if (DateTimeOffset.UtcNow - dernierControle >= TimeSpan.FromMinutes(5))
                {
                    await _depot.GenererAsync(ct);
                    dernierControle = DateTimeOffset.UtcNow;
                }
                await RafraichirAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                ErreurSurvenue?.Invoke(e);
            }
        }
        while (await AttendreAsync(minuterie, ct));
    }

    private static async Task<bool> AttendreAsync(PeriodicTimer minuterie, CancellationToken ct)
    {
        try { return await minuterie.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }

    public async ValueTask DisposeAsync()
    {
        _arret.Cancel();
        if (_boucle is not null)
        {
            try { await _boucle; } catch (OperationCanceledException) { }
        }
        _arret.Dispose();
    }
}
