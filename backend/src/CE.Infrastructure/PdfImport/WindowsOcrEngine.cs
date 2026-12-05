using CE.Application;

namespace CE.Infrastructure.PdfImport;

/// <summary>
/// OCR local prin motorul inclus în Windows 10/11 (Windows.Media.Ocr). Imaginea paginii nu părăsește calculatorul.
/// Limbile folosite: română (ro-RO), apoi rusă (ru-RU) dacă pachetul OCR rus este instalat în Windows, apoi limbile profilului.
/// Pe alte sisteme (sau la compilarea fără ținta Windows) OCR-ul nu este disponibil și paginile scanate rămân „Требует проверки”.
/// </summary>
public sealed class WindowsOcrEngine : IOcrEngine
{
#if WINDOWS
    private readonly List<Windows.Media.Ocr.OcrEngine> _engines = [];
    private readonly string _description;

    public WindowsOcrEngine()
    {
        try
        {
            var tags = Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).ToList();
            foreach (var want in new[] { "ro", "ru" })
            {
                var tag = tags.FirstOrDefault(t => t.StartsWith(want, StringComparison.OrdinalIgnoreCase));
                if (tag is null) continue;
                var e = Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language(tag));
                if (e is not null) _engines.Add(e);
            }
            if (_engines.Count == 0 && Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages() is { } p) _engines.Add(p);
            _description = _engines.Count == 0
                ? "OCR indisponibil: Windows nu are nicio limbă OCR instalată."
                : "OCR local Windows (" + string.Join(", ", _engines.Select(e => e.RecognizerLanguage.LanguageTag)) + ")" +
                  (_engines.Any(e => e.RecognizerLanguage.LanguageTag.StartsWith("ru", StringComparison.OrdinalIgnoreCase))
                      ? "" : "; pentru documente scanate în rusă instalați în Windows funcția opțională „Russian OCR” (Language.OCR~~~ru-RU)");
        }
        catch (Exception e)
        {
            _description = "OCR indisponibil: " + e.Message;
        }
    }

    public bool IsAvailable => _engines.Count > 0;
    public string Description => _description;

    public async Task<IReadOnlyList<OcrWord>> RecognizeAsync(byte[] bgra, int width, int height, CancellationToken ct = default)
    {
        if (_engines.Count == 0) return [];
        // imaginea se micșorează dacă depășește limita motorului
        var max = (int)Windows.Media.Ocr.OcrEngine.MaxImageDimension;
        var factor = 1.0;
        if (width > max || height > max)
        {
            factor = Math.Min((double)max / width, (double)max / height);
            (bgra, width, height) = Downscale(bgra, width, height, factor);
        }
        var buffer = Windows.Security.Cryptography.CryptographicBuffer.CreateFromByteArray(bgra);
        using var bitmap = Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(buffer, Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
            width, height, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);

        List<OcrWord>? best = null;
        var bestScore = -1.0;
        foreach (var engine in _engines)
        {
            ct.ThrowIfCancellationRequested();
            var result = await engine.RecognizeAsync(bitmap).AsTask(ct);
            var words = new List<OcrWord>();
            var lineNo = 0;
            foreach (var line in result.Lines)
            {
                lineNo++;
                foreach (var w in line.Words)
                {
                    var r = w.BoundingRect;
                    words.Add(new OcrWord(w.Text, r.X / factor, r.Y / factor, (r.X + r.Width) / factor, (r.Y + r.Height) / factor, lineNo));
                }
            }
            // se păstrează rezultatul cu mai multe cuvinte „reale” (litere sau cifre, fără caractere de umplutură)
            var score = words.Count(w => w.Text.Count(char.IsLetterOrDigit) >= 2);
            if (score > bestScore) { best = words; bestScore = score; }
        }
        return best ?? [];
    }

    private static (byte[], int, int) Downscale(byte[] src, int w, int h, double f)
    {
        var nw = Math.Max(1, (int)(w * f));
        var nh = Math.Max(1, (int)(h * f));
        var dst = new byte[nw * nh * 4];
        for (var y = 0; y < nh; y++)
        {
            var sy = Math.Min(h - 1, (int)(y / f));
            for (var x = 0; x < nw; x++)
            {
                var sx = Math.Min(w - 1, (int)(x / f));
                Buffer.BlockCopy(src, (sy * w + sx) * 4, dst, (y * nw + x) * 4, 4);
            }
        }
        return (dst, nw, nh);
    }
#else
    public bool IsAvailable => false;
    public string Description => "OCR indisponibil pe acest sistem de operare (documentele scanate se completează manual).";
    public Task<IReadOnlyList<OcrWord>> RecognizeAsync(byte[] bgra, int width, int height, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<OcrWord>>([]);
#endif
}
