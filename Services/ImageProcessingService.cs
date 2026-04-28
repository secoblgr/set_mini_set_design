using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace JewelryComposer.Services;

public class ImageProcessingService
{
    private readonly ILogger<ImageProcessingService> _logger;

    public ImageProcessingService(ILogger<ImageProcessingService> logger)
    {
        _logger = logger;
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  ANA GİRİŞ NOKTASI
    // ─────────────────────────────────────────────────────────────────────────

    public Task<Image<Rgba32>> WhitenBackgroundAsync(Stream inputStream)
    {
        using var ms = new MemoryStream();
        inputStream.CopyTo(ms);
        ms.Position = 0;

        var image = Image.Load<Rgba32>(ms);
        ProcessBackground(image);
        return Task.FromResult(image);
    }

    /// <summary>
    /// Arka planı tamamen kaldırır, beyaz zemine koyar.
    /// Orijinal çözünürlük KESİNLİKLE korunur.
    /// </summary>
    private void ProcessBackground(Image<Rgba32> image)
    {
        int w = image.Width, h = image.Height;

        // Pikselleri düz diziye al (hızlı erişim için)
        var pixels = new Rgba32[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                pixels[y * w + x] = image[x, y];

        // 1) Arka plan rengini tespit et
        var (bgR, bgG, bgB) = DetectBackgroundColor(pixels, w, h);
        _logger.LogInformation("Arka plan rengi: R={R} G={G} B={B}", bgR, bgG, bgB);

        // 2) LAB uzayında kesin arka plan maskesi (flood-fill)
        var definiteBg = BuildDefiniteBgMask(pixels, w, h, bgR, bgG, bgB);

        // 3) Trimap oluştur: 0=kesin BG, 128=belirsiz, 255=kesin FG
        var trimap = BuildTrimap(definiteBg, w, h, erodeRadius: 3, dilateRadius: 12);

        // 4) Belirsiz pikseller için alpha matting
        var alpha = ComputeAlpha(pixels, trimap, w, h, bgR, bgG, bgB);

        // 5) Alpha'yı uygula ve beyaz zemine yerleştir (çözünürlük değişmez)
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int idx = y * w + x;
                var px  = pixels[idx];
                float a = alpha[idx] / 255f;

                // Ürün pikseli beyaz zemin üzerine alpha blending
                byte r = (byte)Math.Round(px.R * a + 255 * (1 - a));
                byte g = (byte)Math.Round(px.G * a + 255 * (1 - a));
                byte b = (byte)Math.Round(px.B * a + 255 * (1 - a));

                image[x, y] = new Rgba32(r, g, b, 255);
            }
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  1) ARKA PLAN RENGİ TESPİTİ
    // ─────────────────────────────────────────────────────────────────────────

    private (double r, double g, double b) DetectBackgroundColor(
        Rgba32[] pixels, int w, int h)
    {
        // Tüm kenar piksellerini topla
        var samples = new List<(double r, double g, double b)>();
        for (int x = 0; x < w; x++)
        {
            var p1 = pixels[0 * w + x];       samples.Add((p1.R, p1.G, p1.B));
            var p2 = pixels[(h-1) * w + x];   samples.Add((p2.R, p2.G, p2.B));
        }
        for (int y = 1; y < h - 1; y++)
        {
            var p1 = pixels[y * w + 0];        samples.Add((p1.R, p1.G, p1.B));
            var p2 = pixels[y * w + (w-1)];    samples.Add((p2.R, p2.G, p2.B));
        }

        // Medyan (aykırı değerlere karşı dayanıklı)
        double medR = Median(samples.Select(s => s.r));
        double medG = Median(samples.Select(s => s.g));
        double medB = Median(samples.Select(s => s.b));
        return (medR, medG, medB);
    }

    private double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        return sorted[sorted.Length / 2];
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  2) KESİN ARKA PLAN MASKESİ  (LAB uzayında flood-fill)
    // ─────────────────────────────────────────────────────────────────────────

    private bool[] BuildDefiniteBgMask(
        Rgba32[] pixels, int w, int h,
        double bgR, double bgG, double bgB)
    {
        var bgLab = RgbToLab(bgR, bgG, bgB);
        var mask  = new bool[w * h];
        var queue = new Queue<int>();

        // LAB renk mesafesi eşiği — Delta E < 22 = kesin arka plan
        const double threshold = 22.0;

        bool IsBackground(int idx)
        {
            var p   = pixels[idx];
            var lab = RgbToLab(p.R, p.G, p.B);
            return DeltaE(bgLab, lab) < threshold;
        }

        void TryEnqueue(int x, int y)
        {
            if (x < 0 || x >= w || y < 0 || y >= h) return;
            int idx = y * w + x;
            if (mask[idx]) return;
            if (!IsBackground(idx)) return;
            mask[idx] = true;
            queue.Enqueue(idx);
        }

        // Kenarlardan başla
        for (int x = 0; x < w; x++) { TryEnqueue(x, 0); TryEnqueue(x, h-1); }
        for (int y = 1; y < h-1; y++) { TryEnqueue(0, y); TryEnqueue(w-1, y); }

        int[] dx = { 1, -1, 0, 0 };
        int[] dy = { 0, 0, 1, -1 };

        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            int cx  = cur % w, cy = cur / w;
            for (int d = 0; d < 4; d++)
                TryEnqueue(cx + dx[d], cy + dy[d]);
        }

        return mask;
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  3) TRİMAP  (kesin BG → erode, kesin FG → dilate arası = belirsiz)
    // ─────────────────────────────────────────────────────────────────────────

    private byte[] BuildTrimap(bool[] bgMask, int w, int h,
                                int erodeRadius, int dilateRadius)
    {
        // Önce küçültülmüş (eroded) BG maskesi yap
        var eroded  = Erode(bgMask, w, h, erodeRadius);
        // Sonra genişletilmiş (dilated) BG maskesi yap
        var dilated = Dilate(bgMask, w, h, dilateRadius);

        var trimap = new byte[w * h];
        for (int i = 0; i < trimap.Length; i++)
        {
            if (eroded[i])        trimap[i] = 0;    // kesin arka plan
            else if (!dilated[i]) trimap[i] = 255;  // kesin ön plan (ürün)
            else                  trimap[i] = 128;  // belirsiz bölge
        }
        return trimap;
    }

    private bool[] Erode(bool[] mask, int w, int h, int r)
    {
        var result = new bool[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            if (!mask[y * w + x]) continue;
            bool ok = true;
            for (int dy = -r; dy <= r && ok; dy++)
            for (int dx = -r; dx <= r && ok; dx++)
            {
                int nx = x + dx, ny = y + dy;
                if (nx < 0 || nx >= w || ny < 0 || ny >= h || !mask[ny * w + nx])
                    ok = false;
            }
            result[y * w + x] = ok;
        }
        return result;
    }

    private bool[] Dilate(bool[] mask, int w, int h, int r)
    {
        var result = new bool[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            if (mask[y * w + x]) { result[y * w + x] = true; continue; }
            bool found = false;
            for (int dy = -r; dy <= r && !found; dy++)
            for (int dx = -r; dx <= r && !found; dx++)
            {
                int nx = x + dx, ny = y + dy;
                if (nx >= 0 && nx < w && ny >= 0 && ny < h && mask[ny * w + nx])
                    found = true;
            }
            result[y * w + x] = found;
        }
        return result;
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  4) ALPHA MATTING  (belirsiz piksel için yumuşak alfa hesaplama)
    //     Taşlar, parlamalar ve ince kenarlar için kritik
    // ─────────────────────────────────────────────────────────────────────────

    private float[] ComputeAlpha(
        Rgba32[] pixels, byte[] trimap, int w, int h,
        double bgR, double bgG, double bgB)
    {
        var alpha = new float[w * h];
        var bgLab = RgbToLab(bgR, bgG, bgB);

        for (int i = 0; i < alpha.Length; i++)
        {
            switch (trimap[i])
            {
                case 0:   alpha[i] = 0f;   break;  // kesin BG
                case 255: alpha[i] = 255f; break;  // kesin FG

                default:  // belirsiz → LAB renk mesafesi ile yumuşak alfa
                {
                    var p   = pixels[i];
                    var lab = RgbToLab(p.R, p.G, p.B);

                    // Arka plana ne kadar uzak?
                    double dist = DeltaE(bgLab, lab);

                    // Belirsiz bölgede: 0-22 Delta E aralığını 0-255 alpha'ya dönüştür
                    // Sigmoid benzeri yumuşak geçiş
                    double t = Math.Clamp((dist - 4.0) / 24.0, 0.0, 1.0);
                    t = t * t * (3.0 - 2.0 * t); // smoothstep
                    alpha[i] = (float)(t * 255.0);
                    break;
                }
            }
        }

        // Gaussian blur ile alfa maskesini yumuşat (kenar titremelerini gider)
        alpha = GaussianBlurAlpha(alpha, w, h, sigma: 0.8f);

        return alpha;
    }

    private float[] GaussianBlurAlpha(float[] alpha, int w, int h, float sigma)
    {
        // Sadece belirsiz pikseller çevresinde küçük kernel uygula
        int r     = (int)Math.Ceiling(sigma * 2.5f);
        float[] k = BuildGaussianKernel(r, sigma);
        var tmp   = new float[alpha.Length];
        var res   = new float[alpha.Length];

        // Yatay geçiş
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float sum = 0, weight = 0;
            for (int d = -r; d <= r; d++)
            {
                int nx = Math.Clamp(x + d, 0, w - 1);
                float kv = k[d + r];
                sum    += alpha[y * w + nx] * kv;
                weight += kv;
            }
            tmp[y * w + x] = sum / weight;
        }

        // Dikey geçiş
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float sum = 0, weight = 0;
            for (int d = -r; d <= r; d++)
            {
                int ny = Math.Clamp(y + d, 0, h - 1);
                float kv = k[d + r];
                sum    += tmp[ny * w + x] * kv;
                weight += kv;
            }
            res[y * w + x] = Math.Clamp(sum / weight, 0f, 255f);
        }

        return res;
    }

    private float[] BuildGaussianKernel(int r, float sigma)
    {
        var k = new float[2 * r + 1];
        float sum = 0;
        for (int i = -r; i <= r; i++)
        {
            k[i + r] = (float)Math.Exp(-(i * i) / (2 * sigma * sigma));
            sum += k[i + r];
        }
        for (int i = 0; i < k.Length; i++) k[i] /= sum;
        return k;
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  RENK UZAYI YARDIMCıLARI  (RGB → CIE-LAB, Delta E)
    // ─────────────────────────────────────────────────────────────────────────

    private (double L, double a, double b) RgbToLab(double r, double g, double b)
    {
        // sRGB → linear
        double R = LinearChannel(r / 255.0);
        double G = LinearChannel(g / 255.0);
        double B = LinearChannel(b / 255.0);

        // Linear RGB → XYZ (D65)
        double X = R * 0.4124564 + G * 0.3575761 + B * 0.1804375;
        double Y = R * 0.2126729 + G * 0.7151522 + B * 0.0721750;
        double Z = R * 0.0193339 + G * 0.1191920 + B * 0.9503041;

        // XYZ → Lab
        double fx = LabF(X / 0.95047);
        double fy = LabF(Y / 1.00000);
        double fz = LabF(Z / 1.08883);

        return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    private double LinearChannel(double c) =>
        c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    private double LabF(double t) =>
        t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116.0;

    /// Delta E 1976 — perceptual color distance
    private double DeltaE(
        (double L, double a, double b) c1,
        (double L, double a, double b) c2)
    {
        double dL = c1.L - c2.L;
        double da = c1.a - c2.a;
        double db = c1.b - c2.b;
        return Math.Sqrt(dL * dL + da * da + db * db);
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  KOMPOZİT  —  orijinal çözünürlük korunur
    // ─────────────────────────────────────────────────────────────────────────

    public byte[] CreateComposite(
        Image<Rgba32>? kolye,
        Image<Rgba32>? yuzuk,
        Image<Rgba32>? kupe,
        Image<Rgba32>? bileklik)
    {
        int canvasW = 1500, canvasH = 1500;
        using var canvas = new Image<Rgba32>(canvasW, canvasH,
            new Rgba32(255, 255, 255, 255));

        var slots = new Dictionary<string, Rectangle>
        {
            ["kolye"]    = new Rectangle(150, 50,  1200, 1000), //  okey
            ["yuzuk"]    = new Rectangle(50,  600, 400, 400),
            ["kupe"]     = new Rectangle(1000, 600, 400, 400),
            ["bileklik"] = new Rectangle(40,  1100, 1400, 400),  
        };

         

        PlaceImage(canvas, kolye,    slots["kolye"]);
        PlaceImage(canvas, yuzuk,   slots["yuzuk"]);
        PlaceImage(canvas, kupe,    slots["kupe"]);
        PlaceImage(canvas, bileklik, slots["bileklik"]);

        using var ms = new MemoryStream();
        canvas.SaveAsJpeg(ms, new JpegEncoder { Quality = 97 });
        return ms.ToArray();
    }

    private void PlaceImage(Image<Rgba32> canvas, Image<Rgba32>? img, Rectangle slot)
    {
        if (img == null) return;

        float scale = Math.Min(
            (float)slot.Width  / img.Width,
            (float)slot.Height / img.Height);

        int nw = (int)(img.Width  * scale);
        int nh = (int)(img.Height * scale);

        // Lanczos3: en kaliteli yeniden boyutlandırma filtresi
        using var resized = img.Clone(ctx => ctx.Resize(new ResizeOptions
        {
            Size    = new Size(nw, nh),
            Mode    = ResizeMode.Stretch,
            Sampler = KnownResamplers.Lanczos3
        }));

        canvas.Mutate(ctx => ctx.DrawImage(
            resized,
            new Point(slot.X + (slot.Width - nw) / 2, slot.Y + (slot.Height - nh) / 2),
            1f));
    }
}
