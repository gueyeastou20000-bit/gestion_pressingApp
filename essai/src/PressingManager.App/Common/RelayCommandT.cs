using System.Windows.Input;

namespace PressingManager.App.Common;

/// <summary>Commande avec paramètre (bouton dans une ligne de tableau : la ligne est le paramètre).</summary>
public class RelayCommand<T> : ICommand
{
    private readonly Func<T, Task> _execute;
    private readonly Func<T, bool>? _canExecute;
    private bool _running;

    public RelayCommand(Func<T, Task> execute, Func<T, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) =>
        !_running && parameter is T valeur && (_canExecute?.Invoke(valeur) ?? true);

    public async void Execute(object? parameter)
    {
        if (parameter is not T valeur) return;
        _running = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            await _execute(valeur);
        }
        finally
        {
            _running = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
