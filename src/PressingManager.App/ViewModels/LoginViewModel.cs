using System;
using System.Net.Sockets;
using System.Threading.Tasks;
using PressingManager.App.Common;
using PressingManager.Core.Auth;

namespace PressingManager.App.ViewModels;

public class LoginViewModel : ViewModelBase
{
    private readonly IAuthService _auth;
    private string _userName = string.Empty;
    private string _password = string.Empty;
    private string? _errorMessage;
    private bool _isBusy;
    private bool _estProprietaire;

    public LoginViewModel(IAuthService auth)
    {
        _auth = auth;
        LoginCommand = new RelayCommand(LoginAsync, CanLogin);
    }

    /// <summary>Profil choisi à la dernière connexion, vérifié par MainWindow.</summary>
    public static bool ProprietaireChoisi { get; private set; }

    public event Action<UserSession>? LoginSucceeded;
    public event Action? LoginFailed;

    public string UserName
    {
        get => _userName;
        set => SetProperty(ref _userName, value);
    }

    public string Password
    {
        get => _password;
        set => SetProperty(ref _password, value);
    }

    public bool EstProprietaire
    {
        get => _estProprietaire;
        set
        {
            if (SetProperty(ref _estProprietaire, value))
                OnPropertyChanged(nameof(EstEmploye));
        }
    }

    public bool EstEmploye
    {
        get => !EstProprietaire;
        set { if (value) EstProprietaire = false; }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
                OnPropertyChanged(nameof(ButtonText));
        }
    }

    public string ButtonText => IsBusy ? "Connexion en cours…" : "Se connecter";

    public RelayCommand LoginCommand { get; }

    private bool CanLogin() =>
        !IsBusy && !string.IsNullOrWhiteSpace(UserName) && !string.IsNullOrEmpty(Password);

    private async Task LoginAsync()
    {
        ErrorMessage = null;
        IsBusy = true;
        try
        {
            var result = await _auth.LoginAsync(UserName.Trim(), Password);

            if (result.Status == AuthStatus.Success && result.Session is not null)
            {
                ProprietaireChoisi = EstProprietaire;
                LoginSucceeded?.Invoke(result.Session);
                return;
            }

            ErrorMessage = result.Message;
            LoginFailed?.Invoke();
        }
        catch (Npgsql.PostgresException e)
        {
            PressingManager.App.App.Journaliser(e);
            ErrorMessage = e.MessageText;
            LoginFailed?.Invoke();
        }
        catch (Npgsql.NpgsqlException e) when (ConnexionRefusee(e))
        {
            PressingManager.App.App.Journaliser(e);
            ErrorMessage = "PostgreSQL est arrêté ou n'écoute pas sur localhost:5432. Démarrez le service PostgreSQL 17, puis réessayez.";
            LoginFailed?.Invoke();
        }
        catch (Exception e)
        {
            PressingManager.App.App.Journaliser(e);
            ErrorMessage = "Une erreur est survenue. Vérifiez la connexion à la base de données.";
            LoginFailed?.Invoke();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static bool ConnexionRefusee(Exception erreur)
    {
        for (var courante = erreur; courante is not null; courante = courante.InnerException)
            if (courante is SocketException socket && socket.SocketErrorCode == SocketError.ConnectionRefused)
                return true;
        return false;
    }
}