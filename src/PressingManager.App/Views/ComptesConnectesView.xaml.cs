using System.Windows.Controls;
using System.Windows.Threading;
using PressingManager.App.ViewModels;

namespace PressingManager.App.Views;

public partial class ComptesConnectesView : UserControl
{
    private readonly DispatcherTimer _actualisation = new() { Interval = TimeSpan.FromSeconds(25) };

    public ComptesConnectesView()
    {
        InitializeComponent();
        _actualisation.Tick += Actualisation_Tick;
        Loaded += (_, _) => _actualisation.Start();
        Unloaded += (_, _) => _actualisation.Stop();
    }

    private async void Actualisation_Tick(object? sender, EventArgs e)
    {
        if (DataContext is ComptesConnectesViewModel viewModel)
            await viewModel.ActualiserAsync();
    }
}
