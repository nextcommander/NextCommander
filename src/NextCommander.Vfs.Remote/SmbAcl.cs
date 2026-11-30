using System.Collections.Concurrent;
using System.Globalization;
using NextCommander.Core.Vfs;
using SMBLibrary;

namespace NextCommander.Vfs.Remote;

/// <summary>
/// The access lists of SMB shares (user's request, 28 November 2026): a server's security descriptor (owner SID and
/// DACL) as <see cref="FilePermissions"/> and a <see cref="PermissionChange"/> back into one. A server gives SIDs only:
/// well-known ones get their names, others the name this Windows computer gives them (an account of its domain), the
/// rest stay as "S-1-5-21-...". A rule's user is found the same ways, or typed as a SID.
/// </summary>
public static class SmbAcl
{
    private static readonly (string Sid, string Name)[] s_wellKnown =
    [
        ("S-1-1-0", "Everyone"),
        ("S-1-3-0", "CREATOR OWNER"),
        ("S-1-3-1", "CREATOR GROUP"),
        ("S-1-5-2", @"NT AUTHORITY\NETWORK"),
        ("S-1-5-4", @"NT AUTHORITY\INTERACTIVE"),
        ("S-1-5-11", @"NT AUTHORITY\Authenticated Users"),
        ("S-1-5-18", @"NT AUTHORITY\SYSTEM"),
        ("S-1-5-32-544", @"BUILTIN\Administrators"),
        ("S-1-5-32-545", @"BUILTIN\Users"),
        ("S-1-5-32-546", @"BUILTIN\Guests"),
        ("S-1-5-32-547", @"BUILTIN\Power Users"),
        ("S-1-5-32-551", @"BUILTIN\Backup Operators"),
    ];

    private static readonly ConcurrentDictionary<string, string?> s_names = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, string?> s_sids = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Tests: the computer's own lookups are left out (null: Windows' when on Windows).</summary>
    public static bool UseComputerLookup { get; set; } = true;

    // ---------------------------------------------------------------- SIDs

    /// <summary>"S-1-5-21-..." of a SID.</summary>
    public static string Text(SID sid)
    {
        var authority = (sid.IdentifierAuthority ?? []).Aggregate(0L, (value, b) => (value << 8) | b);
        return "S-" + sid.Revision.ToString(CultureInfo.InvariantCulture) + "-" + authority.ToString(CultureInfo.InvariantCulture)
            + string.Concat(sid.SubAuthority.Select(s => "-" + s.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>A SID from "S-1-5-21-..."; null when the text is not one.</summary>
    public static SID? Parse(string text)
    {
        var parts = text.Trim().Split('-');
        if (parts.Length < 3 || !parts[0].Equals("S", StringComparison.OrdinalIgnoreCase)
            || !byte.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var revision)
            || !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var authority) || authority > 0xFFFFFFFFFFFF)
        {
            return null;
        }
        var sid = new SID { Revision = revision, IdentifierAuthority = new byte[6] };
        for (var i = 5; i >= 0; i--, authority >>= 8)
        {
            sid.IdentifierAuthority[i] = (byte)(authority & 0xFF);
        }
        foreach (var part in parts.Skip(3))
        {
            if (!uint.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var sub))
            {
                return null;
            }
            sid.SubAuthority.Add(sub);
        }
        return sid.SubAuthority.Count is > 0 and <= 15 ? sid : null;
    }

    /// <summary>
    /// The name shown for a SID: a well-known one, the server's own name for it (<paramref name="server"/>, from its
    /// LSA), the computer's name for it, else the SID itself.
    /// </summary>
    public static string NameOf(SID sid, IReadOnlyDictionary<string, string>? server = null)
    {
        var text = Text(sid);
        return s_wellKnown.FirstOrDefault(w => w.Sid == text).Name ?? server?.GetValueOrDefault(text) ?? ComputerName(text) ?? text;
    }

    /// <summary>
    /// The SID of a user or group as typed: a SID, a well-known name (with or without its domain), the server's lookup
    /// (<paramref name="server"/>, its LSA), the computer's lookup; null: not known.
    /// </summary>
    public static SID? Resolve(string identity, Func<string, SID?>? server = null)
    {
        var name = identity.Trim();
        if (name.StartsWith("S-", StringComparison.OrdinalIgnoreCase) && Parse(name) is { } sid)
        {
            return sid;
        }
        var known = s_wellKnown.FirstOrDefault(w => w.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
            || w.Name[(w.Name.IndexOf('\\') + 1)..].Equals(name, StringComparison.OrdinalIgnoreCase));
        if (known.Sid is not null)
        {
            return Parse(known.Sid);
        }
        if (server?.Invoke(name) is { } fromServer)
        {
            return fromServer;
        }
        return ComputerSid(name) is { } found ? Parse(found) : null;
    }

    private static string? ComputerName(string sid)
    {
        if (!UseComputerLookup || !OperatingSystem.IsWindows())
        {
            return null;
        }
        return s_names.GetOrAdd(sid, WindowsName);
    }

    private static string? ComputerSid(string name)
    {
        if (!UseComputerLookup || !OperatingSystem.IsWindows())
        {
            return null;
        }
        return s_sids.GetOrAdd(name, WindowsSid);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? WindowsName(string sid)
    {
        try
        {
            return new System.Security.Principal.SecurityIdentifier(sid).Translate(typeof(System.Security.Principal.NTAccount)).Value;
        }
        catch (Exception ex) when (ex is System.Security.Principal.IdentityNotMappedException or SystemException)
        {
            return null; // an account of the server itself, or a domain that does not answer
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? WindowsSid(string name)
    {
        try
        {
            return new System.Security.Principal.NTAccount(name).Translate(typeof(System.Security.Principal.SecurityIdentifier)).Value;
        }
        catch (Exception ex) when (ex is System.Security.Principal.IdentityNotMappedException or SystemException)
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- reading

    /// <summary>
    /// The permissions of a security descriptor (allow / deny rules; other kinds are kept but not shown), named with the
    /// server's names of its SIDs and checking typed users with its lookup when they are given.
    /// </summary>
    public static FilePermissions Read(SecurityDescriptor descriptor, bool isDirectory, IReadOnlyDictionary<string, string>? serverNames = null,
        Func<string, SID?>? serverLookup = null)
    {
        var rules = (descriptor.Dacl ?? []).Select(ace => EntryOf(ace, isDirectory, serverNames)).OfType<AclEntry>()
            .OrderBy(r => r.Inherited).ToList();
        return new FilePermissions
        {
            Kind = PermissionKind.Acl,
            Owner = descriptor.OwnerSid is { } owner ? NameOf(owner, serverNames) : null,
            Acl = rules,
            InheritanceProtected = descriptor.Control.HasFlag(SecurityDescriptorControl.DaclProtected),
            CanReplaceChildren = false,
            KnowsIdentity = name => Resolve(name, serverLookup) is not null,
        };
    }

    /// <summary>The SIDs of a descriptor (owner and rules), to have them named in one go.</summary>
    public static IEnumerable<SID> SidsOf(SecurityDescriptor descriptor) =>
        new[] { descriptor.OwnerSid }.Concat((descriptor.Dacl ?? []).Select(SidOf)).OfType<SID>();

    private static AclEntry? EntryOf(ACE ace, bool isDirectory, IReadOnlyDictionary<string, string>? serverNames)
    {
        (bool Allow, AccessMask Mask, SID Sid)? rule = ace switch
        {
            AccessAllowedACE a => (true, a.Mask, a.Sid),
            AccessDeniedACE d => (false, d.Mask, d.Sid),
            _ => null,
        };
        if (rule is not { } r)
        {
            return null;
        }
        var flags = ace.Header.AceFlags;
        var subfolders = flags.HasFlag(AceFlags.CONTAINER_INHERIT_ACE);
        var files = flags.HasFlag(AceFlags.OBJECT_INHERIT_ACE);
        var mask = AclMask.Normalize((uint)r.Mask);
        return new AclEntry(NameOf(r.Sid, serverNames), r.Allow, AclMask.NameOf(mask), flags.HasFlag(AceFlags.INHERITED_ACE), ToContents: subfolders || files)
        {
            Mask = mask,
            Applies = isDirectory ? AclMask.AppliesOf(!flags.HasFlag(AceFlags.INHERIT_ONLY_ACE), subfolders, files) : AclApplies.ThisFolderOnly,
        };
    }

    // ---------------------------------------------------------------- changing

    /// <summary>What to write for a change: the descriptor and which of its parts.</summary>
    public sealed record Write(SecurityDescriptor Descriptor, SecurityInformation Parts);

    /// <summary>
    /// The descriptor after a change. The explicit rules change (replaced, removed by user, added); the inherited ones
    /// stay, go when inheritance is turned off, or are made again from <paramref name="parentDacl"/> (the rules of the
    /// folder above it gives on) when it is turned on. Null: nothing to write.
    /// </summary>
    public static Write? Change(SecurityDescriptor current, PermissionChange change, bool isDirectory, ACL? parentDacl,
        Func<string, SID?>? serverLookup = null, IReadOnlyDictionary<string, string>? serverNames = null)
    {
        if (change.ResetToInherited || change.ReplaceChildren)
        {
            throw new NotSupportedException("On SMB shares what is inside a folder cannot be reset to inherit from it.");
        }
        var aclChanged = change.ReplaceRules is not null || change.RemoveRulesOf.Count > 0 || change.AddRules.Count > 0 || change.Inherit is not null;
        if (!aclChanged && change.Owner is null)
        {
            return null;
        }
        var descriptor = new SecurityDescriptor { Control = SecurityDescriptorControl.SelfRelative };
        var parts = (SecurityInformation)0;
        if (change.Owner is { Length: > 0 } owner)
        {
            descriptor.OwnerSid = Resolve(owner, serverLookup) ?? throw Unknown(owner);
            parts |= SecurityInformation.OWNER_SECURITY_INFORMATION;
        }
        if (!aclChanged)
        {
            return new Write(descriptor, parts);
        }

        var all = current.Dacl ?? [];
        var inherited = all.Where(a => a.Header.AceFlags.HasFlag(AceFlags.INHERITED_ACE)).ToList();
        var own = all.Where(a => !a.Header.AceFlags.HasFlag(AceFlags.INHERITED_ACE)).ToList();
        if (change.ReplaceRules is not null)
        {
            own = [.. own.Where(a => a is not AccessAllowedACE and not AccessDeniedACE)]; // other kinds of rules are kept
        }
        foreach (var identity in change.RemoveRulesOf)
        {
            var sid = Resolve(identity, serverLookup) is { } found ? Text(found) : null;
            own.RemoveAll(a => SidOf(a) is { } s && (Text(s) == sid || NameOf(s, serverNames).Equals(identity.Trim(), StringComparison.OrdinalIgnoreCase)));
        }
        foreach (var rule in (change.ReplaceRules ?? []).Concat(change.AddRules))
        {
            own.Add(AceOf(rule, Resolve(rule.Identity, serverLookup) ?? throw Unknown(rule.Identity), isDirectory));
        }
        var isProtected = current.Control.HasFlag(SecurityDescriptorControl.DaclProtected);
        if (change.Inherit == false)
        {
            isProtected = true;
            inherited.Clear(); // the window gives the ones to keep as explicit rules
        }
        else if (change.Inherit == true && isProtected)
        {
            isProtected = false;
            if (parentDacl is not null)
            {
                inherited = Inheritable(parentDacl, isDirectory);
            }
        }

        // the usual order: explicit deny, explicit allow (other explicit kinds after them), then the inherited ones as they came
        var dacl = new ACL();
        dacl.AddRange(own.OfType<AccessDeniedACE>());
        dacl.AddRange(own.OfType<AccessAllowedACE>());
        dacl.AddRange(own.Where(a => a is not AccessAllowedACE and not AccessDeniedACE));
        dacl.AddRange(inherited);
        descriptor.Dacl = dacl;
        descriptor.Control |= SecurityDescriptorControl.DaclPresent | SecurityDescriptorControl.DaclAutoInherited
            | (isProtected ? SecurityDescriptorControl.DaclProtected : 0);
        return new Write(descriptor, parts | SecurityInformation.DACL_SECURITY_INFORMATION);
    }

    private static InvalidOperationException Unknown(string identity) =>
        new($"No user or group named “{identity.Trim()}” is known here: type its SID (S-1-5-21-...), which the server's own tools show.");

    private static SID? SidOf(ACE ace) => ace switch
    {
        AccessAllowedACE a => a.Sid,
        AccessDeniedACE d => d.Sid,
        _ => null,
    };

    /// <summary>An explicit rule as an ACE (inheritance flags from where it applies; files apply to themselves only).</summary>
    public static ACE AceOf(AclEntry rule, SID sid, bool isDirectory)
    {
        var (self, subfolders, files) = AclMask.Reach(isDirectory ? rule.EffectiveApplies : AclApplies.ThisFolderOnly);
        var flags = (subfolders ? AceFlags.CONTAINER_INHERIT_ACE : 0) | (files ? AceFlags.OBJECT_INHERIT_ACE : 0);
        if (!self && flags != 0)
        {
            flags |= AceFlags.INHERIT_ONLY_ACE;
        }
        var mask = (AccessMask)(uint)(rule.EffectiveMask | AclMask.Synchronize);
        ACE ace = rule.Allow ? new AccessAllowedACE { Mask = mask, Sid = sid } : new AccessDeniedACE { Mask = mask, Sid = sid };
        ace.Header.AceFlags = flags;
        return ace;
    }

    /// <summary>The rules a folder's list gives on to a file or a folder inside it (marked inherited).</summary>
    public static List<ACE> Inheritable(ACL parent, bool isDirectory)
    {
        var result = new List<ACE>();
        foreach (var ace in parent)
        {
            var flags = ace.Header.AceFlags;
            var toFolders = flags.HasFlag(AceFlags.CONTAINER_INHERIT_ACE);
            var toFiles = flags.HasFlag(AceFlags.OBJECT_INHERIT_ACE);
            var once = flags.HasFlag(AceFlags.NO_PROPAGATE_INHERIT_ACE);
            AceFlags given;
            if (!isDirectory)
            {
                if (!toFiles)
                {
                    continue;
                }
                given = AceFlags.INHERITED_ACE;
            }
            else if (toFolders)
            {
                given = AceFlags.INHERITED_ACE | (once ? 0 : flags & (AceFlags.CONTAINER_INHERIT_ACE | AceFlags.OBJECT_INHERIT_ACE));
            }
            else if (toFiles && !once)
            {
                given = AceFlags.INHERITED_ACE | AceFlags.OBJECT_INHERIT_ACE | AceFlags.INHERIT_ONLY_ACE; // for the files further in
            }
            else
            {
                continue;
            }
            ACE? copy = ace switch
            {
                AccessAllowedACE a => new AccessAllowedACE { Mask = a.Mask, Sid = a.Sid },
                AccessDeniedACE d => new AccessDeniedACE { Mask = d.Mask, Sid = d.Sid },
                _ => null,
            };
            if (copy is not null)
            {
                copy.Header.AceFlags = given;
                result.Add(copy);
            }
        }
        return result;
    }
}
