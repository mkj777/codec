using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Codec.Models;
using Codec.ViewModels;

namespace Codec.Views;

public sealed partial class GameContextMenu : UserControl
{
    public GameContextMenu()
    {
        InitializeComponent();
    }

    private void ToggleFavorite_Click(object? sender, RoutedEventArgs e)
    {
        this.FindLogicalAncestorOfType<Popup>()?.Close();

        if (DataContext is Game game &&
            Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow.DataContext: MainViewModel viewModel })
        {
            viewModel.ToggleFavoriteCommand.Execute(game);
        }
    }
}
