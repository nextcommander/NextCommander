using NextCommander.App.Services;

namespace NextCommander.App.Tests;

/// <summary>The sidebar's home row: the account's full name, only for the account's own home.</summary>
[Collection("Appearance")]
public sealed class MacUserTests : IDisposable
{
    public void Dispose() => MacUser.FullNameOverride = null;

    [Fact]
    public void The_home_row_shows_the_full_name_or_else_the_folder()
    {
        // user's request, 16 December 2026
        MacUser.FullNameOverride = () => "Alex Morgan";
        Assert.Equal("Alex Morgan", MacUser.NameOf("/Users/alex/"));

        MacUser.FullNameOverride = () => null; // no full name (and the screenshots)
        Assert.Equal("alex", MacUser.NameOf("/Users/alex"));

        MacUser.FullNameOverride = () => "  ";
        Assert.Equal("alex", MacUser.NameOf("/Users/alex"));
    }

    [Fact]
    public void A_home_that_is_not_the_accounts_keeps_its_folder_name()
    {
        // the screenshots set $HOME to a sample folder: never the machine's account name there
        Assert.Equal("alex", MacUser.NameOf("/Users/Shared/alex"));
        if (OperatingSystem.IsMacOS() && MacUser.Home is { } own && MacUser.FullName is { Length: > 0 } full)
        {
            Assert.Equal(full, MacUser.NameOf(own));
        }
    }
}
