using System;
using System.ComponentModel;
using Avalonia;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Codec.Controls;
using Codec.ViewModels;

namespace Codec.Views;

public sealed partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => WatchViewModel();
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private MainViewModel? _watched;

    private void WatchViewModel()
    {
        if (_watched != null)
            _watched.PropertyChanged -= ViewModel_PropertyChanged;
        _watched = ViewModel;
        if (_watched != null)
            _watched.PropertyChanged += ViewModel_PropertyChanged;
    }

    private Avalonia.Input.IInputElement? _focusBeforeOpen;

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsSettingsVisible))
        {
            DebugFlyout.IsOpen = ViewModel is { IsSettingsVisible: true, IsDebugMode: true };
            MoveFocusWithSettings(ViewModel?.IsSettingsVisible == true);
        }

        if (e.PropertyName == nameof(MainViewModel.SelectedOptionsSection))
            SectionScroller.Offset = default;

        // The row sits at the bottom of the overlay, so without this the list opens below
        // the fold and the chevron turns with nothing visibly happening.
        if (e.PropertyName == nameof(MainViewModel.IsHiddenGamesExpanded) && ViewModel?.IsHiddenGamesExpanded == true)
            Dispatcher.UIThread.Post(() => HiddenGamesList.BringIntoView(), DispatcherPriority.Loaded);
    }

    // Opening puts the keyboard on the chosen section; closing hands it back to where it was.
    private void MoveFocusWithSettings(bool opened)
    {
        if (opened)
        {
            _focusBeforeOpen = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            Dispatcher.UIThread.Post(
                () => SectionButtons().FirstOrDefault(button => button.Classes.Contains("on"))?.Focus(),
                DispatcherPriority.Loaded);
            return;
        }

        _focusBeforeOpen?.Focus();
        _focusBeforeOpen = null;
    }

    private Button[] SectionButtons() => SectionNav.Children.OfType<Button>().ToArray();

    // Left and Right step between sections and keep the keyboard on the chosen one.
    private void SectionNav_KeyDown(object? sender, KeyEventArgs e)
    {
        int step = e.Key switch { Key.Left => -1, Key.Right => 1, _ => 0 };
        if (step == 0 || ViewModel is not { } viewModel || e.Source is not Button source)
            return;

        Button[] buttons = SectionButtons();
        int index = Array.IndexOf(buttons, source) + step;
        e.Handled = true;
        if (index < 0 || index >= buttons.Length)
            return;

        viewModel.SelectOptionsSectionCommand.Execute(buttons[index].CommandParameter);
        buttons[index].Focus(NavigationMethod.Directional);
    }

    // A row answers a click anywhere along it by doing what its control does.
    private void SettingRow_Tapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Border row)
            return;

        for (var visual = e.Source as Avalonia.Visual; visual != null && !ReferenceEquals(visual, row); visual = visual.GetVisualParent())
        {
            if (visual is Button or ToggleButton or ToggleSwitch)
                return;
        }

        if (row.GetVisualDescendants().OfType<ToggleSwitch>().FirstOrDefault() is { } toggle)
            toggle.IsChecked = toggle.IsChecked != true;
        else if (row.GetVisualDescendants().OfType<ToggleButton>().FirstOrDefault() is { } menu)
            menu.IsChecked = menu.IsChecked != true;
    }

    private void Close_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel != null)
            ViewModel.IsSettingsVisible = false;
    }

    private void ThemeList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // Choosing a design closes the menu; the toggle owns the popup's open state.
        ThemeToggle.IsChecked = false;
    }

    private void ShowDisconnect_Click(object? sender, RoutedEventArgs e) => OpenFlyout(DisconnectFlyout, SteamRow, vm => vm.IsDisconnectConfirmVisible = true);
    private void HideDisconnect_Click(object? sender, RoutedEventArgs e) => CloseConfirmations();

    private async void ConfirmDisconnect_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel?.DisconnectSteamCommand.CanExecute(null) == true)
            await ViewModel.DisconnectSteamCommand.ExecuteAsync(null);
        CloseConfirmations();
    }

    private void ShowReset_Click(object? sender, RoutedEventArgs e) => OpenFlyout(ResetFlyout, ResetButton, vm => vm.IsResetConfirmVisible = true);
    private void HideReset_Click(object? sender, RoutedEventArgs e) => CloseConfirmations();

    // A question opens beside the surface, not inside it, so the rows keep their places. The
    // offset reaches from the row's right edge to the surface's, plus a gap.
    private void OpenFlyout(Popup flyout, Control row, Action<MainViewModel> open)
    {
        if (ViewModel is not { } viewModel)
            return;

        var rowRight = row.TranslatePoint(new Point(row.Bounds.Width, 0), Surface)?.X ?? row.Bounds.Width;
        flyout.HorizontalOffset = Surface.Bounds.Width - rowRight + FlyoutGap;
        open(viewModel);
    }

    private const double FlyoutGap = 12;

    private void Flyout_Opened(object? sender, EventArgs e)
    {
        if (sender is not Popup { Child: { } card })
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (card.GetVisualDescendants().OfType<Button>().LastOrDefault() is { } cancel)
                cancel.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void Flyout_Closed(object? sender, EventArgs e)
    {
        if (ViewModel?.IsSettingsVisible != true)
            return;

        Control origin = ReferenceEquals(sender, ResetFlyout) ? ResetButton : DisconnectButton;
        Dispatcher.UIThread.Post(() => { if (origin.IsEffectivelyVisible) origin.Focus(); }, DispatcherPriority.Loaded);
    }

    private void CloseConfirmations()
    {
        if (ViewModel is not { } viewModel)
            return;

        viewModel.IsResetConfirmVisible = false;
        viewModel.IsDisconnectConfirmVisible = false;
    }

}
