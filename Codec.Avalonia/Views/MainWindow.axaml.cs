using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Codec.ViewModels;
using System.Linq;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Codec.Infrastructure;
using Codec.Models;
using Lucide.Avalonia;
using System.Diagnostics;

namespace Codec.Views;

public sealed partial class MainWindow : Window
{
    // Bounded so a stuck disk cannot keep a closed window's process alive indefinitely.
    private static readonly TimeSpan SaveFlushTimeout = TimeSpan.FromSeconds(5);

    private bool _libraryLoaded;
    private AvaloniaWindowService? _windowService;
    private TrayService? _trayService;

    // Only the normal state is worth remembering: a maximized window reports the screen, and a
    // minimized one reports nothing useful.
    private PixelPoint _normalPosition;
    private Size _normalSize;
    private bool _placementCaptureQueued;
    private CancellationTokenSource? _stateShift;
    private MainViewModel? _railViewModel;

    public MainWindow()
    {
        InitializeComponent();
        _normalSize = ClientSize;
        PositionChanged += OnPositionChanged;
        Opened += OnOpened;
        Closing += OnClosing;
        Closed += OnClosed;
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        AddHandler(ContextRequestedEvent, OnContextRequested);
    }

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (DataContext is not MainViewModel { IsAnyModalOpen: false } ||
            FindGameTarget(e.Source) is not { } target)
        {
            return;
        }

        GameMenu.PlacementTarget = target;
        GameMenu.DataContext = target.DataContext;
        GameMenu.IsOpen = true;
        e.Handled = true;
    }

    private static Control? FindGameTarget(object? source)
    {
        for (var visual = source as Visual; visual != null; visual = visual.GetVisualParent())
        {
            if (visual is Control { DataContext: Game } control &&
                (control.Classes.Contains("cover-card") || control.Classes.Contains("rail-item")))
            {
                return control;
            }
        }
        return null;
    }

    /// <summary>A window that starts maximized is never seen in its normal state, so the saved place stands for it.</summary>
    public void KeepPlacement(int? x, int? y, double? width, double? height)
    {
        if (x is { } left && y is { } top)
            _normalPosition = new PixelPoint(left, top);
        if (width is { } wide && height is { } high)
            _normalSize = new Size(wide, high);
    }

    public void ConfigureLifecycle(AvaloniaWindowService windowService, TrayService trayService)
    {
        _windowService = windowService;
        _trayService = trayService;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_railViewModel != null)
            _railViewModel.RailRevealRequested -= OnRailRevealRequested;

        _railViewModel = DataContext as MainViewModel;
        if (_railViewModel != null)
            _railViewModel.RailRevealRequested += OnRailRevealRequested;

        base.OnDataContextChanged(e);
    }

    /// <summary>
    /// Waits for the request that raised it to finish, so the list already holds the rows it
    /// was just given, but still runs before the next frame is laid out and drawn. The rail
    /// therefore never shows the old position first.
    /// </summary>
    private void OnRailRevealRequested(Game game) =>
        Dispatcher.UIThread.Post(() => RevealRailRow(game), DispatcherPriority.Normal);

    /// <summary>
    /// Scrolls the rail so a game's row stands where the first row stands at the top of the
    /// list, or as close to it as the list can scroll. A plain ScrollIntoView stops at the
    /// nearest edge, which for a row further down is the bottom, behind the fade above the
    /// mascot.
    ///
    /// The row may not be realised yet, so the list first scrolls it into view the usual way,
    /// which makes the container, and the exact offset is read from that container.
    /// </summary>
    private void RevealRailRow(Game game)
    {
        if (RailList.ItemsSource is not System.Collections.IList items)
            return;

        int index = items.IndexOf(game);
        if (index < 0 || RailList.FindDescendantOfType<ScrollViewer>() is not { } scroller)
            return;

        RailList.ScrollIntoView(index);
        RailList.UpdateLayout();

        if (RailList.ContainerFromIndex(index) is not Control row ||
            row.TranslatePoint(default, scroller) is not { } rowTop)
        {
            return;
        }

        // The first row rests below the list's top padding and its own margin; this row lands
        // on the same line.
        double restingTop = RailList.Padding.Top + row.Margin.Top;
        double maximum = Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height);
        double target = Math.Clamp(scroller.Offset.Y + rowTop.Y - restingTop, 0, maximum);

        scroller.Offset = new Vector(scroller.Offset.X, target);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ClientSizeProperty)
            CapturePlacementSoon();

        if (change.Property == WindowStateProperty)
        {
            // Windows shows a restore glyph once maximized, never a second maximize square.
            if (MaximizeGlyph is not null)
            {
                MaximizeGlyph.Kind = WindowState == WindowState.Maximized
                    ? LucideIconKind.Copy
                    : LucideIconKind.Square;
            }

            if (WindowState != WindowState.Minimized)
                _ = DissolveThroughResizeAsync();
        }
    }

    private void OnPositionChanged(object? sender, PixelPointEventArgs e) => CapturePlacementSoon();

    /// <summary>
    /// Carries the content through a window size change.
    ///
    /// The frame itself is animated by the compositor, but the shelf re-columns in a single
    /// frame underneath it, and that snap is what reads as abrupt. Dipping the content across
    /// the change turns it into a dissolve. The class has to leave again or the animation
    /// cannot run a second time.
    /// </summary>
    private async Task DissolveThroughResizeAsync()
    {
        // Details spans the caption row and so is a sibling of the shelf, not a child of it.
        Control[] surfaces = [ContentHost, DetailsHost];
        if (surfaces.Any(surface => surface is null))
            return;

        _stateShift?.Cancel();
        var shift = new CancellationTokenSource();
        _stateShift = shift;

        foreach (Control surface in surfaces)
        {
            surface.Classes.Remove("state-shift");
            surface.Classes.Add("state-shift");
        }

        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(300), shift.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        foreach (Control surface in surfaces)
            surface.Classes.Remove("state-shift");

        if (ReferenceEquals(_stateShift, shift))
            _stateShift = null;

        shift.Dispose();
    }

    /// <summary>
    /// Records the placement once the window state has settled.
    ///
    /// Maximizing changes the client size before it changes WindowState, so reading the size
    /// inline records the maximized rectangle as if it were the user's chosen one. Deferring to
    /// the next dispatcher pass means the state is already correct, and the capture is skipped
    /// entirely unless the window is genuinely in its normal state.
    ///
    /// ClientSize, not FrameSize: Window.Width sets the client area, so saving the outer frame
    /// and restoring it as Width grows the window by the frame inset on every launch.
    /// </summary>
    private void CapturePlacementSoon()
    {
        if (_placementCaptureQueued)
            return;

        _placementCaptureQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _placementCaptureQueued = false;
            if (WindowState != WindowState.Normal)
                return;

            _normalSize = ClientSize;
            _normalPosition = Position;
        }, DispatcherPriority.Background);
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        // DWM owns the frame, and it only rounds the corners and darkens the border when told.
        WindowChrome.ApplyNativeFrame(this);

        if (_libraryLoaded || DataContext is not MainViewModel viewModel)
            return;

        _libraryLoaded = true;

        // The launch sequence covers the load rather than following it, so the two run
        // together and background work only begins once the shelf is really on screen.
        Task load = viewModel.LoadLibraryAsync();
        await Startup.PlayAsync(load);

        if (load.IsFaulted)
            Debug.WriteLine($"[Startup] library load failed: {load.Exception}");

        _ = viewModel.StartBackgroundMaintenanceAsync();
        _ = viewModel.CheckForUpdatesCommand.ExecuteAsync(null);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
            return;

        if ((e.KeyModifiers & KeyModifiers.Control) != 0 && e.Key is Key.F or Key.S)
        {
            if (CanFocusSearch(viewModel))
            {
                FocusSearch(viewModel);
                e.Handled = true;
            }

            return;
        }

        // The media overlay owns the arrow keys while it is up, the same step the buttons make.
        if (viewModel.IsMediaOverlayOpen && e.Key is (Key.Left or Key.Right) && e.Source is not TextBox)
        {
            DetailsHost.StepMedia(e.Key == Key.Right ? 1 : -1);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && ReferenceEquals(e.Source, SearchBox))
        {
            ReleaseSearchFocus(viewModel);
            e.Handled = true;
            return;
        }

        if (e.Key is not (Key.Back or Key.Escape) || e.Source is TextBox)
            return;

        // The first-close prompt is the most modal thing on screen, so it answers first.
        if (viewModel.IsCloseChoiceVisible)
            viewModel.IsCloseChoiceVisible = false;
        else if (viewModel.IsResetConfirmVisible || viewModel.IsDisconnectConfirmVisible)
        {
            viewModel.IsResetConfirmVisible = false;
            viewModel.IsDisconnectConfirmVisible = false;
        }
        else if (viewModel.IsSettingsVisible)
            viewModel.IsSettingsVisible = false;
        else if (!TryCloseDetailLayer(viewModel))
            return;

        e.Handled = true;
    }

    /// <summary>
    /// Right-click anywhere on the details page is Back, one layer at a time.
    /// </summary>
    private void Details_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.RightButtonPressed ||
            DataContext is not MainViewModel viewModel ||
            viewModel.IsSettingsVisible ||
            viewModel.IsResetConfirmVisible)
        {
            return;
        }

        if (TryCloseDetailLayer(viewModel))
            e.Handled = true;
    }

    /// <summary>
    /// Peels one layer off the details page: the transient surfaces the view owns, then the
    /// overlays, then the page itself. Shared so Back, Escape and right-click all agree.
    /// </summary>
    private bool TryCloseDetailLayer(MainViewModel viewModel)
    {
        if (DetailsHost.TryCloseTransientLayer())
            return true;

        if (viewModel.IsMediaOverlayOpen)
            DetailsHost.CloseMediaOverlay();
        else if (viewModel.IsFranchiseOverlayOpen)
            viewModel.CloseFranchiseOverlayCommand.Execute(null);
        else if (viewModel.IsGameSettingsOpen)
            viewModel.CloseGameSettingsCommand.Execute(null);
        else if (viewModel.IsDetailsVisible && viewModel.BackCommand.CanExecute(null))
            viewModel.BackCommand.Execute(null);
        else
            return false;

        return true;
    }

    /// <summary>
    /// The shortcut belongs to the shelf, not to whatever is covering it. While an overlay
    /// owns the screen, or the library is still arriving, Ctrl+F does nothing at all.
    /// </summary>
    private static bool CanFocusSearch(MainViewModel viewModel) =>
        viewModel.IsUiEnabled &&
        viewModel.HasGames &&
        !viewModel.IsInitialLoading &&
        !viewModel.IsAnyModalOpen;

    /// <summary>
    /// Opens the rail first if it is closed. The search box lives inside it, and a collapsed
    /// rail is zero pixels wide, so focusing straight into it put the caret nowhere.
    /// </summary>
    private void FocusSearch(MainViewModel viewModel)
    {
        if (viewModel.IsSidebarCollapsed)
            viewModel.ToggleSidebarCommand.Execute(null);

        Dispatcher.UIThread.Post(() =>
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        }, DispatcherPriority.Background);
    }

    // Escape empties a search first; with nothing typed it hands the keyboard back to the shelf.
    private void ReleaseSearchFocus(MainViewModel viewModel)
    {
        if (!string.IsNullOrEmpty(SearchBox.Text))
        {
            SearchBox.Text = string.Empty;
            return;
        }

        FocusManager?.Focus(null);
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        // Saved first, so it is recorded whether this close ends the process or hides to tray.
        if (DataContext is MainViewModel current)
        {
            current.SaveWindowPlacement(
                _normalPosition.X,
                _normalPosition.Y,
                _normalSize.Width,
                _normalSize.Height,
                WindowState == WindowState.Maximized);
        }

        if (_windowService?.IsShutdownRequested == true || DataContext is not MainViewModel viewModel)
            return;

        // A developer build always closes outright: no tray and no question about it.
        if (viewModel.IsDebugMode)
            return;

        if (viewModel.HasCloseBehaviorChoice && !viewModel.CloseToTray)
            return;

        // Windows is shutting down or signing out, which nothing may hold up.
        if (e.CloseReason == WindowCloseReason.OSShutdown)
            return;

        e.Cancel = true;
        if (viewModel.HasCloseBehaviorChoice)
        {
            _trayService?.Show();
            // A trailer would go on sounding from the hidden window.
            DetailsHost.CloseMediaOverlay();
            Hide();
            return;
        }

        viewModel.IsCloseChoiceVisible = true;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _trayService?.Dispose();
        _trayService = null;

        // The process ends right after the main window closes, which would cut off saves
        // still queued in the background, including the placement save from OnClosing. The
        // writers never need the UI thread, so blocking here cannot deadlock.
        App.Services.AppSettings.Flush(SaveFlushTimeout);
        App.Services.LibraryStorage.Flush(SaveFlushTimeout);
    }

    private async void KeepCodecOpen_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
            return;

        viewModel.IsCloseChoiceVisible = false;
        await viewModel.SetCloseToTrayAsync(true);
        _trayService?.Show();
        DetailsHost.CloseMediaOverlay();
        Hide();
    }

    private async void CloseCodec_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel)
            return;

        viewModel.IsCloseChoiceVisible = false;
        await viewModel.SetCloseToTrayAsync(false);
        _windowService?.CloseApplication();
    }

    private void CloseChoiceScrim_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
            viewModel.IsCloseChoiceVisible = false;
        e.Handled = true;
    }

    private void MinimizeWindow_Click(object? sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void MaximizeWindow_Click(object? sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void CloseWindow_Click(object? sender, RoutedEventArgs e)
        => Close();

    private void Sidebar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.RightButtonPressed ||
            IsInsideRailItem(e.Source) ||
            DataContext is not MainViewModel viewModel)
        {
            return;
        }

        viewModel.ToggleSidebarCommand.Execute(null);
        e.Handled = true;
    }

    private static bool IsInsideRailItem(object? source)
    {
        for (var visual = source as Avalonia.Visual; visual != null; visual = visual.GetVisualParent())
        {
            if (visual is Button button && button.Classes.Contains("rail-item"))
                return true;
        }
        return false;
    }

    private void SettingsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
            viewModel.IsSettingsVisible = true;
    }

    private void SettingsScrim_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
            viewModel.IsSettingsVisible = false;
        e.Handled = true;
    }
}
