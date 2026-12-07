using Avalonia.Controls;

namespace NextCommander.App.Views;

/// <summary>The main menu's items, made when first needed and moved into the window's top menus (<see cref="MainWindow.EnsureMenus"/>).</summary>
public partial class MainMenuItems : Menu
{
    public MainMenuItems()
    {
        InitializeComponent();
    }
}
