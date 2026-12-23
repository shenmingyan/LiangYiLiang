using System.Text.RegularExpressions;

namespace LiangYiLiang.Core;

public sealed record SearchHit(LineItem Item, string Snippet, int Score);

/// <summary>Offline substring search across OCR text, copied text and links.</summary>
public static partial class SearchService
{
    private const int SnippetLength = 150;

    public static IReadOnlyList<SearchHit> Search(IEnumerable<LineItem> items, string? query)
    {
        var all = items.ToList();
        var tokens = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(token => token.Trim()).Where(token => token.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        if (tokens.Length == 0)
        {
            return all.OrderByDescending(item => item.CreatedAt)
                .Select(item => new SearchHit(item, Preview(item, null), 0)).ToList();
        }

        var hits = new List<SearchHit>();
        foreach (var item in all)
        {
            var primary = item.SearchableText;
            var haystack = primary + "\n" + item.KindSearchTerms;
            var score = 0;
            var matches = true;
            foreach (var token in tokens)
            {
                var primaryIndex = primary.IndexOf(token, StringComparison.OrdinalIgnoreCase);
                if (primaryIndex >= 0)
                {
                    score += 10 + Math.Min(6, CountOccurrences(primary, token));
                    score += Math.Max(0, 4 - primaryIndex / 24);
                    continue;
                }

                if (haystack.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    score += 2;
                    continue;
                }

                matches = false;
                break;
            }

            if (matches)
            {
                hits.Add(new SearchHit(item, Preview(item, tokens[0]), score));
            }
        }

        return hits.OrderByDescending(hit => hit.Score).ThenByDescending(hit => hit.Item.CreatedAt).ToList();
    }

    private static int CountOccurrences(string text, string token)
    {
        var count = 0;
        var index = 0;
        while (count < 20)
        {
            index = text.IndexOf(token, index, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                break;
            }

            count++;
            index += Math.Max(1, token.Length);
        }

        return count;
    }

    private static string Preview(LineItem item, string? focusToken)
    {
        var primary = LineItem.CollapseWhitespace(item.SearchableText);
        if (primary.Length == 0)
        {
            return item.DefaultPreview;
        }

        var start = 0;
        if (!string.IsNullOrEmpty(focusToken))
        {
            var index = primary.IndexOf(focusToken, StringComparison.OrdinalIgnoreCase);
            if (index > 0)
            {
                start = Math.Max(0, index - 36);
            }
        }

        if (primary.Length <= SnippetLength)
        {
            return (start > 0 ? "…" : "") + primary;
        }

        var length = Math.Min(SnippetLength, primary.Length - start);
        return (start > 0 ? "…" : "") + primary.Substring(start, length)
            + (start + length < primary.Length ? "…" : "");
    }
}
