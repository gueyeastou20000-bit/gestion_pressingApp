namespace PressingManager.Core.Email;

public sealed record JournalEmailLigne(
    long Id,
    long EntrepriseId,
    long? AgenceId,
    string TypeEmail,
    string DestinataireEmail,
    string Statut,
    int Tentatives,
    DateTimeOffset ProchaineTentative,
    string? DerniereErreur,
    DateTimeOffset CreeLe,
    DateTimeOffset? EnvoyeLe,
    long? CommandeId,
    long? ClientId,
    long? LivraisonId);

public interface IJournalEmailRepository
{
    Task<IReadOnlyList<JournalEmailLigne>> ListerAsync(string? statut = null, CancellationToken ct = default);
    Task RenvoyerAsync(long id, CancellationToken ct = default);
    Task ReporterAsync(long id, int minutes, string raison, CancellationToken ct = default);
    Task<long> ProgrammerAsync(long clientId, DateTimeOffset dateEnvoi, string objet, string message,
        string typeEmail = TypesEmail.MessageAssistant, long? commandeId = null, CancellationToken ct = default) =>
        throw new NotSupportedException();
    Task AnnulerProgrammeAsync(long id, CancellationToken ct = default) =>
        throw new NotSupportedException();
}
