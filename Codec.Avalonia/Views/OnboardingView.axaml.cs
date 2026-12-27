using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Codec.Controls;
using Codec.Models;
using Codec.ViewModels;
using System.Diagnostics;

namespace Codec.Views;

/// <summary>
/// Two steps and no way around them: the welcome, then the first scan. Begin starts the scan;
/// the scan step shows what it adds, offers Steam while it runs, and ends on Open library.
/// </summary>
public sealed partial class OnboardingView : UserControl
{
    private const int ScanStage = 1;

    private readonly CrateFlights _crate;
    private MainViewModel? _viewModel;
    private int _stage;

    public OnboardingView()
    {
        InitializeComponent();
        _crate = new CrateFlights(CrateStage, FlightLayer, CrateBack, CrateFront);

        // Every step starts closed in markup, so the first one has to be opened
        // rather than merely left alone: opening is what plays its entrance.
        ShowStage(0);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        AttachViewModel(DataContext as MainViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        AttachViewModel(null);
        _crate.Reset();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachViewModel(DataContext as MainViewModel);
    }

    private void AttachViewModel(MainViewModel? viewModel)
    {
        if (ReferenceEquals(_viewModel, viewModel))
            return;

        if (_viewModel != null)
            _viewModel.OnboardingGameAdded -= ViewModel_OnboardingGameAdded;

        _viewModel = viewModel;

        if (_viewModel != null)
            _viewModel.OnboardingGameAdded += ViewModel_OnboardingGameAdded;
    }

    private void ViewModel_OnboardingGameAdded(object? sender, Game game) => _crate.Add(game);

    /// <summary>Searching is not a choice: beginning is starting the scan.</summary>
    private async void Begin_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel || _stage == ScanStage)
            return;

        // The scan step shows itself first, then reports itself done. The flag keeps
        // ScanGamesAsync from hiding onboarding out from under the step being shown.
        viewModel.IsScanScreenComplete = false;
        viewModel.IsOnboardingScanActive = true;
        _crate.Reset();
        ShowStage(ScanStage);

        try
        {
            await viewModel.ScanGamesCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            // A failed scan must still let the player reach their shelf.
            Debug.WriteLine($"[Onboarding] scan failed: {ex}");
        }
        finally
        {
            viewModel.IsOnboardingScanActive = false;
            viewModel.IsOnboardingVisible = true;
            viewModel.IsScanScreenComplete = true;
        }
    }

    private async void OpenLibrary_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
            return;

        // A sign-in still waiting for its code would carry on with nothing on screen to scan.
        // Only then: once signed in, cancelling would stop the sync itself.
        if (viewModel.IsSteamQrPanelOpen && viewModel.CancelSteamSignInCommand.CanExecute(null))
            viewModel.CancelSteamSignInCommand.Execute(null);

        // The crate keeps what it holds while onboarding fades out; the next scan empties it.
        _crate.IsEnabled = false;
        await viewModel.CompleteOnboardingAsync(scanOnStartup: true, launchSteamSilent: false);
        viewModel.IsOnboardingVisible = false;
    }

    private void ShowStage(int stage)
    {
        _stage = Math.Clamp(stage, 0, ScanStage);
        Reveal.SetIsOpen(IntroStep, _stage == 0);
        Reveal.SetIsOpen(ScanStep, _stage == ScanStage);
        _crate.IsEnabled = _stage == ScanStage;

        // The active dot stretches into a short bar; the rest stay quiet.
        IBrush active = this.FindResource("CodecPrimaryBrush") as IBrush ?? Brushes.Orange;
        IBrush inactive = this.FindResource("CodecTextMutedBrush") as IBrush ?? Brushes.Gray;
        Border[] dots = [Progress0, Progress1];

        for (int index = 0; index < dots.Length; index++)
        {
            bool isActive = index == _stage;
            dots[index].Width = isActive ? 18 : 5;
            dots[index].Background = isActive ? active : inactive;
            dots[index].Opacity = isActive ? 1 : 0.35;
        }
    }
}
