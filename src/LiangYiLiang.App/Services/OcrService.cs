using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiangYiLiang.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace LiangYiLiang.App.Services;

public readonly record struct OcrOutcome(OcrState State, string? Text, string? Language, string? Error);

/// <summary>Local Windows.Media.Ocr recognition. Images and text never leave the machine.</summary>
public sealed class OcrService
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _initLock = new();
    private OcrEngine? _engine;
    private IReadOnlyList<string> _languages = [];
    private bool _initialized;

    /// <summary>
    /// Windows OCR / WinRT is only loaded when something actually needs OCR (a new image,
    /// a pending OCR item, or the settings OCR status). This keeps the idle tray process lighter.
    /// </summary>
    private void EnsureInitialized()
    {
        if (_initialized)
        {
            return;
        }

        lock (_initLock)
        {
            if (_initialized)
            {
                return;
            }

            try
            {
                _languages = OcrEngine.AvailableRecognizerLanguages.Select(language => language.LanguageTag).ToList();
                _engine = OcrEngine.TryCreateFromUserProfileLanguages();
                if (_engine is null && OcrEngine.AvailableRecognizerLanguages.Count > 0)
                {
                    _engine = OcrEngine.TryCreateFromLanguage(OcrEngine.AvailableRecognizerLanguages[0]);
                }

                if (_engine is not null)
                {
                    AppLog.Info($"Windows OCR ready: {_engine.RecognizerLanguage.LanguageTag}; installed: {string.Join(", ", _languages)}");
                }
                else
                {
                    AppLog.Warn("Windows OCR is unavailable: no recognizer language is installed.");
                }
            }
            catch (Exception ex)
            {
                _engine = null;
                _languages = [];
                AppLog.Error("Could not initialize Windows OCR.", ex);
            }
            finally
            {
                _initialized = true;
            }
        }
    }

    public bool IsAvailable
    {
        get
        {
            EnsureInitialized();
            return _engine is not null;
        }
    }

    public string? EngineLanguage
    {
        get
        {
            EnsureInitialized();
            return _engine?.RecognizerLanguage.LanguageTag;
        }
    }

    public IReadOnlyList<string> InstalledLanguages
    {
        get
        {
            EnsureInitialized();
            return _languages;
        }
    }

    public string LanguageSummary
    {
        get
        {
            EnsureInitialized();
            if (_engine is null)
            {
                return "未安装可用的 Windows OCR 语言";
            }

            return $"{_engine.RecognizerLanguage.DisplayName}（{_engine.RecognizerLanguage.LanguageTag}）";
        }
    }

    public async Task<OcrOutcome> RecognizeAsync(string path, CancellationToken cancellationToken = default)
    {
        EnsureInitialized();
        if (_engine is null)
        {
            return new OcrOutcome(OcrState.Unavailable, null, null, "OCR language not installed");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Read through normal Win32 file IO and decode from memory. This keeps
            // OCR working for every folder the user can access, without relying on
            // the StorageFile broker's package-specific path allow-list.
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }

            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);

            SoftwareBitmap bitmap;
            var width = decoder.PixelWidth;
            var height = decoder.PixelHeight;
            var maxDimension = OcrEngine.MaxImageDimension;
            if (Math.Max(width, height) > maxDimension)
            {
                var scale = maxDimension / (double)Math.Max(width, height);
                var transform = new BitmapTransform
                {
                    ScaledWidth = Math.Max(1, (uint)Math.Floor(width * scale)),
                    ScaledHeight = Math.Max(1, (uint)Math.Floor(height * scale)),
                    InterpolationMode = BitmapInterpolationMode.Fant,
                };
                bitmap = await decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                    ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
            }
            else
            {
                bitmap = await decoder.GetSoftwareBitmapAsync(
                    BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
            }

            using (bitmap)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await _engine.RecognizeAsync(bitmap);
                var text = OcrTextNormalizer.Normalize(result.Text);
                var language = _engine.RecognizerLanguage.LanguageTag;
                if (string.IsNullOrWhiteSpace(text))
                {
                    return new OcrOutcome(OcrState.Empty, null, language, null);
                }

                return new OcrOutcome(OcrState.Done, text, language, null);
            }
        }
        catch (OperationCanceledException)
        {
            return new OcrOutcome(OcrState.Pending, null, null, "cancelled");
        }
        catch (Exception ex)
        {
            AppLog.Error("Windows OCR failed for an image.", ex);
            return new OcrOutcome(OcrState.Failed, null, _engine.RecognizerLanguage.LanguageTag, ex.Message);
        }
        finally
        {
            _gate.Release();
        }
    }
}
