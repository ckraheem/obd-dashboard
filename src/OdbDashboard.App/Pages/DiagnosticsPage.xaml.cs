using OdbDashboard.App.ViewModels;

namespace OdbDashboard.App.Pages;

public partial class DiagnosticsPage : ContentPage
{
    public DiagnosticsPage(DiagnosticsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        Appearing += (_, _) => viewModel.Refresh();
    }
}
