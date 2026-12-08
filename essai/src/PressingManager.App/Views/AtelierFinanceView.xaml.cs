using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PressingManager.App.ViewModels;

namespace PressingManager.App.Views;

public partial class AtelierFinanceView : UserControl
{
    public AtelierFinanceView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Dispatcher.BeginInvoke(
            DispatcherPriority.Loaded, new Action(SynchroniserOnglet));
        Loaded += (_, _) => SynchroniserOnglet();
    }

    private void SynchroniserOnglet()
    {
        if (DataContext is not AtelierFinanceViewModel vm) return;
        var titre = vm.OngletInitial switch { 1 => "Paiements", 2 => "Caisse", _ => "Production" };
        Onglets.SelectedItem = Onglets.Items.OfType<TabItem>()
            .FirstOrDefault(tab => Equals(tab.Header, titre) && tab.Visibility == Visibility.Visible)
            ?? Onglets.Items.OfType<TabItem>().FirstOrDefault(tab => tab.Visibility == Visibility.Visible);
    }
}
