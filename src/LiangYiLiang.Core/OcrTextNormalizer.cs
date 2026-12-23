using System.Text;

namespace LiangYiLiang.Core;

/// <summary>
/// Windows OCR puts a space between every recognised word. For Chinese,
/// Japanese and Korean that means between nearly every character, which breaks
/// phrase search and looks wrong. This removes spaces adjacent to CJK text while
/// keeping spaces between Latin words and keeping real line breaks.
/// </summary>
public static class OcrTextNormalizer
{
    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "";
        }

        var input = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var builder = new StringBuilder(input.Length);
        var index = 0;
        while (index < input.Length)
        {
            var ch = input[index];
            if (!char.IsWhiteSpace(ch))
            {
                builder.Append(ch);
                index++;
                continue;
            }

            var end = index;
            var hasNewline = false;
            while (end < input.Length && char.IsWhiteSpace(input[end]))
            {
                hasNewline |= input[end] == '\n';
                end++;
            }

            if (builder.Length == 0)
            {
                index = end;
                continue;
            }

            if (hasNewline)
            {
                if (builder[^1] != '\n' && end < input.Length)
                {
                    builder.Append('\n');
                }
            }
            else if (end < input.Length)
            {
                var previous = builder[^1];
                var next = input[end];
                if (!IsCjk(previous) && !IsCjk(next) && previous != '\n')
                {
                    builder.Append(' ');
                }
            }

            index = end;
        }

        return builder.ToString().Trim();
    }

    private static bool IsCjk(char ch)
    {
        return ch is >= '\u2E80' and <= '\u9FFF'
            or >= '\uF900' and <= '\uFAFF'
            or >= '\uFF00' and <= '\uFFEF'
            or >= '\u3040' and <= '\u30FF'
            or >= '\uAC00' and <= '\uD7AF';
    }
}
