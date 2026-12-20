using Avalonia.Headless.XUnit;
using NextCommander.App.Views;
using NextCommander.App.Views.Tools;
using NextCommander.Columns;
using NextCommander.Core.Vfs;
using NextCommander.Tests.Shared;

namespace NextCommander.App.Tests;

/// <summary>Edit music tags... (user's request, 20 December 2026): mixed values, fill from the file name, the cover, save and undo.</summary>
public sealed class MusicTagsUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        MainWindow.MusicTagsOpened = null;
        MusicTagsWindow.PickPictureOverride = null;
        MusicTagsWindow.PickSavePathOverride = null;
        _fx.Dispose();
    }

    private async Task<(ViewModels.MainWindowViewModel Vm, MusicTagsWindow Window)> OpenAsync(params string[] names)
    {
        var (_, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()));
        vm.Left.MarkNames(names);
        Assert.True(ViewModels.MainWindowViewModel.MusicTagsAvailable(vm.Left));
        MusicTagsWindow? window = null;
        MainWindow.MusicTagsOpened = w => window = w;
        await vm.ExecuteAsync("nc_EditMusicTags");
        Assert.NotNull(window);
        await window.Loading;
        return (vm, window);
    }

    [AvaloniaFact]
    public async Task Fields_that_differ_say_so_and_stay_unless_typed_into()
    {
        File.WriteAllBytes(_fx.L("01 - Queen - Innuendo.mp3"), TestSongs.Mp3("Innuendo", "Queen", "Innuendo", "1"));
        File.WriteAllBytes(_fx.L("02 - Queen - Headlong.mp3"), TestSongs.Mp3("Headlong", "Queen", "Innuendo", "2"));
        var (_, window) = await OpenAsync("01 - Queen - Innuendo.mp3", "02 - Queen - Headlong.mp3");
        window.Select(0, 1);
        Assert.Equal("Queen", window.FieldText(MusicTagField.Artist));
        Assert.Equal(string.Empty, window.FieldText(MusicTagField.Title));
        Assert.Equal("Mixed — leave empty to keep", window.FieldPlaceholder(MusicTagField.Title));

        window.SetField(MusicTagField.Album, "Innuendo (Remastered)");
        window.SetField(MusicTagField.Title, "x");
        window.SetField(MusicTagField.Title, string.Empty); // typed into and emptied again: unchanged
        Assert.Equal("Innuendo", window.RowText(0).Title);
        Assert.Equal("Headlong", window.RowText(1).Title);
        Assert.Equal("Innuendo (Remastered)", window.RowText(1).Album);
        Assert.True(window.HasChanges);
        Assert.True(window.FieldChanged(MusicTagField.Album));
        Assert.False(window.FieldChanged(MusicTagField.Title));
        Assert.Equal("Unsaved changes in 2 songs", window.StatusText);
    }

    [AvaloniaFact]
    public async Task Swap_album_artist_genre_chips_and_revert()
    {
        File.WriteAllBytes(_fx.L("a.mp3"), TestSongs.Mp3("Queen", "Innuendo", "Innuendo", "1"));
        File.WriteAllBytes(_fx.L("b.mp3"), TestSongs.Mp3("Headlong", "Queen", "Innuendo", "2"));
        var (_, window) = await OpenAsync("a.mp3", "b.mp3");
        window.Select(0);
        window.SwapTitleAndArtist();
        Assert.Equal(("Innuendo", "Queen"), (window.RowText(0).Title, window.RowText(0).Artist));
        Assert.True(window.FieldChanged(MusicTagField.Title));

        window.Select(0, 1);
        window.UseArtistAsAlbumArtist();
        Assert.Equal("Queen", window.FieldText(MusicTagField.AlbumArtist));
        Assert.Contains("Rock", window.GenreChips);
        window.SetGenre("Rock");
        Assert.Equal("Rock", window.FieldText(MusicTagField.Genre));

        window.NumberTracks();
        Assert.Equal("2 tracks were numbered.", window.ToastText);
        window.SetField(MusicTagField.Year, "19a1");
        Assert.Equal("191", window.FieldText(MusicTagField.Year));

        window.Revert();
        Assert.False(window.HasChanges);
        Assert.Equal(("Queen", "Innuendo"), (window.RowText(0).Title, window.RowText(0).Artist));
        Assert.Equal(string.Empty, window.FieldText(MusicTagField.Genre));
        Assert.Equal("The changes were reverted.", window.ToastText);
    }

    [AvaloniaFact]
    public async Task Fill_from_the_name_shows_a_preview_and_saving_is_undone()
    {
        File.WriteAllBytes(_fx.L("03 - The_Beatles - Let It Be.mp3"), TestSongs.Mp3());
        File.WriteAllBytes(_fx.L("live take.flac"), TestSongs.Flac(("TITLE", "Old")));
        var (vm, window) = await OpenAsync("03 - The_Beatles - Let It Be.mp3", "live take.flac");
        window.Select(0, 1);
        window.ShowFillFromName();
        window.SetPattern("[Track] - [Artist] - [Title]");
        var preview = window.FillPreview;
        Assert.Equal(2, preview.Count);
        Assert.Contains(preview, l => l.StartsWith("03 - The_Beatles", StringComparison.Ordinal) && l.Contains("The Beatles", StringComparison.Ordinal));
        Assert.Contains(preview, l => l.StartsWith("live take.flac", StringComparison.Ordinal) && l.Contains("does not match", StringComparison.Ordinal));
        window.ApplyFillFromName();
        Assert.Equal(("Let It Be", "The Beatles", string.Empty, "3"), window.RowText(0));
        Assert.Equal("Old", window.RowText(1).Title);

        await window.SaveAsync();
        Assert.False(window.HasChanges);
        var tags = MusicTagWriter.Read(_fx.L("03 - The_Beatles - Let It Be.mp3"));
        Assert.Equal("Let It Be", tags.Title);
        Assert.Equal(3u, tags.Track);

        await UiFixture.WaitUntilAsync(() => vm.Undo.Count > 0);
        Assert.Contains(vm.Undo.Next!.Files, f => f.EndsWith("Let It Be.mp3", StringComparison.Ordinal));
        await vm.ExecuteAsync("nc_Undo");
        tags = MusicTagWriter.Read(_fx.L("03 - The_Beatles - Let It Be.mp3"));
        Assert.Equal(string.Empty, tags.Title);
        Assert.Equal(0u, tags.Track);
    }

    [AvaloniaFact]
    public async Task The_cover_is_set_saved_as_a_file_and_the_tracks_numbered()
    {
        File.WriteAllBytes(_fx.L("a.mp3"), TestSongs.Mp3("a"));
        File.WriteAllBytes(_fx.L("b.mp3"), TestSongs.Mp3("b"));
        var picture = Path.Combine(_fx.Root, "cover.png");
        File.WriteAllBytes(picture, TestSongs.Png());
        var (_, window) = await OpenAsync("a.mp3", "b.mp3");
        window.Select(0, 1);
        window.NumberTracks();
        Assert.Equal("1", window.RowText(0).Track);
        Assert.Equal("2", window.RowText(1).Track);
        MusicTagsWindow.PickPictureOverride = () => Task.FromResult<string?>(picture);
        await window.SetCoverFromFileAsync();
        await window.SaveAsync();
        var tags = MusicTagWriter.Read(_fx.L("b.mp3"));
        Assert.Equal(2u, tags.Track);
        Assert.Equal(2u, tags.TrackCount);
        Assert.Equal(TestSongs.Png(), tags.Cover?.Data);

        var saved = Path.Combine(_fx.Root, "out.png");
        MusicTagsWindow.PickSavePathOverride = _ => Task.FromResult<string?>(saved);
        window.Select(1);
        await window.SaveCoverAsAsync();
        Assert.Equal(TestSongs.Png(), File.ReadAllBytes(saved));
    }
}
