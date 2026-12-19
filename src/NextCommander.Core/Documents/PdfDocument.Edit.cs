using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NextCommander.Core.Documents;

/// <summary>
/// Changing a PDF (the PDF tools; user's request, 19 December 2026): a new empty document, pages taken from another,
/// pages deleted or turned, the whole saved into a stream. PDFium's own editing (fpdf_ppo, fpdf_edit, fpdf_save).
/// </summary>
public sealed unsafe partial class PdfDocument
{
    /// <summary>The stream <see cref="Save"/> writes into (PDFium's calls hold <see cref="s_lock"/>, so one at a time).</summary>
    private static Stream? s_output;

    /// <summary>A new document without pages.</summary>
    public static PdfDocument CreateNew()
    {
        if (!IsAvailable)
        {
            throw new IOException("PDF files cannot be changed: the PDFium library is missing.");
        }
        lock (s_lock)
        {
            var document = FPDF_CreateNewDocument();
            if (document == IntPtr.Zero)
            {
                throw new IOException("A new PDF could not be made.");
            }
            return new PdfDocument(document, null, 0);
        }
    }

    /// <summary>Copies pages of <paramref name="source"/> (0-based, in this order; null: all) to the end of this document.</summary>
    public void ImportPages(PdfDocument source, IReadOnlyList<int>? pages = null)
    {
        lock (s_lock)
        {
            Check();
            source.Check();
            var indices = (pages ?? Enumerable.Range(0, source.PageCount).ToList()).ToArray();
            if (indices.Length == 0)
            {
                return;
            }
            if (indices.Any(i => i < 0 || i >= source.PageCount))
            {
                throw new ArgumentOutOfRangeException(nameof(pages), "A page is not in the document.");
            }
            fixed (int* p = indices)
            {
                if (FPDF_ImportPagesByIndex(_document, source._document, p, (nuint)indices.Length, PageCount) == 0)
                {
                    throw new IOException("The pages could not be copied.");
                }
            }
            PageCount = FPDF_GetPageCount(_document);
        }
    }

    /// <summary>Deletes a page (0-based).</summary>
    public void DeletePage(int index)
    {
        lock (s_lock)
        {
            Check();
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, PageCount);
            FPDFPage_Delete(_document, index);
            PageCount = FPDF_GetPageCount(_document);
        }
    }

    /// <summary>A page's rotation in quarter turns clockwise (0-3).</summary>
    public int Rotation(int index)
    {
        lock (s_lock)
        {
            Check();
            var page = LoadPageChecked(index);
            try
            {
                return FPDFPage_GetRotation(page);
            }
            finally
            {
                FPDF_ClosePage(page);
            }
        }
    }

    /// <summary>Turns a page by <paramref name="quarterTurns"/> clockwise (negative: counterclockwise), on top of its rotation.</summary>
    public void Rotate(int index, int quarterTurns)
    {
        lock (s_lock)
        {
            Check();
            var page = LoadPageChecked(index);
            try
            {
                FPDFPage_SetRotation(page, (((FPDFPage_GetRotation(page) + quarterTurns) % 4) + 4) % 4);
            }
            finally
            {
                FPDF_ClosePage(page);
            }
        }
    }

    /// <summary>Writes the whole document (not an incremental update) into <paramref name="output"/>.</summary>
    public void Save(Stream output)
    {
        lock (s_lock)
        {
            Check();
            var writer = new FileWrite { Version = 1, WriteBlock = &WriteBlock };
            s_output = output;
            try
            {
                if (FPDF_SaveAsCopy(_document, &writer, NoIncremental) == 0)
                {
                    throw new IOException("The PDF could not be saved.");
                }
            }
            finally
            {
                s_output = null;
            }
        }
    }

    private IntPtr LoadPageChecked(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, PageCount);
        var page = FPDF_LoadPage(_document, index);
        return page != IntPtr.Zero ? page : throw new IOException($"Page {index + 1} of the PDF could not be read.");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int WriteBlock(FileWrite* self, void* data, nuint size)
    {
        try
        {
            s_output!.Write(new ReadOnlySpan<byte>(data, checked((int)size)));
            return 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException or ObjectDisposedException)
        {
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileWrite
    {
        public int Version;
        public delegate* unmanaged[Cdecl]<FileWrite*, void*, nuint, int> WriteBlock;
    }

    private const uint NoIncremental = 2;

    [LibraryImport(Library)]
    private static partial IntPtr FPDF_CreateNewDocument();

    [LibraryImport(Library)]
    private static partial int FPDF_ImportPagesByIndex(IntPtr dest, IntPtr source, int* pageIndices, nuint length, int index);

    [LibraryImport(Library)]
    private static partial void FPDFPage_Delete(IntPtr document, int index);

    [LibraryImport(Library)]
    private static partial int FPDFPage_GetRotation(IntPtr page);

    [LibraryImport(Library)]
    private static partial void FPDFPage_SetRotation(IntPtr page, int rotate);

    [LibraryImport(Library)]
    private static partial int FPDF_SaveAsCopy(IntPtr document, FileWrite* writer, uint flags);
}
