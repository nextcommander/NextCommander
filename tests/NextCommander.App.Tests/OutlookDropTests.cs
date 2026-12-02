using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using NextCommander.Platform.Windows;

namespace NextCommander.App.Tests;

/// <summary>
/// A drop as Outlook makes it (user's report, 2 December 2026): FileGroupDescriptorW with the attachments' names and
/// one FileContents per attachment, as a stream or a memory block, read from a real COM data object.
/// </summary>
public sealed partial class OutlookDropTests
{
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterClipboardFormatW(string name);

    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalAlloc(uint flags, nuint bytes);

    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalLock(nint memory);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(nint memory);

    [DllImport("ole32.dll")]
    private static extern int CreateStreamOnHGlobal(nint memory, bool deleteOnRelease, out IStream stream);

    private static nint Global(byte[] bytes)
    {
        var memory = GlobalAlloc(0x0042, (nuint)bytes.Length); // movable, zeroed
        Marshal.Copy(bytes, 0, GlobalLock(memory), bytes.Length);
        GlobalUnlock(memory);
        return memory;
    }

    /// <summary>A data object holding attachments: names in a FileGroupDescriptorW, contents by index.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private sealed class MailDrop(IReadOnlyList<(string Name, byte[] Contents, bool AsStream)> files) : IDataObject
    {
        private readonly short _descriptor = (short)RegisterClipboardFormatW("FileGroupDescriptorW");
        private readonly short _contents = (short)RegisterClipboardFormatW("FileContents");

        public void GetData(ref FORMATETC format, out STGMEDIUM medium)
        {
            medium = default;
            if (format.cfFormat == _descriptor)
            {
                var block = new byte[4 + files.Count * 592];
                BitConverter.GetBytes(files.Count).CopyTo(block, 0);
                for (var i = 0; i < files.Count; i++)
                {
                    var entry = 4 + i * 592;
                    BitConverter.GetBytes(0x40u).CopyTo(block, entry); // FD_FILESIZE
                    BitConverter.GetBytes((uint)files[i].Contents.Length).CopyTo(block, entry + 68);
                    Encoding.Unicode.GetBytes(files[i].Name).CopyTo(block, entry + 72);
                }
                medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = Global(block) };
                return;
            }
            if (format.cfFormat == _contents && format.lindex >= 0 && format.lindex < files.Count)
            {
                var (_, contents, asStream) = files[format.lindex];
                if (asStream)
                {
                    Marshal.ThrowExceptionForHR(CreateStreamOnHGlobal(Global(contents), true, out var stream));
                    medium = new STGMEDIUM { tymed = TYMED.TYMED_ISTREAM, unionmember = Marshal.GetComInterfaceForObject(stream, typeof(IStream)) };
                }
                else
                {
                    // a bigger block than the file, as GlobalAlloc may give: the descriptor's size counts
                    medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = Global([.. contents, 0, 0, 0]) };
                }
                return;
            }
            Marshal.ThrowExceptionForHR(unchecked((int)0x80040064)); // DV_E_FORMATETC
        }

        public int QueryGetData(ref FORMATETC format) => format.cfFormat == _descriptor ? 0 : unchecked((int)0x80040064);

        public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => throw new NotImplementedException();

        public int GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut) => throw new NotImplementedException();

        public void SetData(ref FORMATETC formatIn, ref STGMEDIUM medium, bool release) => throw new NotImplementedException();

        public IEnumFORMATETC EnumFormatEtc(DATADIR direction) => throw new NotImplementedException();

        public int DAdvise(ref FORMATETC format, ADVF advf, IAdviseSink adviseSink, out int connection) => throw new NotImplementedException();

        public void DUnadvise(int connection) => throw new NotImplementedException();

        public int EnumDAdvise(out IEnumSTATDATA enumAdvise) => throw new NotImplementedException();
    }

    [Fact]
    public void Attachments_are_read_from_streams_and_memory_blocks()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        Read();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void Read()
    {
        var drop = new MailDrop(
        [
            ("Teklif.pdf", Encoding.ASCII.GetBytes("%PDF-1.7 teklif"), true),
            ("Fatura Aralık.xlsx", [1, 2, 3, 4], false),
            ("Teklif.pdf", [9], true),
        ]);
        var pointer = Marshal.GetComInterfaceForObject(drop, typeof(IDataObject));
        var folder = Path.Combine(Path.GetTempPath(), "nc-outlook-drop-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.True(VirtualFileDrop.HasVirtualFiles(pointer));
            var saved = VirtualFileDrop.Save(pointer, folder, Views.FilePanelView.SafeFileName);
            Assert.Equal(["Teklif.pdf", "Fatura Aralık.xlsx", "Teklif (2).pdf"], saved.Select(Path.GetFileName));
            Assert.Equal("%PDF-1.7 teklif", File.ReadAllText(saved[0]));
            Assert.Equal([1, 2, 3, 4], File.ReadAllBytes(saved[1]));
            Assert.Equal([9], File.ReadAllBytes(saved[2]));
            Assert.False(VirtualFileDrop.HasVirtualFiles(0));
        }
        finally
        {
            Marshal.Release(pointer);
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public void The_native_data_object_is_found_in_avalonias_drop()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        FindInAvalonia();
    }

    /// <summary>
    /// Avalonia's Windows drop wraps the OLE data object in a MicroCom proxy inside its data transfer; DropData finds
    /// it there. Built here as Avalonia builds it, so a change of Avalonia's inside fails this test, not the user's drop.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void FindInAvalonia()
    {
        var win32 = System.Reflection.Assembly.Load("Avalonia.Win32");
        var proxyType = win32.GetType("Avalonia.Win32.Win32Com.Impl.__MicroComIDataObjectProxy", throwOnError: true)!;
        proxyType.GetMethod("__MicroComModuleInit", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!.Invoke(null, null);
        var dataObjectType = win32.GetType("Avalonia.Win32.Win32Com.IDataObject", throwOnError: true)!;
        var runtime = System.Reflection.Assembly.Load("MicroCom.Runtime").GetType("MicroCom.Runtime.MicroComRuntime", throwOnError: true)!;
        var drop = new MailDrop([("a.txt", [1], false)]);
        var pointer = Marshal.GetComInterfaceForObject(drop, typeof(IDataObject));
        try
        {
            var proxy = runtime.GetMethod("CreateProxyFor", [typeof(Type), typeof(nint), typeof(bool)])!.Invoke(null, [dataObjectType, pointer, false])!;
            var wrapper = (Avalonia.Input.IDataTransfer)Activator.CreateInstance(win32.GetType("Avalonia.Win32.OleDataObjectToDataTransferWrapper", throwOnError: true)!,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public, null, [proxy], null)!;
            Assert.Equal(pointer, Services.DropData.NativeDataObject(wrapper));
            Assert.True(VirtualFileDrop.HasVirtualFiles(Services.DropData.NativeDataObject(wrapper)));
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }
}
