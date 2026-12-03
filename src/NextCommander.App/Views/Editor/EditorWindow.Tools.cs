using System.Globalization;
using NextCommander.Core.Text;

namespace NextCommander.App.Views.Editor;

/// <summary>The Tools menu: JSON / XML formatted, Base64 and URL encoding, statistics.</summary>
public sealed partial class EditorWindow
{
    /// <summary>
    /// The selection (or the whole text) changed by <paramref name="transform"/> in one undo step; a text that does not
    /// parse is left as it is and the reason shown.
    /// </summary>
    public async Task<bool> TransformAsync(Func<string, string> transform)
    {
        if (!CanEdit())
        {
            return false;
        }
        var (start, length) = Editor.SelectionLength > 0 ? (Editor.SelectionStart, Editor.SelectionLength) : (0, Doc.TextLength);
        string result;
        try
        {
            result = transform(Doc.GetText(start, length));
        }
        catch (FormatException ex)
        {
            await ShowMessage(ex.Message);
            return false;
        }
        if (_newLine != "\n")
        {
            result = result.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", _newLine, StringComparison.Ordinal);
        }
        Doc.Replace(start, length, result);
        Editor.Select(start, result.Length);
        return true;
    }

    /// <summary>Lines, words, characters and bytes of the selection, or of the whole text.</summary>
    public TextStats Statistics()
    {
        var text = Editor.SelectionLength > 0 ? Editor.SelectedText : Editor.Text;
        return TextTransforms.Stats(text, _encoding);
    }

    private async Task ShowStatisticsAsync()
    {
        var stats = Statistics();
        var encoding = _encoding.WebName.ToUpperInvariant();
        await ShowMessage(Editor.SelectionLength > 0
            ? string.Format(CultureInfo.CurrentCulture, "The selection:\nLines: {0:N0}\nWords: {1:N0}\nCharacters: {2:N0}\nCharacters without spaces: {3:N0}\nBytes ({4}): {5:N0}",
                stats.Lines, stats.Words, stats.Characters, stats.CharactersWithoutSpaces, encoding, stats.Bytes)
            : string.Format(CultureInfo.CurrentCulture, "The whole text:\nLines: {0:N0}\nWords: {1:N0}\nCharacters: {2:N0}\nCharacters without spaces: {3:N0}\nBytes ({4}): {5:N0}",
                stats.Lines, stats.Words, stats.Characters, stats.CharactersWithoutSpaces, encoding, stats.Bytes));
    }
}
