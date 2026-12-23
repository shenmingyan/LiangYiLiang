namespace LiangYiLiang.Core;

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Windows = 0x0008,
}

/// <summary>A keyboard gesture that can be registered as a Windows global hotkey.</summary>
public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, int VirtualKey)
{
    public const int PrintScreenKey = 0x2C;
    private const HotkeyModifiers SupportedModifiers =
        HotkeyModifiers.Alt | HotkeyModifiers.Control | HotkeyModifiers.Shift | HotkeyModifiers.Windows;

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var tokens = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        var virtualKey = 0;
        var hasKey = false;
        foreach (var token in tokens)
        {
            if (TryParseModifier(token, out var modifier))
            {
                if ((modifiers & modifier) != 0)
                {
                    return false;
                }

                modifiers |= modifier;
            }
            else
            {
                if (hasKey || !TryParseKey(token, out virtualKey))
                {
                    return false;
                }

                hasKey = true;
            }
        }

        return hasKey && TryCreate(virtualKey, modifiers, out gesture, out _);
    }

    public static HotkeyGesture? Parse(string? text)
    {
        return TryParse(text, out var gesture) ? gesture : null;
    }

    public static bool TryCreate(int virtualKey, HotkeyModifiers modifiers, out HotkeyGesture gesture, out string error)
    {
        gesture = default;
        error = "";
        modifiers &= SupportedModifiers;
        if (!TryGetKeyName(virtualKey, out _))
        {
            error = "这个按键不能用作全局快捷键。请使用字母、数字、F1–F12、Print Screen、空格或方向键等按键。";
            return false;
        }

        var hasPrimaryModifier = (modifiers & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Windows)) != 0;
        if (!hasPrimaryModifier && virtualKey != PrintScreenKey && !IsFunctionKey(virtualKey))
        {
            error = "请加上 Ctrl、Alt 或 Win 键；Print Screen 和 F1–F24 可以单独使用。";
            return false;
        }

        gesture = new HotkeyGesture(modifiers, virtualKey);
        return true;
    }

    public string ToDisplayString()
    {
        var parts = new List<string>(5);
        if ((Modifiers & HotkeyModifiers.Control) != 0) parts.Add("Ctrl");
        if ((Modifiers & HotkeyModifiers.Alt) != 0) parts.Add("Alt");
        if ((Modifiers & HotkeyModifiers.Shift) != 0) parts.Add("Shift");
        if ((Modifiers & HotkeyModifiers.Windows) != 0) parts.Add("Win");
        parts.Add(TryGetKeyName(VirtualKey, out var keyName) ? keyName : "?");
        return string.Join("+", parts);
    }

    private static bool TryParseModifier(string token, out HotkeyModifiers modifier)
    {
        switch (token.Trim().ToUpperInvariant())
        {
            case "CTRL":
            case "CONTROL":
                modifier = HotkeyModifiers.Control;
                return true;
            case "ALT":
                modifier = HotkeyModifiers.Alt;
                return true;
            case "SHIFT":
                modifier = HotkeyModifiers.Shift;
                return true;
            case "WIN":
            case "WINDOWS":
            case "WINDOWSKEY":
                modifier = HotkeyModifiers.Windows;
                return true;
            default:
                modifier = HotkeyModifiers.None;
                return false;
        }
    }

    private static bool TryParseKey(string token, out int virtualKey)
    {
        virtualKey = 0;
        var upper = token.Trim().ToUpperInvariant();
        if (upper.Length == 1)
        {
            var ch = upper[0];
            if (ch is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                virtualKey = ch;
                return true;
            }
        }

        if (upper.StartsWith('F') && int.TryParse(upper[1..], out var number)
            && number is >= 1 and <= 24)
        {
            virtualKey = 0x70 + number - 1;
            return true;
        }

        foreach (var pair in NamedKeys)
        {
            if (string.Equals(pair.Value, upper, StringComparison.OrdinalIgnoreCase))
            {
                virtualKey = pair.Key;
                return true;
            }
        }

        return false;
    }

    private static bool TryGetKeyName(int virtualKey, out string name)
    {
        if (virtualKey is >= 0x41 and <= 0x5A or >= 0x30 and <= 0x39)
        {
            name = ((char)virtualKey).ToString();
            return true;
        }

        if (IsFunctionKey(virtualKey))
        {
            name = "F" + (virtualKey - 0x70 + 1);
            return true;
        }

        foreach (var pair in NamedKeys)
        {
            if (pair.Key == virtualKey)
            {
                name = pair.Value;
                return true;
            }
        }

        name = "";
        return false;
    }

    private static bool IsFunctionKey(int virtualKey) => virtualKey is >= 0x70 and <= 0x87;

    private static readonly Dictionary<int, string> NamedKeys = new()
    {
        [PrintScreenKey] = "PrintScreen",
        [0x20] = "Space",
        [0x21] = "PageUp",
        [0x22] = "PageDown",
        [0x23] = "End",
        [0x24] = "Home",
        [0x25] = "Left",
        [0x26] = "Up",
        [0x27] = "Right",
        [0x28] = "Down",
        [0x2D] = "Insert",
        [0x2E] = "Delete",
    };
}
