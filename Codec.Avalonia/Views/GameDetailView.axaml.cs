using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Codec.Controls;
using Codec.Media;
using Codec.ViewModels;
using System.ComponentModel;

namespace Codec.Views;

public sealed partial class GameDetailView : UserControl
{
    // The layouts of the facts, measured across the lower half rather than the window: the
    // rail can be open or closed and the facts are what has to hold their columns. A short
    // page takes the tight layout too, as the WinUI page did.
    private const double ComfortableWidth = 900d;
    private const double CompactWidth = 680d;
    private const double TightHeight = 700d;

    // The band the continuous metrics scale across. Below the first the facts are as tight as
    // they get; above the second there is nothing left to gain from more type.
    private const double MetricMinWidth = 520d;
    private const double MetricMaxWidth = 1180d;

    // Game Settings is 300 px wide up to a 1200 px page and reaches 420 px at 1680 px.
    private const double SettingsPanelMinWidth = 300d;
    private const double SettingsPanelMaxWidth = 420d;
    private const double SettingsPanelWidthFraction = 0.25;

    // Dark art needs no scrim under the caption icons; bright art needs a strong one. The
    // average luminance of the top band maps linearly between these onto 0 and the maximum.
    private const double ScrimDarkLuminance = 0.22;
    private const double ScrimBrightLuminance = 0.62;
    private const double ScrimMaxOpacity = 0.85;

    // The corner glow behind the gear uses the same curve on the bottom-right corner's luminance.
    private const double GlowMaxOpacity = 0.9;

    private MainViewModel? _viewModel;
    private long _scrimVersion;

    public GameDetailView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        DetachedFromVisualTree += (_, _) => StopAllVideos();
        HeroOverlay.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty)
                UpdateHeroLogo(HeroOverlay.Bounds.Width);
        };

        // The scrim follows whichever picture the band is showing: the hero, or the cover once
        // the hero has failed.
        HeroArt.PropertyChanged += OnHeroPictureChanged;
        HeroCapsule.PropertyChanged += OnHeroPictureChanged;

        // Tunnelling, because the panel has to answer a click on the page before whatever
        // sits under the pointer gets to.
        AddHandler(PointerPressedEvent, OnRootPointerPressed, RoutingStrategies.Tunnel);
    }

    /// <summary>
    /// Closes whatever the details page itself is holding open, one layer at a time. Back,
    /// Escape and right-click all come through here.
    /// </summary>
    public bool TryCloseTransientLayer()
    {
        // Asked of the open state, not of IsVisible, which stays true through the exit.
        if (Reveal.GetIsOpen(HideConfirmation))
        {
            Reveal.SetIsOpen(HideConfirmation, false);
            return true;
        }

        if (_viewModel?.IsGameSettingsOpen == true)
        {
            _viewModel.CloseGameSettingsCommand.Execute(null);
            return true;
        }

        return false;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == BoundsProperty)
            ApplyResponsiveLayout(Bounds.Size);
    }

    /// <summary>
    /// The WinUI page's three layouts and its continuously scaled metrics. The facts carry a
    /// column of platforms and links beside them; when the lower half gets too narrow or too
    /// short to hold that, the links move under the facts instead.
    /// </summary>
    private void ApplyResponsiveLayout(Size size)
    {
        // Bounds settles during the first arrange, which can land before the named parts of
        // the page are there to be styled.
        if (size.Width <= 0 || PageRoot is null)
            return;

        double pane = Math.Max(0, size.Width - DetailsLowerGrid.Margin.Left - DetailsLowerGrid.Margin.Right);
        bool tight = pane < CompactWidth || size.Height <= TightHeight;
        bool compact = !tight && pane < ComfortableWidth;

        PageRoot.Classes.Set("tight", tight);
        PageRoot.Classes.Set("compact", compact);
        PageRoot.Classes.Set("comfortable", !tight && !compact);

        // The settings panel follows the window rather than the facts.
        SettingsPanel.Width = Math.Clamp(size.Width * SettingsPanelWidthFraction, SettingsPanelMinWidth, SettingsPanelMaxWidth);
        bool settingsTight = size.Width <= 1100 || size.Height <= 690;
        PageRoot.Classes.Set("settings-tight", settingsTight);
        PageRoot.Classes.Set("settings-compact", !settingsTight && (size.Width <= 1320 || size.Height <= 820));

        // Column widths cannot be styled, so they are set here.
        DetailsLowerContentGrid.ColumnDefinitions[1].Width = tight ? new GridLength(0) : GridLength.Auto;
        DetailsContentGrid.ColumnDefinitions[0].Width = new GridLength(tight ? 1 : compact ? 1.05 : 1.1, GridUnitType.Star);

        Resources["DetailsLabelFontSize"] = Scale(pane, 12d, 13d);
        Resources["DetailsValueFontSize"] = Scale(pane, 13d, 15d);
        Resources["DetailsInlineFontSize"] = Scale(pane, 11d, 12d);
        Resources["DetailsLinkFontSize"] = Scale(pane, 12d, 14d);
        Resources["DetailsPlatformIconSize"] = Scale(pane, 16d, 22d);

        double sectionSpacing = Scale(pane, 4d, 8d);
        Resources["DetailsSectionSpacing"] = sectionSpacing;
        DetailsLowerContentGrid.RowSpacing = sectionSpacing;
        DetailsLowerContentGrid.ColumnSpacing = Scale(pane, 4d, 10d);
        DetailsContentGrid.RowSpacing = Scale(pane, 10d, 18d);
        DetailsContentGrid.ColumnSpacing = Scale(pane, 12d, 22d);
        DetailsDescription.MaxWidth = Scale(pane, 220d, 460d);
        DetailsScroller.Padding = new Thickness(Scale(pane, 0d, 4d), Scale(pane, 0d, 3d), 0, 0);
    }

    private void OnHeroPictureChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == CodecImage.SourceProperty || e.Property == CodecImage.IsFailedProperty)
            UpdateHeroScrim();
    }

    /// <summary>
    /// Sets the strength of the scrim under the caption strip from the brightness of the top of
    /// the picture. Measured once per picture off the UI thread and cached; the opacity change
    /// animates through the scrim's own transition.
    /// </summary>
    private void UpdateHeroScrim()
    {
        string? source = HeroArt.IsFailed ? HeroCapsule.Source : HeroArt.Source;
        long version = ++_scrimVersion;

        if (string.IsNullOrWhiteSpace(source))
        {
            ApplyScrims(null);
            return;
        }

        if (ArtLuminance.Peek(source) is { } cached)
        {
            ApplyScrims(cached);
            return;
        }

        // Until it is known the scrims stay down; the art itself is still fading in.
        ApplyScrims(null);
        _ = ArtLuminance.GetAsync(source).ContinueWith(task =>
        {
            if (task.Result is not { } regions)
                return;

            Dispatcher.UIThread.Post(() =>
            {
                // The page may have moved on to another game while this was measured.
                if (version == _scrimVersion)
                    ApplyScrims(regions);
            });
        }, TaskScheduler.Default);
    }

    private void ApplyScrims(ArtLuminance.Regions? regions)
    {
        HeroTopScrim.Opacity = regions is { } r ? ScrimOpacity(r.Top, ScrimMaxOpacity) : 0;
        HeroCornerGlow.Opacity = regions is { } c ? ScrimOpacity(c.Corner, GlowMaxOpacity) : 0;
    }

    private static double ScrimOpacity(double luminance, double max)
    {
        double t = Math.Clamp((luminance - ScrimDarkLuminance) / (ScrimBrightLuminance - ScrimDarkLuminance), 0, 1);
        return t * max;
    }

    /// <summary>
    /// The logo grows with the band and keeps an inset in step with it, as in WinUI. Its box
    /// is set from the band alone, so a logo arriving late lands in room already held for it.
    /// </summary>
    private void UpdateHeroLogo(double width)
    {
        if (width <= 0)
            return;

        double inset = Math.Clamp(width * 0.03, 20, 64);
        double height = Math.Clamp(width * 0.14, 140, 240);

        HeroLogoBox.Margin = new Thickness(inset, inset, 0, 0);
        HeroLogoBox.Height = height;
        HeroLogoBox.MaxWidth = Math.Clamp(height * 2.2, 300, 520);

        // The name sits at the overlay margin plus the logo inset, so the shade reaches back by both.
        HeroTitleShade.Margin = new Thickness(-(HeroOverlay.Margin.Left + inset), -36, -140, -36);
    }

    private static double Scale(double width, double min, double max)
    {
        double progress = (Math.Clamp(width, MetricMinWidth, MetricMaxWidth) - MetricMinWidth)
            / (MetricMaxWidth - MetricMinWidth);
        return min + ((max - min) * progress);
    }

    /// <summary>
    /// A click anywhere outside the Game Settings panel closes it, which is how every other
    /// light-dismissible surface in Codec behaves. The gear that opened it is excluded, or the
    /// click would close the panel here and the command would reopen it a moment later.
    /// </summary>
    private void OnRootPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_viewModel?.IsGameSettingsOpen != true ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
            _viewModel.IsMediaOverlayOpen ||
            _viewModel.IsFranchiseOverlayOpen)
        {
            return;
        }

        if (IsWithin(e.Source as Visual, SettingsPanel) || IsWithin(e.Source as Visual, GameSettingsButton))
            return;

        Reveal.SetIsOpen(HideConfirmation, false);
        _viewModel.CloseGameSettingsCommand.Execute(null);
    }

    private static bool IsWithin(Visual? source, Visual ancestor)
    {
        for (Visual? current = source; current != null; current = current.GetVisualParent())
        {
            if (ReferenceEquals(current, ancestor))
                return true;
        }

        return false;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel != null)
            _viewModel.PropertyChanged -= ViewModel_PropertyChanged;

        _viewModel = DataContext as MainViewModel;
        if (_viewModel != null)
            _viewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsMediaOverlayOpen) && _viewModel?.IsMediaOverlayOpen != true)
            StopAllVideos();

        // Closing keeps the game on the page for the exit, so nothing may keep playing behind it.
        if (e.PropertyName == nameof(MainViewModel.IsDetailsVisible) && _viewModel?.IsDetailsVisible != true)
            StopAllVideos();

        // A confirmation left open belongs to the game it was asked about.
        if (e.PropertyName is nameof(MainViewModel.SelectedGame) or nameof(MainViewModel.IsGameSettingsOpen))
            Reveal.SetIsOpen(HideConfirmation, false);
    }

    private void CloseMediaOverlay_Click(object? sender, RoutedEventArgs e) => CloseMediaOverlay();

    /// <summary>The scrim is part of the overlay's dismiss surface, not a wall.</summary>
    private void MediaScrim_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        CloseMediaOverlay();
        e.Handled = true;
    }

    private void FranchiseScrim_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _viewModel?.CloseFranchiseOverlayCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>
    /// The carousel shows one item at a time and has no navigation of its own, so without
    /// these only the first item could ever be seen.
    /// </summary>
    private void PreviousMedia_Click(object? sender, RoutedEventArgs e) => MediaCarousel.Previous();

    private void NextMedia_Click(object? sender, RoutedEventArgs e) => MediaCarousel.Next();

    /// <summary>
    /// One step through the open media overlay, forward for a positive direction. The window
    /// routes the arrow keys here so they land on the same carousel the buttons drive.
    /// </summary>
    public void StepMedia(int direction)
    {
        if (direction > 0)
            MediaCarousel.Next();
        else
            MediaCarousel.Previous();
    }

    /// <summary>
    /// Stops the players before the overlay goes, so a trailer never keeps playing behind a
    /// closed overlay. The window routes Escape, Back and right-click through here too.
    /// </summary>
    public void CloseMediaOverlay()
    {
        StopAllVideos();
        _viewModel?.CloseMediaOverlayCommand.Execute(null);
    }

    private void StopAllVideos()
    {
        foreach (CodecVideoView video in this.GetVisualDescendants().OfType<CodecVideoView>())
            video.Stop();
    }

    private async void ChangeLaunchScript_Click(object? sender, RoutedEventArgs e)
    {
        if (_viewModel != null)
            await _viewModel.ChangeLaunchScriptCommand.ExecuteAsync(null);
    }

    private async void ChangeExecutable_Click(object? sender, RoutedEventArgs e)
    {
        if (_viewModel != null)
            await _viewModel.ChangeExecutableCommand.ExecuteAsync(null);
    }

    /// <summary>
    /// The confirmation hangs above its buttons and the panel scrolls, so with the buttons near
    /// the top of the view it would open cut off. Once it is laid out it is scrolled into view.
    /// </summary>
    private void ShowHideConfirmation_Click(object? sender, RoutedEventArgs e)
    {
        Reveal.SetIsOpen(HideConfirmation, true);
        Dispatcher.UIThread.Post(() =>
        {
            if (Reveal.GetIsOpen(HideConfirmation))
                HideConfirmation.BringIntoView();
        }, DispatcherPriority.Loaded);
    }

    private void CancelHideConfirmation_Click(object? sender, RoutedEventArgs e)
        => Reveal.SetIsOpen(HideConfirmation, false);

    private async void ConfirmHide_Click(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.HideSelectedGameCommand.CanExecute(null) == true)
            await _viewModel.HideSelectedGameCommand.ExecuteAsync(null);

        Reveal.SetIsOpen(HideConfirmation, false);
    }
}
