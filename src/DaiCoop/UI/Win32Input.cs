using System;
using System.Runtime.InteropServices;

namespace DaiCoop.UI;

internal sealed class Win32Input
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll")]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(IntPtr hMem);

    private const uint CF_UNICODETEXT = 13;

    public const int VK_F1 = 0x70;
    public const int VK_F2 = 0x71;
    public const int VK_F3 = 0x72;
    public const int VK_F4 = 0x73;
    public const int VK_F5 = 0x74;
    public const int VK_F9 = 0x78;
    public const int VK_F10 = 0x79;

    private readonly bool[] _prevKeyState = new bool[256];

    public bool IsKeyJustPressed(int vKey)
    {
        bool isDown = (GetAsyncKeyState(vKey) & 0x8000) != 0;
        bool justPressed = isDown && !_prevKeyState[vKey];
        _prevKeyState[vKey] = isDown;
        return justPressed;
    }

    public static string SafeGetClipboardText()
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
}
