using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NextCommander.App.Views.Dialogs;

namespace NextCommander.App.Views.Editor;

/// <summary>The AI's new text beside the current one; nothing changes unless Replace is chosen.</summary>
public sealed class AiEditPreviewDialog : DialogWindow
{
    public AiEditPreviewDialog(string before, string after, string note)
        : base("AI proposal", 900)
    {
        if (note.Trim().Length > 0)
        {
            Body.Children.Add(new TextBlock { Text = note.Trim(), TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Classes = { "noloc" } });
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        void Side(int column, string title, string text)
        {
            var label = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
            Grid.SetColumn(label, column);
            grid.Children.Add(label);
            var box = new TextBox
            {
                Text = text,
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 380,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace"),
                VerticalContentAlignment = VerticalAlignment.Top,
                Classes = { "noloc" },
            };
            ScrollViewer.SetVerticalScrollBarVisibility(box, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
            Grid.SetColumn(box, column);
            Grid.SetRow(box, 1);
            grid.Children.Add(box);
        }
        Side(0, "Now", before);
        Side(2, "Proposed", after);
        Body.Children.Add(grid);
        AddButton("Replace", () =>
        {
            Replace = true;
            Close();
        }, isDefault: true);
        AddButton("Cancel", Close, isCancel: true);
    }

    /// <summary>Replace was chosen.</summary>
    public bool Replace { get; private set; }
}
