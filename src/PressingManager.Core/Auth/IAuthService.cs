using System.Threading;
using System.Threading.Tasks;

namespace PressingManager.Core.Auth;

public interface IAuthService
{
    Task<AuthResult> LoginAsync(string userName, string password, CancellationToken cancellationToken = default);
}
