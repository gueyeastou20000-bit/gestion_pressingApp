namespace PressingManager.Core.Reporting;

/// <summary>
/// Identité à transmettre à la base (app.utilisateur_id, app.nom_poste) pour que le journal d'audit
/// sache qui agit. UtilisateurId reste nul tant que le module de connexion n'existe pas.
/// </summary>
public sealed record ContexteUtilisateur(long? UtilisateurId, string NomPoste);
