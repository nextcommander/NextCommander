namespace NextCommander.Core.Rename;

/// <summary>
/// A smart preset of the multi-rename tool: one click fills every option of the window (the masks with the field
/// placeholders, the numbering of same names, the letter case ...); the preview shows the result.
/// </summary>
/// <param name="Id">Stable id; the menu icon is <c>rename.smart.&lt;id&gt;</c>.</param>
/// <param name="Title">The menu text (English, translated at run time).</param>
/// <param name="Make">Changes the default options into the preset's.</param>
public sealed record SmartRenamePreset(string Id, string Title, Action<MultiRenameOptions> Make)
{
    /// <summary>The menu icon's key.</summary>
    public string IconKey => "rename.smart." + Id;

    /// <summary>The options of this preset (from the defaults; the window keeps its reading of the files).</summary>
    public MultiRenameOptions Create()
    {
        var options = new MultiRenameOptions();
        Make(options);
        return options;
    }
}

/// <summary>The smart presets of the multi-rename tool (user's request, 20 December 2026).</summary>
public static class SmartRenamePresets
{
    public static IReadOnlyList<SmartRenamePreset> All { get; } =
    [
        new("photodate", "Photos by date taken: 2026-12-20 14.30.05", o =>
        {
            o.NameMask = "[ExifDate]";
            o.Duplicates = RenameDuplicates.Number;
        }),
        new("photoday", "Photos by day with a counter: 2026-12-20_001", o =>
        {
            o.NameMask = "[ExifDate:yyyy-MM-dd]";
            o.Duplicates = RenameDuplicates.CounterPerName;
            o.CounterDigits = 3;
        }),
        new("musictrack", "Music from tags: 01 Artist - Title", o =>
        {
            o.NameMask = "[Track:2] [Artist] - [Title]";
            o.Duplicates = RenameDuplicates.Number;
        }),
        new("musicalbum", "Music from tags: Artist - Album - 01 Title", o =>
        {
            o.NameMask = "[Artist] - [Album] - [Track:2] [Title]";
            o.Duplicates = RenameDuplicates.Number;
        }),
        new("doctitle", "Documents by their title", o =>
        {
            o.NameMask = "[DocTitle]";
            o.Duplicates = RenameDuplicates.Number;
        }),
        new("tidy", "Clean up names: spaces for _ and .", o => o.TidySpaces = true),
        new("tidytitle", "Clean up names in Title Case", o =>
        {
            o.TidySpaces = true;
            o.Case = CaseMode.Title;
        }),
        new("tidylower", "Clean up names in lower case", o =>
        {
            o.TidySpaces = true;
            o.Case = CaseMode.Lower;
        }),
    ];
}
