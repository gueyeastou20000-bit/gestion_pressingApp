namespace PressingManager.Core.Securite;

/// <summary>
/// Qui agit, pour quelle entreprise et dans quelle agence. Créé après la connexion (et le choix de
/// l'agence de travail, EF-13), puis transmis à chaque ouverture de connexion à la base : c'est ce qui
/// active le cloisonnement des entreprises (RG-01) et renseigne le journal d'audit.
/// </summary>
/// <param name="UtilisateurId">Utilisateur connecté.</param>
/// <param name="EntrepriseId">Entreprise de l'utilisateur ; nul pour l'administrateur plateforme.</param>
/// <param name="AgenceId">Agence de travail ; nulle pour le propriétaire qui travaille sur toute l'entreprise.</param>
/// <param name="EstAdminPlateforme">Personnel de l'éditeur (gère entreprises et licences, RG-02).</param>
/// <param name="NomPoste">Nom du poste Windows, inscrit dans le journal d'audit.</param>
public sealed record ContexteSession(
    long UtilisateurId,
    long? EntrepriseId,
    long? AgenceId,
    bool EstAdminPlateforme,
    string NomPoste)
{
    /// <summary>Change l'agence de travail sans se reconnecter (EF-13).</summary>
    public ContexteSession AvecAgence(long? agenceId) => this with { AgenceId = agenceId };
}
