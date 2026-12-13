namespace NextCommander.Core.Config;

/// <summary>
/// The column a file list is grouped by (user's request, 9 December 2026): a built-in column's name or
/// "custom:&lt;field&gt;"; null = no groups. The keys are the column keys of the full view.
/// </summary>
public static class GroupKeys
{
    public const string Name = "Name";

    public const string Extension = "Extension";

    public const string Size = "Size";

    public const string Date = "Date";

    public const string Attributes = "Attributes";

    public const string CustomPrefix = "custom:";

    /// <summary>The kind of file (the old "Group by type").</summary>
    public const string Kind = CustomPrefix + "file.kind";

    public static string Custom(string field) => CustomPrefix + field;

    /// <summary>The field of a custom key ("custom:tags.names" → "tags.names"); null for a built-in column.</summary>
    public static string? FieldOf(string? key) =>
        key is not null && key.StartsWith(CustomPrefix, StringComparison.Ordinal) ? key[CustomPrefix.Length..] : null;

    /// <summary>The key of a grouping kept by older versions.</summary>
    public static string? FromLegacy(PanelGrouping grouping) => grouping switch
    {
        PanelGrouping.Type => Kind,
        PanelGrouping.Date => Date,
        PanelGrouping.FirstLetter => Name,
        _ => null,
    };
}
