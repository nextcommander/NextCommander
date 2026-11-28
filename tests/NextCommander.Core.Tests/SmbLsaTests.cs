using NextCommander.Vfs.Remote;
using SMBLibrary;

namespace NextCommander.Core.Tests;

/// <summary>
/// The LSA calls that name a server's own accounts (user's request, 28 November 2026). The expected bytes were made by
/// impacket (MS-LSAT / MS-LSAD) for the same calls; its pointer referent ids and padding bytes differ by nature and are
/// left out of the comparison.
/// </summary>
public sealed class SmbLsaTests : IDisposable
{
    public SmbLsaTests() => SmbAcl.UseComputerLookup = false;

    public void Dispose() => SmbAcl.UseComputerLookup = true;

    private static readonly byte[] Handle = [.. Enumerable.Range(1, 20).Select(i => (byte)i)];

    private const string OpenRequest = "0000000000000000000000000000000000000000000000000000000000080002";
    private const string OpenResponse = "0102030405060708090a0b0c0d0e0f101112131400000000";
    private const string SidsRequest = "0102030405060708090a0b0c0d0e0f10111213140200000069a2000002000000141900003bbc000005000000010500000000000515000000010000000200000003000000e90300000100000001010000000000010000000000000000000000000100bfbf00000000";
    private const string SidsResponse = "00ec000001000000753b000020000000010000000600060009170000ea3800000300000000000000030000004e0041005300eeee04000000010400000000000515000000010000000200000003000000020000009a980000020000000100abab0a000a005bc40000000000000500abab100010005bb30000ffffffff05000000000000000500000061006c00690063006500abab080000000000000008000000450076006500720079006f006e0065000200000000000000";
    private const string NamesRequest = "0102030405060708090a0b0c0d0e0f10111213140100000001000000120012001ee800000900000000000000090000004e00410053005c0061006c00690063006500abab00000000000000000100bfbf00000000";
    private const string NamesResponse = "3dd300000100000001da0000200000000100000006000600599500006f7900000300000000000000030000004e0041005300eeee040000000104000000000005150000000100000002000000030000000100000018ce0000010000000100bfbfe9030000000000000100000000000000";

    private static byte[] Hex(string text) => Convert.FromHexString(text);

    /// <summary>Byte for byte, apart from the given ranges (referent ids, padding).</summary>
    private static void SameApart(string expected, byte[] actual, params (int From, int Length)[] ignored)
    {
        var want = Hex(expected);
        Assert.Equal(want.Length, actual.Length);
        for (var i = 0; i < want.Length; i++)
        {
            if (!ignored.Any(r => i >= r.From && i < r.From + r.Length))
            {
                Assert.True(want[i] == actual[i], $"byte {i}: expected {want[i]:x2}, got {actual[i]:x2}");
            }
        }
    }

    [Fact]
    public void Open_and_close_are_encoded_as_impacket_does()
    {
        // ObjectAttributes.Length: impacket leaves it 0, Windows' own client sends 24, the server ignores it (MS-LSAD 2.2.9)
        SameApart(OpenRequest, LsaMessages.OpenPolicy2(), (4, 4));
        Assert.Equal(24, BitConverter.ToInt32(LsaMessages.OpenPolicy2(), 4));
        Assert.Equal(Handle, LsaMessages.ReadPolicyHandle(Hex(OpenResponse)));
        Assert.Equal(Handle, LsaMessages.Close(Handle));
        var refused = Hex(OpenResponse);
        refused[20] = 0x22; // STATUS_ACCESS_DENIED (0xC0000022)
        refused[23] = 0xC0;
        Assert.Throws<IOException>(() => LsaMessages.ReadPolicyHandle(refused));
    }

    [Fact]
    public void A_lookup_of_sids_is_encoded_as_impacket_does_and_its_answer_read()
    {
        var request = LsaMessages.LookupSids(Handle, [SmbAcl.Parse("S-1-5-21-1-2-3-1001")!, SmbAcl.Parse("S-1-1-0")!]);
        var length = Hex(SidsRequest).Length;
        SameApart(SidsRequest, request, (24, 4), (32, 8), (length - 6, 2)); // the array's and the SIDs' referents, the padding after the level

        var names = LsaMessages.ReadNames(Hex(SidsResponse));
        Assert.Equal([@"NAS\alice", "Everyone"], names);
    }

    [Fact]
    public void A_lookup_of_names_is_encoded_as_impacket_does_and_its_answer_read()
    {
        var request = LsaMessages.LookupNames(Handle, [@"NAS\alice"]);
        SameApart(NamesRequest, request, (32, 4), (66, 2), (78, 2)); // the string's referent, the padding after it and after the level

        var sid = Assert.Single(LsaMessages.ReadSids(Hex(NamesResponse)));
        Assert.Equal("S-1-5-21-1-2-3-1001", SmbAcl.Text(sid!)); // the domain's SID and the RID
    }

    [Fact]
    public void Names_not_mapped_are_null_and_a_refusal_is_an_error()
    {
        var none = Hex(SidsResponse);
        none[^4] = 0x73; // STATUS_NONE_MAPPED (0xC0000073)
        none[^1] = 0xC0;
        Assert.Equal(2, LsaMessages.ReadNames(none).Count);
        var denied = Hex(SidsResponse);
        denied[^4] = 0x22;
        denied[^1] = 0xC0;
        Assert.Throws<IOException>(() => LsaMessages.ReadNames(denied));
    }

    /// <summary>
    /// Against a real server: FM_TEST_SMB_LSA = "host" (anonymous) or "host|user|password" (a domain user as
    /// "DOMAIN\user"). Asks the server's LSA for the names of Administrators, SYSTEM and Everyone, and for the SID of
    /// BUILTIN\Users. A server that gives no LSA (or not to this login) is said, not failed.
    /// </summary>
    [Fact]
    public void A_real_servers_lsa_names_accounts()
    {
        if (Environment.GetEnvironmentVariable("FM_TEST_SMB_LSA") is not { Length: > 0 } target)
        {
            return;
        }
        var parts = target.Split('|');
        var user = parts.Length > 1 ? parts[1] : string.Empty;
        var domain = user.Contains('\\', StringComparison.Ordinal) ? user[..user.IndexOf('\\', StringComparison.Ordinal)] : string.Empty;
        var client = new SMBLibrary.Client.SMB2Client();
        Assert.True(client.Connect(parts[0], SMBLibrary.SMBTransportType.DirectTCPTransport), "no SMB server at " + parts[0]);
        try
        {
            var login = client.Login(domain, user[(user.IndexOf('\\', StringComparison.Ordinal) + 1)..], parts.Length > 2 ? parts[2] : string.Empty);
            if (login != NTStatus.STATUS_SUCCESS && user.Length == 0)
            {
                Assert.Skip("The server refuses anonymous logins (Windows does by default): give \"host|DOMAIN\\user|password\".");
            }
            Assert.True(login == NTStatus.STATUS_SUCCESS, "login: " + login);
            var ipc = client.TreeConnect("IPC$", out var status);
            Assert.True(status == NTStatus.STATUS_SUCCESS, "IPC$: " + status);
            using var lsa = SmbLsa.Open(ipc);
            if (lsa is null)
            {
                Assert.Skip("The server gives no LSA to this login (anonymous lookups are off by default on Windows).");
            }
            var names = lsa.Names([SmbAcl.Parse("S-1-5-32-544")!, SmbAcl.Parse("S-1-5-18")!, SmbAcl.Parse("S-1-1-0")!]);
            Assert.Equal(3, names.Count);
            Assert.EndsWith(@"\Administrators", names["S-1-5-32-544"], StringComparison.OrdinalIgnoreCase);
            Assert.Equal("S-1-5-32-545", SmbAcl.Text(lsa.Sid(@"BUILTIN\Users")!));
            Assert.Null(lsa.Sid("no-such-account-" + Guid.NewGuid().ToString("N")[..8]));
        }
        finally
        {
            client.Disconnect();
        }
    }

    [Fact]
    public void The_servers_names_name_the_rules_and_find_typed_users()
    {
        const string Alice = "S-1-5-21-1-2-3-1001";
        var dacl = new ACL();
        var ace = new AccessAllowedACE { Mask = (AccessMask)0x1200A9, Sid = SmbAcl.Parse(Alice)! };
        dacl.Add(ace);
        var descriptor = new SecurityDescriptor { Control = SecurityDescriptorControl.SelfRelative | SecurityDescriptorControl.DaclPresent, OwnerSid = SmbAcl.Parse(Alice), Dacl = dacl };
        Assert.Equal([Alice, Alice], SmbAcl.SidsOf(descriptor).Select(SmbAcl.Text));

        var serverNames = new Dictionary<string, string> { [Alice] = @"NAS\alice" };
        SID? Lookup(string name) => name.Equals(@"NAS\bob", StringComparison.OrdinalIgnoreCase) ? SmbAcl.Parse("S-1-5-21-1-2-3-1002") : null;
        var permissions = SmbAcl.Read(descriptor, isDirectory: false, serverNames, Lookup);
        Assert.Equal((@"NAS\alice", @"NAS\alice"), (permissions.Owner, permissions.Acl[0].Identity));
        Assert.True(permissions.KnowsIdentity!(@"NAS\bob"));
        Assert.False(permissions.KnowsIdentity(@"NAS\nobody"));

        // a rule removed by the server's name of its user, one added for a user the server found
        var change = new NextCommander.Core.Vfs.PermissionChange
        {
            RemoveRulesOf = [@"NAS\alice"],
            AddRules = [new NextCommander.Core.Vfs.AclEntry(@"NAS\bob", true, NextCommander.Core.Vfs.AclRights.Read)],
        };
        var write = SmbAcl.Change(descriptor, change, isDirectory: false, parentDacl: null, Lookup, serverNames)!;
        Assert.Equal("S-1-5-21-1-2-3-1002", SmbAcl.Text(((AccessAllowedACE)Assert.Single(write.Descriptor.Dacl)).Sid));
    }
}
