using Windows.Globalization;
using Windows.Media.Ocr;

Console.OutputEncoding = System.Text.Encoding.UTF8;
Console.WriteLine("Available OCR languages:");
foreach (var language in OcrEngine.AvailableRecognizerLanguages)
{
    Console.WriteLine($"  {language.LanguageTag} ({language.DisplayName})");
}

var preferred = new[] { "zh-Hans", "zh-Hans-CN", "zh-CN", "en-US" };
foreach (var tag in preferred)
{
    try
    {
        var language = new Language(tag);
        var engine = OcrEngine.TryCreateFromLanguage(language);
        Console.WriteLine($"{tag}: {(engine is null ? "not available" : "available")}");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"{tag}: {ex.GetType().Name}: {ex.Message}");
    }
}
