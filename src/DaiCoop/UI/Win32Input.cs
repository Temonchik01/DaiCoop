using System;
using System.Runtime.InteropServices;

namespace DaiCoop.UI;

internal static class Win32Clipboard
{
    [DllImport("user32.dll")]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll")]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll")]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll")]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;

    public static string SafeGetText()
    {
        try
        {
            if (!OpenClipboard(IntPtr.Zero)) return string.Empty;
            try
            {
                IntPtr handle = GetClipboardData(CF_UNICODETEXT);
                if (handle == IntPtr.Zero) return string.Empty;
                IntPtr ptr = GlobalLock(handle);
                if (ptr == IntPtr.Zero) return string.Empty;
                try { return Marshal.PtrToStringUni(ptr) ?? string.Empty; }
                finally { GlobalUnlock(handle); }
            }
            finally { CloseClipboard(); }
        }
        catch { return string.Empty; }
    }

    public static bool SafeSetText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        try { UnityEngine.GUIUtility.systemCopyBuffer = text; }
        catch { }

        try
        {
            if (!OpenClipboard(IntPtr.Zero)) return false;
            try
            {
                EmptyClipboard();
                int bytes = (text.Length + 1) * 2;
                IntPtr hGlobal = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes);
                if (hGlobal == IntPtr.Zero) return false;
                IntPtr ptr = GlobalLock(hGlobal);
                if (ptr == IntPtr.Zero) return false;
                try
                {
                    Marshal.Copy(text.ToCharArray(), 0, ptr, text.Length);
                    Marshal.WriteInt16(ptr, text.Length * 2, 0);
                }
                finally { GlobalUnlock(hGlobal); }
                SetClipboardData(CF_UNICODETEXT, hGlobal);
                return true;
            }
            finally { CloseClipboard(); }
        }
        catch { return false; }
    }
}
