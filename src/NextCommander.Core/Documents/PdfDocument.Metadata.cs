using System.Runtime.InteropServices;

namespace NextCommander.Core.Documents;

/// <summary>The document information of a PDF (its Info dictionary).</summary>
public sealed unsafe partial class PdfDocument
{
    /// <summary>A value of the Info dictionary ("Title", "Author", "Subject" ...); null when it has none.</summary>
    public string? MetaText(string tag)
    {
        lock (s_lock)
        {
            ObjectDisposedException.ThrowIf(_document == IntPtr.Zero, this);
            var length = (uint)FPDF_GetMetaText(_document, tag, null, new CULong(0)).Value;
            if (length <= 2)
            {
                return null;
            }
            var buffer = new ushort[length / 2];
            fixed (ushort* pointer = buffer)
            {
                FPDF_GetMetaText(_document, tag, pointer, new CULong(length));
                var text = new string((char*)pointer, 0, (int)(length / 2) - 1);
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }
        }
    }

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    private static partial CULong FPDF_GetMetaText(IntPtr document, string tag, ushort* buffer, CULong length); // unsigned long: 32 bits on Windows, 64 elsewhere
}
