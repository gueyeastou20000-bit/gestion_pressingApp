using System.Collections.Specialized;
using System.Windows.Controls;
using System.Windows.Input;

namespace PressingManager.App.Views;

public partial class AssistantIaView : UserControl
{
    public AssistantIaView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is ViewModels.AssistantIaViewModel vm)
            {
                vm.Messages.CollectionChanged += Messages_CollectionChanged;
            }
        };
    }

    private void Messages_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(() => ChatScroll.ScrollToEnd());
    }

    private void SaisieBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            e.Handled = true;
            if (DataContext is ViewModels.AssistantIaViewModel vm && vm.EnvoyerCommand.CanExecute(null))
                vm.EnvoyerCommand.Execute(null);
        }
    }
}
