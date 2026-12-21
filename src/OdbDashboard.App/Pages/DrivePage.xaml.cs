using OdbDashboard.App.Services;
using OdbDashboard.App.ViewModels;

namespace OdbDashboard.App.Pages;

public partial class DrivePage : ContentPage
{
    readonly DriveViewModel viewModel;

    public DrivePage(DriveViewModel viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        BindingContext = viewModel;

        viewModel.InvalidateRequested += (_, _) =>
        {
            if (viewModel.IsClean) CleanCanvas.Invalidate();
            else Canvas.Invalidate();
        };
        Canvas.SizeChanged += (_, _) =>
        {
            viewModel.Drawable.ViewSize = new SizeF((float)Canvas.Width, (float)Canvas.Height);
            Canvas.Invalidate();
        };
        CleanCanvas.SizeChanged += (_, _) =>
        {
            viewModel.CleanDrawable.ViewSize = new SizeF((float)CleanCanvas.Width, (float)CleanCanvas.Height);
            CleanCanvas.Invalidate();
        };
        CleanCanvas.StartInteraction += (_, e) =>
        {
            if (e.Touches.Length > 0)
                viewModel.Tap(e.Touches[0]);
        };
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DriveViewModel.IsClean))
                ApplyMode();
        };
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        viewModel.IsOnScreen = true;
        ApplyMode();
        viewModel.RequestFrame(force: true);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        viewModel.IsOnScreen = false;
        // Other tabs are portrait-friendly; only the clean dashboard holds landscape.
        ScreenOrientationLock.Landscape(false);
    }

    void ApplyMode()
    {
        var clean = viewModel.IsClean;
        try
        {
            Shell.SetTabBarIsVisible(this, !clean);
            ScreenOrientationLock.Landscape(clean);
        }
        catch (Exception ex)
        {
            CrashLog.Note($"Clean view switch failed: {ex}");
        }
    }
}
