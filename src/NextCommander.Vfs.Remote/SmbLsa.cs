using System.Buffers.Binary;
using System.Text;
using SMBLibrary;
using SMBLibrary.Client;
using SMBLibrary.RPC;

namespace NextCommander.Vfs.Remote;

/// <summary>
/// The LSA calls of MS-LSAT / MS-LSAD that name SIDs and find the SIDs of names, NDR-encoded by hand (SMBLibrary has
/// no LSA client; user's request, 28 November 2026): LsarOpenPolicy2 (44), LsarLookupSids (15), LsarLookupNames (14),
/// LsarClose (0). Checked byte for byte against impacket's encoding of the same calls.
/// </summary>
public static class LsaMessages
{
    public const ushort OpClose = 0, OpLookupNames = 14, OpLookupSids = 15, OpOpenPolicy2 = 44;

    /// <summary>MAXIMUM_ALLOWED | POLICY_LOOKUP_NAMES.</summary>
    public const uint LookupAccess = 0x02000800;

    /// <summary>LsapLookupWksta: the server's own accounts, its domain and the domains it trusts.</summary>
    public const ushort LookupWksta = 1;

    private sealed class Writer
    {
        private readonly List<byte> _bytes = [];
        private uint _referent = 0x20000;

        public byte[] Bytes => [.. _bytes];

        public void Align(int n)
        {
            while (_bytes.Count % n != 0)
            {
                _bytes.Add(0);
            }
        }

        public void UInt16(ushort value)
        {
            Align(2);
            _bytes.Add((byte)value);
            _bytes.Add((byte)(value >> 8));
        }

        public void UInt32(uint value)
        {
            Align(4);
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
            _bytes.AddRange(buffer.ToArray());
        }

        public void Raw(byte[] data) => _bytes.AddRange(data);

        /// <summary>A unique pointer's referent id (not null).</summary>
        public void Pointer() => UInt32(_referent += 4);

        /// <summary>A SID as a conformant structure (the sub-authority count first).</summary>
        public void Sid(SID sid)
        {
            UInt32((uint)sid.SubAuthority.Count);
            _bytes.Add(sid.Revision);
            _bytes.Add((byte)sid.SubAuthority.Count);
            _bytes.AddRange(sid.IdentifierAuthority ?? new byte[6]);
            foreach (var sub in sid.SubAuthority)
            {
                UInt32(sub);
            }
        }

        /// <summary>The deferred buffer of an RPC_UNICODE_STRING: max, offset, actual, the characters (no NUL).</summary>
        public void StringBuffer(string text)
        {
            UInt32((uint)text.Length);
            UInt32(0);
            UInt32((uint)text.Length);
            _bytes.AddRange(Encoding.Unicode.GetBytes(text));
        }
    }

    private sealed class Reader(byte[] data)
    {
        private int _at;

        public void Align(int n) => _at = (_at + n - 1) / n * n;

        public ushort UInt16()
        {
            Align(2);
            var value = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(_at, 2));
            _at += 2;
            return value;
        }

        public uint UInt32()
        {
            Align(4);
            var value = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(_at, 4));
            _at += 4;
            return value;
        }

        public byte[] Raw(int count)
        {
            var value = data.AsSpan(_at, count).ToArray();
            _at += count;
            return value;
        }

        public SID Sid()
        {
            var count = UInt32();
            var sid = new SID { Revision = Raw(1)[0] };
            _ = Raw(1); // the count again
            sid.IdentifierAuthority = Raw(6);
            for (var i = 0; i < count; i++)
            {
                sid.SubAuthority.Add(UInt32());
            }
            return sid;
        }

        public string StringBuffer()
        {
            _ = UInt32(); // max
            var offset = UInt32();
            var actual = UInt32();
            var text = Encoding.Unicode.GetString(data, _at + (int)offset * 2, (int)actual * 2);
            _at += (int)(offset + actual) * 2;
            return text;
        }
    }

    /// <summary>LsarOpenPolicy2: no system name, empty object attributes.</summary>
    public static byte[] OpenPolicy2()
    {
        var w = new Writer();
        w.UInt32(0); // SystemName: null
        w.UInt32(24); // ObjectAttributes.Length; the pointers in it null, no attributes
        for (var i = 0; i < 5; i++)
        {
            w.UInt32(0);
        }
        w.UInt32(LookupAccess);
        return w.Bytes;
    }

    /// <summary>The policy handle of an LsarOpenPolicy2 answer (status checked).</summary>
    public static byte[] ReadPolicyHandle(byte[] answer)
    {
        Check(BinaryPrimitives.ReadUInt32LittleEndian(answer.AsSpan(20, 4)), allowSome: false);
        return answer[..20];
    }

    public static byte[] Close(byte[] handle) => handle;

    public static byte[] LookupSids(byte[] handle, IReadOnlyList<SID> sids)
    {
        var w = new Writer();
        w.Raw(handle);
        w.UInt32((uint)sids.Count);
        w.Pointer();
        w.UInt32((uint)sids.Count);
        foreach (var _ in sids)
        {
            w.Pointer();
        }
        foreach (var sid in sids)
        {
            w.Sid(sid);
        }
        w.UInt32(0); // TranslatedNames: no entries,
        w.UInt32(0); // no array
        w.UInt16(LookupWksta);
        w.UInt32(0); // MappedCount
        return w.Bytes;
    }

    public static byte[] LookupNames(byte[] handle, IReadOnlyList<string> names)
    {
        var w = new Writer();
        w.Raw(handle);
        w.UInt32((uint)names.Count);
        w.UInt32((uint)names.Count); // the conformant array of RPC_UNICODE_STRING
        foreach (var name in names)
        {
            w.UInt16((ushort)(name.Length * 2));
            w.UInt16((ushort)(name.Length * 2));
            w.Pointer();
        }
        foreach (var name in names)
        {
            w.StringBuffer(name);
        }
        w.UInt32(0); // TranslatedSids: no entries,
        w.UInt32(0); // no array
        w.UInt16(LookupWksta);
        w.UInt32(0); // MappedCount
        return w.Bytes;
    }

    /// <summary>A referenced domain: its name and SID.</summary>
    public sealed record Domain(string Name, SID? Sid);

    private static List<Domain> ReadDomains(Reader r)
    {
        var domains = new List<Domain>();
        if (r.UInt32() == 0)
        {
            return domains;
        }
        var count = r.UInt32();
        var array = r.UInt32();
        _ = r.UInt32(); // MaxEntries
        if (array == 0)
        {
            return domains;
        }
        _ = r.UInt32(); // conformance
        var items = new List<(uint Buffer, uint Sid)>();
        for (var i = 0; i < count; i++)
        {
            _ = r.UInt16();
            _ = r.UInt16();
            items.Add((r.UInt32(), r.UInt32()));
        }
        foreach (var (buffer, sid) in items)
        {
            var name = buffer != 0 ? r.StringBuffer() : string.Empty;
            domains.Add(new Domain(name, sid != 0 ? r.Sid() : null));
        }
        return domains;
    }

    /// <summary>The names of an LsarLookupSids answer, in the order asked ("DOMAIN\name", or the bare name without a domain); null: not mapped.</summary>
    public static List<string?> ReadNames(byte[] answer)
    {
        var r = new Reader(answer);
        var domains = ReadDomains(r);
        var count = r.UInt32();
        var array = r.UInt32();
        var names = new List<string?>();
        if (array != 0)
        {
            _ = r.UInt32();
            var items = new List<(ushort Use, uint Buffer, int Domain)>();
            for (var i = 0; i < count; i++)
            {
                var use = r.UInt16();
                _ = r.UInt16();
                _ = r.UInt16();
                var buffer = r.UInt32();
                items.Add((use, buffer, (int)r.UInt32()));
            }
            foreach (var (use, buffer, domain) in items)
            {
                var name = buffer != 0 ? r.StringBuffer() : string.Empty;
                names.Add(use is 8 or 7 || name.Length == 0 ? null // SidTypeUnknown / Invalid
                    : domain >= 0 && domain < domains.Count && domains[domain].Name.Length > 0 ? domains[domain].Name + "\\" + name // "Everyone" has no domain name: bare
                    : name);
            }
        }
        _ = r.UInt32(); // MappedCount
        Check(r.UInt32(), allowSome: true);
        return names;
    }

    /// <summary>The SIDs of an LsarLookupNames answer, in the order asked; null: not mapped.</summary>
    public static List<SID?> ReadSids(byte[] answer)
    {
        var r = new Reader(answer);
        var domains = ReadDomains(r);
        var count = r.UInt32();
        var array = r.UInt32();
        var sids = new List<SID?>();
        if (array != 0)
        {
            _ = r.UInt32();
            for (var i = 0; i < count; i++)
            {
                var use = r.UInt16();
                _ = r.UInt16();
                var rid = r.UInt32();
                var domain = (int)r.UInt32();
                if (use is 8 or 7 || domain < 0 || domain >= domains.Count || domains[domain].Sid is not { } parent)
                {
                    sids.Add(null);
                    continue;
                }
                var sid = new SID { Revision = parent.Revision, IdentifierAuthority = parent.IdentifierAuthority };
                sid.SubAuthority.AddRange(parent.SubAuthority);
                if (use != 3) // a domain itself has no RID of its own
                {
                    sid.SubAuthority.Add(rid);
                }
                sids.Add(sid);
            }
        }
        _ = r.UInt32();
        Check(r.UInt32(), allowSome: true);
        return sids;
    }

    /// <summary>STATUS_SUCCESS; STATUS_SOME_NOT_MAPPED and STATUS_NONE_MAPPED are answers too (the items say which).</summary>
    private static void Check(uint status, bool allowSome)
    {
        if (status == 0 || (allowSome && status is 0x00000107 or 0xC0000073))
        {
            return;
        }
        throw new IOException($"LSA: the server refused the lookup (0x{status:X8}).");
    }
}

/// <summary>
/// An LSA session on a server's \PIPE\lsarpc (over its IPC$ share): names of SIDs and SIDs of names, with the server's
/// own accounts. Not thread-safe: one per SMB session at a time.
/// </summary>
public sealed class SmbLsa : IDisposable
{
    private static readonly Guid s_lsarpc = new("12345778-1234-abcd-ef00-0123456789ab");
    private readonly ISMBFileStore _ipc;
    private readonly object _pipe;
    private readonly int _fragment;
    private readonly byte[] _policy;

    private SmbLsa(ISMBFileStore ipc, object pipe, int fragment)
    {
        _ipc = ipc;
        _pipe = pipe;
        _fragment = fragment;
        _policy = LsaMessages.ReadPolicyHandle(Call(LsaMessages.OpOpenPolicy2, LsaMessages.OpenPolicy2()));
    }

    /// <summary>Opens the server's LSA policy; null when the server has none to offer (no pipe, access denied).</summary>
    public static SmbLsa? Open(ISMBFileStore ipc)
    {
        if (NamedPipeHelper.BindPipe(ipc, "lsarpc", s_lsarpc, 0, out var pipe, out var fragment) != NTStatus.STATUS_SUCCESS)
        {
            return null;
        }
        try
        {
            return new SmbLsa(ipc, pipe, fragment);
        }
        catch (IOException)
        {
            ipc.CloseFile(pipe);
            return null;
        }
    }

    /// <summary>Names of SIDs ("S-1-5-21-..." → "SERVER\name"); SIDs it cannot name are left out.</summary>
    public Dictionary<string, string> Names(IEnumerable<SID> sids)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var batch in sids.DistinctBy(SmbAcl.Text).Chunk(40))
        {
            var names = LsaMessages.ReadNames(Call(LsaMessages.OpLookupSids, LsaMessages.LookupSids(_policy, batch)));
            for (var i = 0; i < batch.Length && i < names.Count; i++)
            {
                if (names[i] is { } name)
                {
                    result[SmbAcl.Text(batch[i])] = name;
                }
            }
        }
        return result;
    }

    /// <summary>The SID of a user or group name ("SERVER\name", "name"); null when the server does not know it.</summary>
    public SID? Sid(string name) => LsaMessages.ReadSids(Call(LsaMessages.OpLookupNames, LsaMessages.LookupNames(_policy, [name]))).FirstOrDefault();

    /// <summary>One request and its whole answer (fragments read until the last one).</summary>
    private byte[] Call(ushort operation, byte[] data)
    {
        var request = new RequestPDU { Flags = PacketFlags.FirstFragment | PacketFlags.LastFragment, OpNum = operation, Data = data, AllocationHint = (uint)data.Length };
        request.DataRepresentation.CharacterFormat = CharacterFormat.ASCII;
        request.DataRepresentation.ByteOrder = ByteOrder.LittleEndian;
        request.DataRepresentation.FloatingPointRepresentation = FloatingPointRepresentation.IEEE;
        var status = _ipc.DeviceIOControl(_pipe, (uint)IoControlCode.FSCTL_PIPE_TRANSCEIVE, request.GetBytes(), out var output, _fragment);
        if (status is not NTStatus.STATUS_SUCCESS and not NTStatus.STATUS_BUFFER_OVERFLOW || output is null)
        {
            throw new IOException($"LSA: the pipe did not answer ({status}).");
        }
        var answer = new List<byte>();
        while (true)
        {
            switch (RPCPDU.GetPDU(output, 0))
            {
                case ResponsePDU response:
                    answer.AddRange(response.Data);
                    if (response.Flags.HasFlag(PacketFlags.LastFragment))
                    {
                        return [.. answer];
                    }
                    break;
                case FaultPDU fault:
                    throw new IOException($"LSA: the call failed ({fault.Status}).");
                default:
                    throw new IOException("LSA: an answer that is no RPC response.");
            }
            status = _ipc.ReadFile(out output, _pipe, 0, _fragment);
            if (status is not NTStatus.STATUS_SUCCESS and not NTStatus.STATUS_BUFFER_OVERFLOW || output is null)
            {
                throw new IOException($"LSA: the pipe did not answer ({status}).");
            }
        }
    }

    public void Dispose()
    {
        try
        {
            Call(LsaMessages.OpClose, LsaMessages.Close(_policy));
        }
        catch (IOException)
        {
        }
        _ipc.CloseFile(_pipe);
    }
}
