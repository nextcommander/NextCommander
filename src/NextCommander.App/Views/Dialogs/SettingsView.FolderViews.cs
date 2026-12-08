using Avalonia.Controls;
using Avalonia.Layout;

namespace NextCommander.App.Views.Dialogs;

public sealed partial class SettingsView
{
    /// <summary>How many folders keep their own view (set by the main window; null: none known).</summary>
    public static Func<int>? FolderViewCount { get; set; }

    /// <summary>Forgets the view of every folder (set by the main window).</summary>
    public static Action? ClearFolderViews { get; set; }

    /// <summary>The number of folders with their own view and Forget all (at once, like clearing an index).</summary>
    private static SettingItem FolderViewsItem(string page) => new(page, "Navigation", "Folders with their own view",
        "Forget all: every folder shows the defaults again. One folder: Show > Forget this folder's view.",
        (_, _) =>
        {
            var count = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            var forget = new Button { Content = "Forget all", IsEnabled = ClearFolderViews is not null };
            void ShowCount()
            {
                var n = FolderViewCount?.Invoke() ?? 0;
                count.Text = string.Format(System.Globalization.CultureInfo.CurrentCulture, "{0} folders", n.ToString("N0", System.Globalization.CultureInfo.CurrentCulture));
                forget.IsEnabled = ClearFolderViews is not null && n > 0;
            }
            forget.Click += (_, _) =>
            {
                ClearFolderViews?.Invoke();
                ShowCount();
            };
            ShowCount();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            row.Children.Add(count);
            row.Children.Add(forget);
            return row;
        },
        (_, _) => { }, Indent: true);
}
