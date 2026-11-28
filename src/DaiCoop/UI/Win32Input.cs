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

    [DllImport("user32.dll")]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll")]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;

    public const int VK_BACK = 0x08;
    public const int VK_RETURN = 0x0D;
    public const int VK_CONTROL = 0x11;
    public const int VK_V = 0x56;
    public const int VK_F1 = 0x70;
    public const int VK_F2 = 0x71;
    public const int VK_F3 = 0x72;
    public const int VK_F4 = 0x73;
    public const int VK_F5 = 0x74;
    public const int VK_F9 = 0x78;
    public const int VK_F10 = 0x79;

    private readonly bool[] _prevKeyState = new bool[256];

    public bool IsKeyDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;

    public bool IsKeyJustPressed(int vKey)
    {
        bool isDown = (GetAsyncKeyState(vKey) & 0x8000) != 0;
        bool justPressed = isDown && !_prevKeyState[vKey];
        _prevKeyState[vKey] = isDown;
        return justPressed;
    }

    public bool PollNumericTextInput(ref string text, int maxLen, out bool submitPressed)
    {
        submitPressed = false;
        bool changed = false;
        text ??= "";

        bool ctrl = IsKeyDown(VK_CONTROL);
        if (ctrl && IsKeyJustPressed(VK_V))
        {
            string clip = SafeGetClipboardText().Trim();
            if (!string.IsNullOrEmpty(clip))
            {
                var digits = new System.Text.StringBuilder(maxLen);
                for (int i = 0; i < clip.Length && digits.Length < maxLen; i++)
                {
                    if (clip[i] >= '0' && clip[i] <= '9')
                        digits.Append(clip[i]);
                }
                if (digits.Length > 0)
                {
                    text = digits.ToString();
                    changed = true;
                }
            }
            return changed;
        }

        if (IsKeyJustPressed(VK_BACK) && text.Length > 0)
        {
            text = text.Substring(0, text.Length - 1);
            changed = true;
        }

        if (IsKeyJustPressed(VK_RETURN))
            submitPressed = true;

        for (int d = 0; d <= 9; d++)
        {
            bool pressedTop = IsKeyJustPressed(0x30 + d);
            bool pressedNum = IsKeyJustPressed(0x60 + d);
            if ((pressedTop || pressedNum) && text.Length < maxLen)
            {
                text += (char)('0' + d);
                changed = true;
            }
        }

        return changed;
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

    public static bool SafeSetClipboardText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        try
        {
            UnityEngine.GUIUtility.systemCopyBuffer = text;
        }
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
