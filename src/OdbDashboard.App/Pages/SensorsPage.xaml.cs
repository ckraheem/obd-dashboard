using OdbDashboard.App.ViewModels;

namespace OdbDashboard.App.Pages;

public partial class SensorsPage : ContentPage
{
    public SensorsPage(SensorsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        viewModel.InvalidateRequested += (_, _) =>
        {
            ChartsCanvas.Invalidate();
            Canvas.Invalidate();
        };
        Scroller.SizeChanged += (_, _) => viewModel.SetWidth(Scroller.Width);
        Scroller.Scrolled += (_, _) => viewModel.PauseForScroll();
        // The Live tab is the only place the less common values are shown: read them only while it is open.
        Appearing += (_, _) => { viewModel.IsOnScreen = true; viewModel.Session.ReadAllMetrics = true; viewModel.RequestFrame(force: true); };
        Disappearing += (_, _) => { viewModel.IsOnScreen = false; viewModel.Session.ReadAllMetrics = false; };
        ChartsCanvas.SizeChanged += (_, _) =>
        {
            viewModel.Charts.ViewSize = new SizeF((float)ChartsCanvas.Width, (float)ChartsCanvas.Height);
            ChartsCanvas.Invalidate();
        };
        Canvas.SizeChanged += (_, _) =>
        {
            viewModel.Drawable.ViewSize = new SizeF((float)Canvas.Width, (float)Canvas.Height);
            Canvas.Invalidate();
        };
    }
}
