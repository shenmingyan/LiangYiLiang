using System.Security.Cryptography;
using System.Text;

namespace LiangYiLiang.Core;

public readonly record struct TextClassification(ItemKind Kind, string Text);

/// <summary>Decides whether copied plain text is a single web link or ordinary text.</summary>
public static class ClipboardClassifier
{
    public const int MaxTextLength = 50_000;
    public const int MaxLinkLength = 2_048;

    public static bool TryClassify(string? raw, out TextClassification result)
    {
        result = default;
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        var text = raw.Replace("\0", "", StringComparison.Ordinal).Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n').Trim();
        if (text.Length == 0)
        {
            return false;
        }

        if (text.Length <= MaxLinkLength && !text.Any(char.IsWhiteSpace))
        {
            var candidate = text.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                ? "https://" + text
                : text;
            if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                && !string.IsNullOrWhiteSpace(uri.Host))
            {
                result = new TextClassification(ItemKind.Link, uri.AbsoluteUri);
                return true;
            }
        }

        if (text.Length > MaxTextLength)
        {
            text = text[..MaxTextLength];
        }

        result = new TextClassification(ItemKind.Text, text);
        return true;
    }
}

public static class ContentHash
{
    public static string ForText(ItemKind kind, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(kind + "\n" + text);
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    public static string ForBytes(ItemKind kind, byte[] bytes)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(kind + "\n"));
        hash.AppendData(bytes);
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
}
