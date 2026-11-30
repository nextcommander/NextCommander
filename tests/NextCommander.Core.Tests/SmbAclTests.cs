using NextCommander.Core.Vfs;
using NextCommander.Vfs.Remote;
using SMBLibrary;

namespace NextCommander.Core.Tests;

/// <summary>The access lists of SMB shares (user's request, 28 November 2026): SIDs, reading, changing, inheriting.</summary>
public sealed class SmbAclTests : IDisposable
{
    public SmbAclTests() => SmbAcl.UseComputerLookup = false; // the same results on every machine

    public void Dispose() => SmbAcl.UseComputerLookup = true;

    private const string Member = "S-1-5-21-1004336348-1177238915-682003330-1001";

    private static SID Sid(string text) => SmbAcl.Parse(text)!;

    private static ACE Ace(bool allow, string sid, uint mask, AceFlags flags)
    {
        ACE ace = allow ? new AccessAllowedACE { Mask = (AccessMask)mask, Sid = Sid(sid) } : new AccessDeniedACE { Mask = (AccessMask)mask, Sid = Sid(sid) };
        ace.Header.AceFlags = flags;
        return ace;
    }

    /// <summary>Written to bytes and read back, as it goes to and comes from a server.</summary>
    private static SecurityDescriptor Wire(SecurityDescriptor descriptor) => new(descriptor.GetBytes(), 0);

    private static SecurityDescriptor Sample()
    {
        var dacl = new ACL
        {
            Ace(false, Member, (uint)AclMask.Write, 0),
            Ace(true, "S-1-5-32-545", (uint)AclMask.ReadAndExecute, AceFlags.CONTAINER_INHERIT_ACE | AceFlags.OBJECT_INHERIT_ACE),
            Ace(true, "S-1-1-0", (uint)AclMask.Read, AceFlags.INHERITED_ACE),
        };
        return Wire(new SecurityDescriptor
        {
            Control = SecurityDescriptorControl.SelfRelative | SecurityDescriptorControl.DaclPresent,
            OwnerSid = Sid("S-1-5-32-544"),
            Dacl = dacl,
        });
    }

    [Theory]
    [InlineData("S-1-1-0")]
    [InlineData("S-1-5-32-544")]
    [InlineData(Member)]
    public void Sids_go_to_text_and_back(string text) => Assert.Equal(text, SmbAcl.Text(Sid(text)));

    [Theory]
    [InlineData("")]
    [InlineData("S-1")]
    [InlineData("X-1-5-18")]
    [InlineData("S-1-5-x")]
    public void Texts_that_are_no_sids(string text) => Assert.Null(SmbAcl.Parse(text));

    [Fact]
    public void Well_known_users_are_named_and_found_by_name()
    {
        Assert.Equal(@"BUILTIN\Administrators", SmbAcl.NameOf(Sid("S-1-5-32-544")));
        Assert.Equal(Member, SmbAcl.NameOf(Sid(Member))); // a server's own account stays a SID
        Assert.Equal("S-1-5-32-545", SmbAcl.Text(SmbAcl.Resolve("users")!));
        Assert.Equal("S-1-5-32-545", SmbAcl.Text(SmbAcl.Resolve(@"BUILTIN\Users")!));
        Assert.Equal("S-1-1-0", SmbAcl.Text(SmbAcl.Resolve("Everyone")!));
        Assert.Equal(Member, SmbAcl.Text(SmbAcl.Resolve(" " + Member)!));
        Assert.Null(SmbAcl.Resolve("nobody-here"));
    }

    [Fact]
    public void A_descriptor_is_read_as_rules_with_the_owner()
    {
        var permissions = SmbAcl.Read(Sample(), isDirectory: true);
        Assert.Equal((PermissionKind.Acl, @"BUILTIN\Administrators", false, false), (permissions.Kind, permissions.Owner, permissions.InheritanceProtected, permissions.CanReplaceChildren));
        Assert.Collection(permissions.Acl,
            r => Assert.Equal((Member, false, AclRights.Write, false), (r.Identity, r.Allow, r.Rights, r.Inherited)),
            r =>
            {
                Assert.Equal((@"BUILTIN\Users", true, AclRights.ReadAndExecute, false), (r.Identity, r.Allow, r.Rights, r.Inherited));
                Assert.Equal(AclApplies.ThisFolderSubfoldersFiles, r.Applies);
            },
            r => Assert.Equal(("Everyone", true, true), (r.Identity, r.Allow, r.Inherited)));
        Assert.True(permissions.KnowsIdentity!("Everyone"));
        Assert.False(permissions.KnowsIdentity("nobody-here"));
    }

    [Fact]
    public void Rules_are_added_and_removed_deny_first_and_the_inherited_ones_kept()
    {
        var change = new PermissionChange
        {
            RemoveRulesOf = [Member],
            AddRules = [new AclEntry("Authenticated Users", false, AclRights.Modify) { Applies = AclApplies.SubfoldersAndFilesOnly }, new AclEntry(@"BUILTIN\Guests", true, AclRights.Read)],
        };
        var write = SmbAcl.Change(Sample(), change, isDirectory: true, parentDacl: null)!;
        Assert.Equal(SecurityInformation.DACL_SECURITY_INFORMATION, write.Parts);
        var dacl = Wire(write.Descriptor).Dacl;
        Assert.Equal(["S-1-5-11", "S-1-5-32-545", "S-1-5-32-546", "S-1-1-0"],
            dacl.Select(a => SmbAcl.Text(a is AccessAllowedACE x ? x.Sid : ((AccessDeniedACE)a).Sid)));
        Assert.IsType<AccessDeniedACE>(dacl[0]);
        Assert.Equal(AceFlags.CONTAINER_INHERIT_ACE | AceFlags.OBJECT_INHERIT_ACE | AceFlags.INHERIT_ONLY_ACE, dacl[0].Header.AceFlags);
        Assert.Equal(AceFlags.INHERITED_ACE, dacl[3].Header.AceFlags);
        Assert.Equal((uint)(AclMask.Modify | AclMask.Synchronize), (uint)((AccessDeniedACE)dacl[0]).Mask);
    }

    [Fact]
    public void Inheritance_off_drops_the_inherited_rules_and_on_takes_the_parents_again()
    {
        var off = SmbAcl.Change(Sample(), new PermissionChange { Inherit = false }, isDirectory: false, parentDacl: null)!;
        Assert.True(off.Descriptor.Control.HasFlag(SecurityDescriptorControl.DaclProtected));
        Assert.DoesNotContain(off.Descriptor.Dacl, a => a.Header.AceFlags.HasFlag(AceFlags.INHERITED_ACE));

        var parent = new ACL
        {
            Ace(true, "S-1-5-32-545", (uint)AclMask.Read, AceFlags.OBJECT_INHERIT_ACE | AceFlags.CONTAINER_INHERIT_ACE),
            Ace(true, "S-1-5-32-546", (uint)AclMask.Read, AceFlags.CONTAINER_INHERIT_ACE), // folders only
            Ace(true, "S-1-5-18", (uint)AclMask.FullControl, 0), // the parent's own
        };
        var on = SmbAcl.Change(Wire(off.Descriptor), new PermissionChange { Inherit = true }, isDirectory: false, parent)!;
        Assert.False(on.Descriptor.Control.HasFlag(SecurityDescriptorControl.DaclProtected));
        var inherited = on.Descriptor.Dacl.Where(a => a.Header.AceFlags.HasFlag(AceFlags.INHERITED_ACE)).ToList();
        Assert.Equal("S-1-5-32-545", SmbAcl.Text(((AccessAllowedACE)Assert.Single(inherited)).Sid)); // a file takes the rules for files

        var folder = SmbAcl.Inheritable(parent, isDirectory: true);
        Assert.Equal(2, folder.Count);
        Assert.All(folder, a => Assert.True(a.Header.AceFlags.HasFlag(AceFlags.INHERITED_ACE) && !a.Header.AceFlags.HasFlag(AceFlags.INHERIT_ONLY_ACE)));
    }

    [Fact]
    public void The_owner_changes_by_name_and_unknown_users_or_resets_are_refused()
    {
        var write = SmbAcl.Change(Sample(), new PermissionChange { Owner = "SYSTEM" }, isDirectory: true, parentDacl: null)!;
        Assert.Equal(SecurityInformation.OWNER_SECURITY_INFORMATION, write.Parts);
        Assert.Equal("S-1-5-18", SmbAcl.Text(Wire(write.Descriptor).OwnerSid));

        var unknown = Assert.Throws<InvalidOperationException>(() =>
            SmbAcl.Change(Sample(), new PermissionChange { AddRules = [new AclEntry("nobody-here", true, AclRights.Read)] }, true, null));
        Assert.Contains("S-1-5-21", unknown.Message, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => SmbAcl.Change(Sample(), new PermissionChange { ResetToInherited = true }, true, null));
        Assert.Null(SmbAcl.Change(Sample(), new PermissionChange(), true, null));
    }
}
