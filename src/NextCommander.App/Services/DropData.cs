using System.Reflection;
using Avalonia.Input;

namespace NextCommander.App.Services;

/// <summary>
/// The operating system's own data object behind a drop (Windows: the OLE IDataObject), for what Avalonia does not
/// read itself: files without a path as Outlook drags its attachments and messages (user's report, 2 December 2026).
/// Avalonia keeps it in a private field of its data transfer (`_oleDataObject`, a MicroCom proxy with `NativePointer`);
/// it is found by reflection, and 0 when that changes (the drop then goes on as Avalonia reads it).
/// </summary>
internal static class DropData
{
    /// <summary>The native data object of a drop from another program, or 0.</summary>
    public static nint NativeDataObject(IDataTransfer? transfer)
    {
        if (!OperatingSystem.IsWindows() || transfer is null)
        {
            return 0;
        }
        try
        {
            return Find(transfer, depth: 0);
        }
        catch (Exception ex) when (ex is TargetInvocationException or MemberAccessException or InvalidOperationException)
        {
            Serilog.Log.Debug(ex, "The drop's data object could not be found");
            return 0;
        }
    }

    private static nint Find(object value, int depth)
    {
        if (depth > 3)
        {
            return 0;
        }
        for (var type = value.GetType(); type is not null && type != typeof(object); type = type.BaseType)
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                if (field.FieldType.IsValueType || field.FieldType == typeof(string) || field.GetValue(value) is not { } inner)
                {
                    continue;
                }
                if (field.Name.Contains("oleDataObject", StringComparison.OrdinalIgnoreCase)
                    && inner.GetType().GetProperty("NativePointer", BindingFlags.Instance | BindingFlags.Public)?.GetValue(inner) is nint pointer)
                {
                    return pointer;
                }
                if (inner is IDataTransfer && !ReferenceEquals(inner, value) && Find(inner, depth + 1) is var found && found != 0)
                {
                    return found;
                }
            }
        }
        return 0;
    }
}
