using System.Runtime.InteropServices;
using System.Text;

namespace NoteManager.App.Interop;

/// <summary>
/// Upis u Windows clipboard preko Win32 API-ja, sa proverom da je tekst stvarno upisan.
/// Ne čita istoriju clipboarda. Opciono traži od Windowsa da sadržaj ne ulazi u
/// clipboard istoriju (Win+V) i u sinhronizaciju na druge uređaje.
/// </summary>
internal static class ClipboardService
{
    private static readonly uint HtmlFormat = Native.RegisterClipboardFormat("HTML Format");
    private static readonly uint NoHistory = Native.RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private static readonly uint NoCloud = Native.RegisterClipboardFormat("CanUploadToCloudClipboard");

    public sealed record Result(bool Success, string? Error);

    public static Result SetText(string text, string? cfHtml, bool excludeFromHistory, IntPtr owner)
    {
        // clipboard može kratko držati druga aplikacija — nekoliko pokušaja
        bool opened = false;
        for (int i = 0; i < 12 && !opened; i++)
        {
            opened = Native.OpenClipboard(owner);
            if (!opened) Thread.Sleep(25);
        }
        if (!opened) return new(false, "Clipboard je zauzet od strane druge aplikacije.");
        try
        {
            if (!Native.EmptyClipboard()) return new(false, "Clipboard nije moguće obrisati.");
            if (!SetBytes(Native.CF_UNICODETEXT, Encoding.Unicode.GetBytes(text + "\0")))
                return new(false, "Upis teksta u clipboard nije uspeo.");
            if (cfHtml != null) SetBytes(HtmlFormat, Encoding.UTF8.GetBytes(cfHtml + "\0"));
            if (excludeFromHistory)
            {
                SetBytes(NoHistory, BitConverter.GetBytes(0));
                SetBytes(NoCloud, BitConverter.GetBytes(0));
                // ExcludeClipboardContentFromMonitorProcessing se namerno NE koristi: može da blokira
                // prenos clipboarda u udaljenu sesiju (RDP/Citrix) gde se CRM često koristi.
            }
        }
        finally { Native.CloseClipboard(); }

        // provera: pročitaj nazad samo naš tekst
        var back = ReadText(owner);
        if (back == null) return new(false, "Provera clipboarda nije uspela.");
        if (back != text) return new(false, "Sadržaj clipboarda se ne poklapa sa kopiranim tekstom.");
        return new(true, null);
    }

    private static bool SetBytes(uint format, byte[] bytes)
    {
        var h = Native.GlobalAlloc(Native.GMEM_MOVEABLE, (UIntPtr)bytes.Length);
        if (h == IntPtr.Zero) return false;
        var p = Native.GlobalLock(h);
        if (p == IntPtr.Zero) { Native.GlobalFree(h); return false; }
        Marshal.Copy(bytes, 0, p, bytes.Length);
        Native.GlobalUnlock(h);
        if (Native.SetClipboardData(format, h) == IntPtr.Zero) { Native.GlobalFree(h); return false; }
        return true; // vlasništvo nad memorijom prelazi na sistem
    }

    private static string? ReadText(IntPtr owner)
    {
        bool opened = false;
        for (int i = 0; i < 12 && !opened; i++)
        {
            opened = Native.OpenClipboard(owner);
            if (!opened) Thread.Sleep(25);
        }
        if (!opened) return null;
        try
        {
            var h = Native.GetClipboardData(Native.CF_UNICODETEXT);
            if (h == IntPtr.Zero) return null;
            var p = Native.GlobalLock(h);
            if (p == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(p); }
            finally { Native.GlobalUnlock(h); }
        }
        finally { Native.CloseClipboard(); }
    }
}
