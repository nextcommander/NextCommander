using Avalonia.Controls;
using Avalonia.Media;
using NextCommander.Core.Documents;

using Nc = NextCommander.App.Services.Design.Nc;

namespace NextCommander.App.Views.Dialogs;

/// <summary>What Convert to PDF... asks about.</summary>
/// <param name="Names">The documents' names.</param>
/// <param name="OtherFolder">The other panel's folder as shown (null: it cannot take files, only "beside each file").</param>
/// <param name="Target">The place chosen first.</param>
/// <param name="Existing">The choice for taken names first.</param>
public sealed record ConvertToPdfRequest(IReadOnlyList<string> Names, string? OtherFolder, PdfTarget Target, PdfExisting Existing);

/// <summary>The answer of Convert to PDF....</summary>
public sealed record ConvertToPdfChoice(PdfTarget Target, PdfExisting Existing);

/// <summary>
/// Convert to PDF... (user's request, 20 December 2026): where the PDFs go (the other panel's folder, or beside each
/// document) and what to do when a PDF of the same name is there (skip, write over, a new name).
/// </summary>
public sealed class ConvertToPdfDialog : DialogWindow
{
    private readonly RadioButton[] _targets;
    private readonly RadioButton[] _existing;
    private readonly TextBlock _where = new() { Classes = { "nc-hint", "noloc" }, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ConvertToPdfRequest _request;

    public ConvertToPdfDialog(ConvertToPdfRequest request)
        : base("Convert to PDF", 520)
    {
        _request = request;
        SetHeader(Nc.Icons.File, "Convert to PDF",
            request.Names.Count == 1 ? request.Names[0] : CountText(request.Names.Count), translateMeta: false);

        Body.Children.Add(Label("Put the PDFs", bold: true));
        var (targets, targetOptions) = Nc.Segmented(["In the other panel", "Beside each file"], request.OtherFolder is null || request.Target == PdfTarget.NextToEach ? 1 : 0);
        _targets = targetOptions;
        _targets[0].IsEnabled = request.OtherFolder is not null;
        foreach (var option in _targets)
        {
            option.IsCheckedChanged += (_, _) => ShowWhere();
        }
        Body.Children.Add(targets);
        Body.Children.Add(_where);

        Body.Children.Add(Label("When a PDF of the same name is there", bold: true));
        var (existing, existingOptions) = Nc.Segmented(["Skip", "Overwrite", "New name"], request.Existing switch
        {
            PdfExisting.Skip => 0,
            PdfExisting.Overwrite => 1,
            _ => 2,
        });
        _existing = existingOptions;
        Body.Children.Add(existing);
        ShowWhere();

        AddButton("Convert", () =>
        {
            Result = new ConvertToPdfChoice(Target, Existing);
            Close();
        }, isDefault: true);
        AddButton("Cancel", Close, isCancel: true);
    }

#pragma warning disable CA1863 // the pattern is the translation of the running language
    private static string CountText(int count) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, Core.Localization.Localizer.T("{0} documents, converted by LibreOffice"), count);
#pragma warning restore CA1863

    /// <summary>The answer (null: cancelled).</summary>
    public ConvertToPdfChoice? Result { get; private set; }

    public PdfTarget Target => _targets[0].IsChecked == true ? PdfTarget.Folder : PdfTarget.NextToEach;

    public PdfExisting Existing => _existing[0].IsChecked == true ? PdfExisting.Skip : _existing[1].IsChecked == true ? PdfExisting.Overwrite : PdfExisting.NewName;

    /// <summary>Tests: choose the place and the choice for taken names.</summary>
    public void Choose(PdfTarget target, PdfExisting existing)
    {
        _targets[target == PdfTarget.Folder ? 0 : 1].IsChecked = true;
        _existing[(int)existing].IsChecked = true;
    }

    /// <summary>The text under the place: the folder, or the note.</summary>
    public string WhereText => _where.Text ?? string.Empty;

    private void ShowWhere() =>
        _where.Text = Target == PdfTarget.Folder && _request.OtherFolder is { } folder ? folder : Core.Localization.Localizer.T("Each PDF goes into its document's folder.");
}
