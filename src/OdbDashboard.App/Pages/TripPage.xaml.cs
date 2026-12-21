using OdbDashboard.App.ViewModels;

namespace OdbDashboard.App.Pages;

public partial class TripPage : ContentPage
{
    public TripPage(TripViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        Appearing += (_, _) => viewModel.Refresh();
    }
}
