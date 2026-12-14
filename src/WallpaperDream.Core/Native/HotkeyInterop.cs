using System.Runtime.InteropServices;

namespace WallpaperDream.Core.Native;

public static class HotkeyInterop
{
    public const int WmHotkey = 0x0312;

    [Flags]
    public enum HotkeyModifiers : uint
    {
        None = 0x0000,
        Alt = 0x0001,
        Control = 0x0002,
        Shift = 0x0004,
        Win = 0x0008,
        NoRepeat = 0x4000
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public static bool TryParseGesture(string? gesture, out HotkeyModifiers modifiers, out uint virtualKey, out string normalized)
    {
        modifiers = HotkeyModifiers.None;
        virtualKey = 0;
        normalized = string.Empty;

        if (string.IsNullOrWhiteSpace(gesture))
        {
            return false;
        }

        var parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string? keyToken = null;

        foreach (string raw in parts)
        {
            string token = raw.ToUpperInvariant();
            switch (token)
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= HotkeyModifiers.Control;
                    break;
                case "ALT":
                case "MENU":
                    modifiers |= HotkeyModifiers.Alt;
                    break;
                case "SHIFT":
                    modifiers |= HotkeyModifiers.Shift;
                    break;
                case "WIN":
                case "WINDOWS":
                    modifiers |= HotkeyModifiers.Win;
                    break;
                default:
                    keyToken = token;
                    break;
            }
        }

        if (string.IsNullOrEmpty(keyToken) || !TryMapKeyToken(keyToken, out virtualKey, out string keyDisplay))
        {
            return false;
        }

        var displayParts = new List<string>();
        if (modifiers.HasFlag(HotkeyModifiers.Control)) displayParts.Add("Ctrl");
        if (modifiers.HasFlag(HotkeyModifiers.Alt)) displayParts.Add("Alt");
        if (modifiers.HasFlag(HotkeyModifiers.Shift)) displayParts.Add("Shift");
        if (modifiers.HasFlag(HotkeyModifiers.Win)) displayParts.Add("Win");
        displayParts.Add(keyDisplay);
        normalized = string.Join("+", displayParts);
        return true;
    }

    public static bool IsSafeGlobalHotkey(HotkeyModifiers mods, uint vk)
    {
        if ((mods & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Win)) != 0)
        {
            return true;
        }

        return vk is (>= 0x70 and <= 0x87) or 0x13 or (>= 0xB0 and <= 0xB3);
    }

    private static bool TryMapKeyToken(string token, out uint vk, out string display)
    {
        vk = 0;
        display = token;

        if (token.Length == 1)
        {
            char c = token[0];
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                vk = c;
                display = c.ToString();
                return true;
            }
        }

        // WPF top-row digit keys: Key.D0 .. Key.D9
        if (token.Length == 2 && token[0] == 'D' && token[1] is >= '0' and <= '9')
        {
            vk = token[1];
            display = token[1].ToString();
            return true;
        }

        if (token.StartsWith('F') && int.TryParse(token[1..], out int fn) && fn is >= 1 and <= 24)
        {
            vk = (uint)(0x70 + fn - 1);
            display = $"F{fn}";
            return true;
        }

        if (token.StartsWith("VK_", StringComparison.Ordinal) &&
            uint.TryParse(token[3..], System.Globalization.NumberStyles.HexNumber, null, out uint parsedVk) &&
            parsedVk is >= 0x08 and <= 0xFE)
        {
            vk = parsedVk;
            display = token;
            return true;
        }

        switch (token)
        {
            case "SPACE": vk = 0x20; display = "Space"; return true;
            case "BACK":
            case "BACKSPACE": vk = 0x08; display = "Back"; return true;
            case "ENTER":
            case "RETURN": vk = 0x0D; display = "Enter"; return true;
            case "TAB": vk = 0x09; display = "Tab"; return true;
            case "ESC":
            case "ESCAPE": vk = 0x1B; display = "Esc"; return true;
            case "PAUSE": vk = 0x13; display = "Pause"; return true;
            case "LEFT": vk = 0x25; display = "Left"; return true;
            case "UP": vk = 0x26; display = "Up"; return true;
            case "RIGHT": vk = 0x27; display = "Right"; return true;
            case "DOWN": vk = 0x28; display = "Down"; return true;
            case "HOME": vk = 0x24; display = "Home"; return true;
            case "END": vk = 0x23; display = "End"; return true;
            case "PAGEUP":
            case "PRIOR": vk = 0x21; display = "PageUp"; return true;
            case "PAGEDOWN":
            case "NEXT": vk = 0x22; display = "PageDown"; return true;
            case "INSERT": vk = 0x2D; display = "Insert"; return true;
            case "DELETE": vk = 0x2E; display = "Delete"; return true;
            case "NUMPAD0": vk = 0x60; display = "NumPad0"; return true;
            case "NUMPAD1": vk = 0x61; display = "NumPad1"; return true;
            case "NUMPAD2": vk = 0x62; display = "NumPad2"; return true;
            case "NUMPAD3": vk = 0x63; display = "NumPad3"; return true;
            case "NUMPAD4": vk = 0x64; display = "NumPad4"; return true;
            case "NUMPAD5": vk = 0x65; display = "NumPad5"; return true;
            case "NUMPAD6": vk = 0x66; display = "NumPad6"; return true;
            case "NUMPAD7": vk = 0x67; display = "NumPad7"; return true;
            case "NUMPAD8": vk = 0x68; display = "NumPad8"; return true;
            case "NUMPAD9": vk = 0x69; display = "NumPad9"; return true;
            case "MULTIPLY": vk = 0x6A; display = "Multiply"; return true;
            case "ADD": vk = 0x6B; display = "Add"; return true;
            case "SUBTRACT": vk = 0x6D; display = "Subtract"; return true;
            case "DECIMAL": vk = 0x6E; display = "Decimal"; return true;
            case "DIVIDE": vk = 0x6F; display = "Divide"; return true;
            case "OEM1":
            case "OEMSEMICOLON": vk = 0xBA; display = "Oem1"; return true;
            case "OEMPLUS": vk = 0xBB; display = "OemPlus"; return true;
            case "OEMCOMMA": vk = 0xBC; display = "OemComma"; return true;
            case "OEMMINUS": vk = 0xBD; display = "OemMinus"; return true;
            case "OEMPERIOD": vk = 0xBE; display = "OemPeriod"; return true;
            case "OEM2":
            case "OEMQUESTION": vk = 0xBF; display = "Oem2"; return true;
            case "OEM3":
            case "OEMTILDE":
            case "TILDE":
            case "`": vk = 0xC0; display = "Oem3"; return true;
            case "OEM4":
            case "OEMOPENBRACKETS": vk = 0xDB; display = "Oem4"; return true;
            case "OEM5":
            case "OEMPIPE": vk = 0xDC; display = "Oem5"; return true;
            case "OEM6":
            case "OEMCLOSEBRACKETS": vk = 0xDD; display = "Oem6"; return true;
            case "OEM7":
            case "OEMQUOTES": vk = 0xDE; display = "Oem7"; return true;
            case "OEM8": vk = 0xDF; display = "Oem8"; return true;
            case "OEM102":
            case "OEMBACKSLASH": vk = 0xE2; display = "Oem102"; return true;
            case "MEDIANEXTTRACK": vk = 0xB0; display = "MediaNextTrack"; return true;
            case "MEDIAPREVIOUSTRACK": vk = 0xB1; display = "MediaPreviousTrack"; return true;
            case "MEDIAPLAYPAUSE": vk = 0xB3; display = "MediaPlayPause"; return true;
            case "MEDIASTOP": vk = 0xB2; display = "MediaStop"; return true;
            default:
                return false;
        }
    }
}
