using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NextCommander.Core.Localization;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Dialogs;

/// <summary>The items of Copy share link... and how to make their links.</summary>
/// <param name="Expiring">Some items get a signed address that ends (S3, Azure): the lifetime is asked.</param>
/// <param name="Public">Some items get a cloud drive's link that anyone who has it can open: a warning is shown.</param>
/// <param name="Skipped">Selected items that cannot get a link (left out).</param>
/// <param name="Lifetime">The lifetime chosen first.</param>
public sealed record ShareLinkRequest(IReadOnlyList<VfsEntry> Entries, bool Expiring, bool Public, int Skipped, TimeSpan Lifetime,
    Func<TimeSpan, CancellationToken, Task<ShareLinkOutcome>> Create, Func<string, Task> Copy);

/// <summary>The links made and the items that failed with the service's message.</summary>
public sealed record ShareLinkOutcome(IReadOnlyList<ShareLink> Links, IReadOnlyList<(VfsEntry Entry, string Error)> Failures);

/// <summary>
/// Copy share link... (user's request, 28 November 2026): the items, for S3 / Azure the lifetime of the link, for cloud
/// drives the warning that the link opens the item to anyone who has it. "Create and copy" makes the links, shows them
/// and copies them one per line.
/// </summary>
public sealed class ShareLinkDialog : DialogWindow
{
    /// <summary>The lifetimes offered (none beyond <see cref="ShareLinks.MaxLifetime"/>).</summary>
    public static readonly IReadOnlyList<(TimeSpan Lifetime, string Text)> Lifetimes =
    [
        (TimeSpan.FromHours(1), "1 hour"),
        (TimeSpan.FromDays(1), "1 day"),
        (TimeSpan.FromDays(7), "7 days"),
    ];

    private readonly ShareLinkRequest _request;
    private readonly RadioButton[] _lifetimes = [];
    private readonly TextBox _links = new()
    {
        IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, MaxHeight = 160, IsVisible = false, Classes = { "noloc", "nc-mono" },
    };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly TextBlock _errors = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false, Classes = { "noloc" } };
    private readonly Button _create;
    private readonly Button _copy;
    private readonly Button _close;
    private CancellationTokenSource? _running;

    public ShareLinkDialog(ShareLinkRequest request)
        : base("Copy share link", 560)
    {
        _request = request;
        Body.Children.Add(new TextBlock
        {
            Text = request.Entries.Count == 1 ? request.Entries[0].Name : ItemsText(request.Entries.Count),
            FontSize = 16, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" },
        });
        if (request.Expiring)
        {
            Body.Children.Add(Label("The link works for:"));
            var selected = Lifetimes.Select((l, i) => (l, i)).OrderBy(x => Math.Abs((x.l.Lifetime - request.Lifetime).Ticks)).First().i;
            var (box, options) = Services.Design.Nc.Segmented(Lifetimes.Select(l => l.Text).ToList(), selected);
            _lifetimes = options;
            Body.Children.Add(box);
            Body.Children.Add(Label("Anyone who has the link can download the file until then. With temporary keys (AWS profile, SSO) the link ends with them."));
        }
        if (request.Public)
        {
            Body.Children.Add(Label("Anyone who has the link can view the item, until the link is removed on the service. When the account's rules allow no public links, the link is made for the people of the same organization."));
        }
        if (request.Skipped > 0)
        {
            Body.Children.Add(Label(Format("{0} selected items cannot get a link here and are left out.", request.Skipped)));
        }
        _errors[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("NcBadBrush");
        Body.Children.AddRange([_links, _status, _errors]);

        _create = AddButton("Create and copy", () => _ = CreateAsync(), isDefault: true);
        _copy = AddButton("Copy again", () => _ = CopyAsync());
        _copy.IsVisible = false;
        _close = AddButton("Cancel", Close, isCancel: true);
    }

#pragma warning disable CA1863 // the pattern is the translation of the running language
    private static string ItemsText(int count) => Format("{0} items", count);

    /// <summary>A translated pattern filled in.</summary>
    private static string Format(string pattern, object value) => string.Format(CultureInfo.CurrentCulture, Localizer.T(pattern), value);
#pragma warning restore CA1863

    /// <summary>The lifetime the links were made with (null: closed without links).</summary>
    public TimeSpan? Result { get; private set; }

    /// <summary>The lifetime chosen now.</summary>
    public TimeSpan Lifetime => _lifetimes.Length == 0 ? _request.Lifetime
        : Lifetimes[Math.Max(0, Array.FindIndex(_lifetimes, o => o.IsChecked == true))].Lifetime;

    /// <summary>Tests: choose a lifetime by its place in <see cref="Lifetimes"/>.</summary>
    public void ChooseLifetime(int index) => _lifetimes[index].IsChecked = true;

    /// <summary>The links shown (one per line).</summary>
    public string LinksText => _links.Text ?? string.Empty;

    public string StatusText => _status.IsVisible ? _status.Text ?? string.Empty : string.Empty;

    public string ErrorText => _errors.IsVisible ? _errors.Text ?? string.Empty : string.Empty;

    /// <summary>Makes the links, shows them and copies them (the default button).</summary>
    public async Task CreateAsync()
    {
        if (_running is not null)
        {
            return;
        }
        _running = new CancellationTokenSource();
        _create.IsEnabled = false;
        foreach (var option in _lifetimes)
        {
            option.IsEnabled = false;
        }
        _status.Text = Localizer.T("Making the links...");
        _status.IsVisible = true;
        try
        {
            var lifetime = Lifetime;
            var outcome = await _request.Create(lifetime, _running.Token);
            if (outcome.Failures.Count > 0)
            {
                _errors.Text = string.Join("\n", outcome.Failures.Select(f => f.Entry.Name + ": " + f.Error));
                _errors.IsVisible = true;
            }
            if (outcome.Links.Count == 0)
            {
                _status.IsVisible = false;
                _create.IsEnabled = true;
                return;
            }
            Result = lifetime;
            _links.Text = string.Join("\n", outcome.Links.Select(l => l.Url));
            _links.IsVisible = true;
            var notes = new List<string> { Localizer.T("The links are copied to the clipboard.") };
            if (outcome.Links.FirstOrDefault(l => l.Expires is not null)?.Expires is { } expires)
            {
                notes.Add(Format("They work until {0}.", expires.LocalDateTime.ToString("g", CultureInfo.CurrentCulture)));
            }
            if (outcome.Links.Where(l => l.OrganizationOnly).Select(l => l.Path.Name).ToList() is { Count: > 0 } organization)
            {
                notes.Add(Format("Only people of the same organization can open: {0}", string.Join(", ", organization)));
            }
            _status.Text = string.Join(" ", notes);
            _create.IsVisible = false;
            _copy.IsVisible = true;
            _close.Content = Localizer.T("Close");
            await CopyAsync();
        }
        finally
        {
            _running.Dispose();
            _running = null;
        }
    }

    private Task CopyAsync() => _request.Copy(LinksText);

    protected override void OnClosed(EventArgs e)
    {
        _running?.Cancel();
        base.OnClosed(e);
    }
}
