using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PressingManager.Core.Email;

public sealed record JournalEmailLigne(
    long Id,
    long EntrepriseId,
    string TypeEmail,
    string Destinataire,
    string Statut,
    int Tentatives,
    DateTimeOffset DateCreation,
    DateTimeOffset? DateEnvoi,
    string? DerniereErreur);

public interface IJournalEmailRepository
{
    Task<IReadOnlyList<JournalEmailLigne>> ListerAsync(long entrepriseId, string? statut = null, CancellationToken ct = default);
    Task RenvoyerAsync(long emailId, CancellationToken ct = default);
    Task<int> CompterEchecsDefinitifsAsync(long entrepriseId, CancellationToken ct = default);
}
