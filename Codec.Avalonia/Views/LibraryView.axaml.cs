using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Codec.ViewModels;

namespace Codec.Views;

public sealed partial class LibraryView : UserControl
{
    /// <summary>The gap kept between the control row and scrolled covers.</summary>
    private const double TopBand = 16;

    private Control? _presenter;
    private LinearGradientBrush? _mask;
    private GradientStop? _clearEdge;
    private GradientStop? _solidEdge;
    private double _band;

    public LibraryView()
    {
        InitializeComponent();
        Shelf.TemplateApplied += Shelf_TemplateApplied;
        Shelf.ScrollChanged += Shelf_ScrollChanged;
    }

    private void ClearSourceFilter_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
            viewModel.SelectedImportFilter = null;
    }

    private void SortList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // Choosing a sort closes the dropdown; the toggle owns the popup's open state.
        SortToggle.IsChecked = false;
    }

    private void Shelf_TemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        // The mask goes on the presenter, not the scroller, so the scroll bar beside it is never masked.
        _presenter = e.NameScope.Find<Control>("PART_ContentPresenter");
        _band = 0;
        UpdateMask();
    }

    private void Shelf_ScrollChanged(object? sender, ScrollChangedEventArgs e) => UpdateMask();

    /// <summary>
    /// At rest nothing is masked, so a hovered first-row card can grow upward. As soon as the shelf scrolls,
    /// the top 16 px of the viewport are hidden, so covers never come closer than 16 px to the filters.
    /// </summary>
    private void UpdateMask()
    {
        if (_presenter is null)
            return;

        var height = _presenter.Bounds.Height;
        var band = height > 0 && Shelf.Offset.Y > 0 ? TopBand : 0;
        if (band == _band && (band == 0 || _mask is not null && Math.Abs(_solidEdge!.Offset - band / height) < 1e-9))
            return;

        _band = band;
        if (band == 0)
        {
            _presenter.OpacityMask = null;
            return;
        }

        var edge = band / height;
        if (_mask is null)
        {
            _clearEdge = new GradientStop(Colors.Transparent, edge);
            _solidEdge = new GradientStop(Colors.Black, edge);
            _mask = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { _clearEdge, _solidEdge },
            };
        }
        else
        {
            _clearEdge!.Offset = edge;
            _solidEdge!.Offset = edge;
        }

        _presenter.OpacityMask = _mask;
    }
}
