using System.Threading;
using System.Threading.Tasks;

namespace PressingManager.Core.Auth;

public interface IAuthService
{
    Task<AuthResult> LoginAsync(string userName, string password, CancellationToken cancellationToken = default);

    Task ChangerMotDePasseAsync(long utilisateurId, string ancienMotDePasse, string nouveauMotDePasse, CancellationToken cancellationToken = default);

    Task ReinitialiserMotDePasseAsync(long utilisateurId, string motDePasseProvisoire, CancellationToken cancellationToken = default);
}
