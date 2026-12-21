using OdbDashboard.App.ViewModels;

namespace OdbDashboard.App.Pages;

public partial class ConnectPage : ContentPage
{
    public ConnectPage(ConnectViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        Appearing += (_, _) =>
        {
            viewModel.IsOnScreen = true;
            viewModel.RefreshNowPlayingStatus();   // back from Android's notification-access screen
            if (viewModel.ShowLog)
                viewModel.RefreshLogNow();
        };
        Disappearing += (_, _) => viewModel.IsOnScreen = false;
    }
}
