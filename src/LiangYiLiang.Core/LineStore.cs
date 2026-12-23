using System.Text.Json.Serialization;

namespace LiangYiLiang.Core;

/// <summary>JSON persistence for the ordered list of items. Files are never touched here.</summary>
public sealed class LineStore
{
    private readonly AppPaths _paths;

    public LineStore(AppPaths paths)
    {
        _paths = paths;
    }

    public List<LineItem> Load()
    {
        var document = JsonFile.LoadOrDefault(_paths.LineFile, () => new Document());
        var items = new List<LineItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in document.Items ?? [])
        {
            if (item is null)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(item.Id) || !seen.Add(item.Id))
            {
                item.Id = Guid.NewGuid().ToString("N");
                seen.Add(item.Id);
            }

            item.Text ??= null;
            item.OcrText ??= null;
            item.RelativePath ??= null;
            item.OcrLanguage ??= null;
            item.TiltDegrees = Math.Clamp(item.TiltDegrees, -3.0, 3.0);
            if (item.CreatedAt == default)
            {
                item.CreatedAt = DateTimeOffset.Now;
            }

            if (item.IsImage)
            {
                item.OcrState = item.OcrState == OcrState.NotApplicable ? OcrState.Pending : item.OcrState;
            }
            else
            {
                item.OcrState = OcrState.NotApplicable;
            }

            items.Add(item);
        }

        return items;
    }

    public void Save(IEnumerable<LineItem> items)
    {
        JsonFile.Save(_paths.LineFile, new Document { Items = items.ToList() });
    }

    private sealed class Document
    {
        [JsonPropertyName("version")]
        public int Version { get; set; } = 1;

        [JsonPropertyName("items")]
        public List<LineItem>? Items { get; set; } = [];
    }
}
