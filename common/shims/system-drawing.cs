// Ferrite on Linux lacks System.Drawing.Common: the subset plugins use, rebuilt on Texture2D
// by Convert-PluginToFerrite.ps1. Pixels are stored top to bottom, as in System.Drawing.

public enum PixelFormat
{
    Undefined = 0,
    DontCare = 0,
    Format24bppRgb = 137224,
    Format32bppRgb = 139273,
    Format32bppArgb = 2498570,
    Format32bppPArgb = 925707
}

public enum WrapMode
{
    Tile,
    TileFlipX,
    TileFlipY,
    TileFlipXY,
    Clamp
}

public enum GraphicsUnit
{
    World,
    Display,
    Pixel,
    Point,
    Inch,
    Document,
    Millimeter
}

public enum RotateFlipType
{
    RotateNoneFlipNone = 0,
    Rotate90FlipNone = 1,
    Rotate180FlipNone = 2,
    Rotate270FlipNone = 3,
    RotateNoneFlipX = 4,
    Rotate90FlipX = 5,
    Rotate180FlipX = 6,
    Rotate270FlipX = 7,
    RotateNoneFlipY = 6,
    Rotate90FlipY = 7,
    Rotate180FlipY = 4,
    Rotate270FlipY = 5,
    RotateNoneFlipXY = 2,
    Rotate90FlipXY = 3,
    Rotate180FlipXY = 0,
    Rotate270FlipXY = 1
}

public enum CompositingMode
{
    SourceOver,
    SourceCopy
}

public enum CompositingQuality
{
    Invalid = -1,
    Default,
    HighSpeed,
    HighQuality,
    GammaCorrected,
    AssumeLinear
}

public enum InterpolationMode
{
    Invalid = -1,
    Default,
    Low,
    High,
    Bilinear,
    Bicubic,
    NearestNeighbor,
    HighQualityBilinear,
    HighQualityBicubic
}

public enum SmoothingMode
{
    Invalid = -1,
    Default,
    HighSpeed,
    HighQuality,
    None,
    AntiAlias
}

public enum PixelOffsetMode
{
    Invalid = -1,
    Default,
    HighSpeed,
    HighQuality,
    None,
    Half
}

public sealed class ImageFormat
{
    private readonly string _name;

    private ImageFormat(string name)
    {
        _name = name;
    }

    public static ImageFormat Png { get; } = new ImageFormat("Png");
    public static ImageFormat Jpeg { get; } = new ImageFormat("Jpeg");
    public static ImageFormat Bmp { get; } = new ImageFormat("Bmp");
    public static ImageFormat Gif { get; } = new ImageFormat("Gif");

    public override string ToString()
    {
        return _name;
    }
}

public sealed class ImageAttributes : global::System.IDisposable
{
    public void SetWrapMode(WrapMode mode)
    {
    }

    public void Dispose()
    {
    }
}

public abstract class Brush : global::System.IDisposable
{
    internal abstract global::System.Drawing.Color FillColor { get; }

    public void Dispose()
    {
    }
}

public sealed class SolidBrush : Brush
{
    public SolidBrush(global::System.Drawing.Color color)
    {
        Color = color;
    }

    public global::System.Drawing.Color Color { get; set; }

    internal override global::System.Drawing.Color FillColor => Color;
}

public abstract class Image : global::System.IDisposable
{
    internal int width;
    internal int height;
    internal global::Ferrite.Color32[] pixels = new global::Ferrite.Color32[0];

    public int Width => width;
    public int Height => height;
    public global::System.Drawing.Size Size => new global::System.Drawing.Size(width, height);
    public float HorizontalResolution { get; private set; } = 96f;
    public float VerticalResolution { get; private set; } = 96f;

    public void SetResolution(float xDpi, float yDpi)
    {
        HorizontalResolution = xDpi;
        VerticalResolution = yDpi;
    }

    public void Dispose()
    {
    }

    public static Image FromStream(global::System.IO.Stream stream)
    {
        return new Bitmap(stream);
    }

    public void Save(global::System.IO.Stream stream, ImageFormat format)
    {
        var bytes = Encode(format);
        stream.Write(bytes, 0, bytes.Length);
    }

    public void Save(string filename, ImageFormat format)
    {
        global::System.IO.File.WriteAllBytes(filename, Encode(format));
    }

    internal byte[] Encode(ImageFormat format)
    {
        var texture = new global::Ferrite.Texture2D(width, height, global::Ferrite.TextureFormat.RGBA32, false);
        try
        {
            var flipped = new global::Ferrite.Color32[pixels.Length];
            for (var y = 0; y < height; y++)
            {
                global::System.Array.Copy(pixels, y * width, flipped, (height - 1 - y) * width, width);
            }

            texture.SetPixels32(flipped);
            texture.Apply();

            return format == ImageFormat.Jpeg
                ? global::Ferrite.ImageConversion.EncodeToJPG(texture, 90)
                : global::Ferrite.ImageConversion.EncodeToPNG(texture);
        }
        finally
        {
            global::Ferrite.Object.Destroy(texture);
        }
    }

    internal void Decode(byte[] bytes)
    {
        var texture = new global::Ferrite.Texture2D(2, 2);
        try
        {
            if (bytes == null || !global::Ferrite.ImageConversion.LoadImage(texture, bytes))
            {
                throw new global::System.ArgumentException("Parameter is not valid.");
            }

            width = texture.width;
            height = texture.height;

            var raw = texture.GetPixels32();
            pixels = new global::Ferrite.Color32[raw.Length];
            for (var y = 0; y < height; y++)
            {
                global::System.Array.Copy(raw, (height - 1 - y) * width, pixels, y * width, width);
            }
        }
        finally
        {
            global::Ferrite.Object.Destroy(texture);
        }
    }

    public void RotateFlip(RotateFlipType type)
    {
        var value = (int)type;
        for (var turn = 0; turn < (value & 3); turn++)
        {
            var rotated = new global::Ferrite.Color32[pixels.Length];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    rotated[x * height + (height - 1 - y)] = pixels[y * width + x];
                }
            }

            pixels = rotated;
            var swap = width;
            width = height;
            height = swap;
        }

        if (value >= 4)
        {
            for (var y = 0; y < height; y++)
            {
                global::System.Array.Reverse(pixels, y * width, width);
            }
        }
    }
}

public sealed class Bitmap : Image
{
    public Bitmap(int width, int height) : this(width, height, PixelFormat.Format32bppArgb)
    {
    }

    public Bitmap(int width, int height, PixelFormat format)
    {
        this.width = width;
        this.height = height;
        pixels = new global::Ferrite.Color32[width * height];

        if (format == PixelFormat.Format24bppRgb || format == PixelFormat.Format32bppRgb)
        {
            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new global::Ferrite.Color32(0, 0, 0, 255);
            }
        }
    }

    public Bitmap(global::System.IO.Stream stream)
    {
        if (stream.CanSeek)
        {
            stream.Position = 0;
        }

        using (var copy = new global::System.IO.MemoryStream())
        {
            stream.CopyTo(copy);
            Decode(copy.ToArray());
        }
    }

    public Bitmap(string filename)
    {
        Decode(global::System.IO.File.ReadAllBytes(filename));
    }

    public Bitmap(Image original) : this(original, original.Width, original.Height)
    {
    }

    public Bitmap(Image original, int width, int height) : this(width, height)
    {
        using (var graphics = Graphics.FromImage(this))
        {
            graphics.DrawImage(original, new global::System.Drawing.Rectangle(0, 0, width, height));
        }
    }

    public global::System.Drawing.Color GetPixel(int x, int y)
    {
        var c = pixels[y * width + x];
        return global::System.Drawing.Color.FromArgb(c.a, c.r, c.g, c.b);
    }

    public void SetPixel(int x, int y, global::System.Drawing.Color color)
    {
        pixels[y * width + x] = new global::Ferrite.Color32(color.R, color.G, color.B, color.A);
    }
}

public sealed class Graphics : global::System.IDisposable
{
    private readonly Image _target;

    private Graphics(Image target)
    {
        _target = target;
    }

    public CompositingMode CompositingMode { get; set; }
    public CompositingQuality CompositingQuality { get; set; }
    public InterpolationMode InterpolationMode { get; set; }
    public SmoothingMode SmoothingMode { get; set; }
    public PixelOffsetMode PixelOffsetMode { get; set; }

    public static Graphics FromImage(Image image)
    {
        return new Graphics(image);
    }

    public void Dispose()
    {
    }

    public void Clear(global::System.Drawing.Color color)
    {
        var c = ToColor32(color);
        for (var i = 0; i < _target.pixels.Length; i++)
        {
            _target.pixels[i] = c;
        }
    }

    public void DrawImage(Image image, int x, int y)
    {
        DrawImage(image, new global::System.Drawing.Rectangle(x, y, image.Width, image.Height));
    }

    public void DrawImage(Image image, int x, int y, int width, int height)
    {
        DrawImage(image, new global::System.Drawing.Rectangle(x, y, width, height));
    }

    public void DrawImage(Image image, global::System.Drawing.Rectangle destRect)
    {
        DrawImage(image, destRect, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, null);
    }

    public void DrawImage(Image image, global::System.Drawing.Rectangle destRect, int srcX, int srcY, int srcWidth, int srcHeight, GraphicsUnit srcUnit, ImageAttributes imageAttr)
    {
        if (destRect.Width <= 0 || destRect.Height <= 0 || srcWidth <= 0 || srcHeight <= 0 || image.width <= 0 || image.height <= 0)
        {
            return;
        }

        for (var dy = 0; dy < destRect.Height; dy++)
        {
            var sy = srcY + (dy + 0.5f) * srcHeight / destRect.Height - 0.5f;
            for (var dx = 0; dx < destRect.Width; dx++)
            {
                var sx = srcX + (dx + 0.5f) * srcWidth / destRect.Width - 0.5f;
                Blend(destRect.X + dx, destRect.Y + dy, Sample(image, sx, sy, srcX, srcY, srcWidth, srcHeight));
            }
        }
    }

    public void FillEllipse(Brush brush, int x, int y, int width, int height)
    {
        FillEllipse(brush, (float)x, (float)y, (float)width, (float)height);
    }

    public void FillEllipse(Brush brush, float x, float y, float width, float height)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var c = ToColor32(brush.FillColor);
        var rx = width / 2f;
        var ry = height / 2f;
        var cx = x + rx;
        var cy = y + ry;

        for (var py = (int)global::System.Math.Floor(y); py < (int)global::System.Math.Ceiling(y + height); py++)
        {
            for (var px = (int)global::System.Math.Floor(x); px < (int)global::System.Math.Ceiling(x + width); px++)
            {
                var nx = (px + 0.5f - cx) / rx;
                var ny = (py + 0.5f - cy) / ry;
                if (nx * nx + ny * ny <= 1f)
                {
                    Blend(px, py, c);
                }
            }
        }
    }

    public void FillRectangle(Brush brush, int x, int y, int width, int height)
    {
        var c = ToColor32(brush.FillColor);
        for (var py = y; py < y + height; py++)
        {
            for (var px = x; px < x + width; px++)
            {
                Blend(px, py, c);
            }
        }
    }

    private static global::Ferrite.Color32 ToColor32(global::System.Drawing.Color color)
    {
        return new global::Ferrite.Color32(color.R, color.G, color.B, color.A);
    }

    private static global::Ferrite.Color32 Sample(Image image, float x, float y, int minX, int minY, int w, int h)
    {
        var maxX = global::System.Math.Min(minX + w, image.width) - 1;
        var maxY = global::System.Math.Min(minY + h, image.height) - 1;
        minX = global::System.Math.Max(minX, 0);
        minY = global::System.Math.Max(minY, 0);
        x = global::System.Math.Max(minX, global::System.Math.Min(maxX, x));
        y = global::System.Math.Max(minY, global::System.Math.Min(maxY, y));

        var x0 = (int)x;
        var y0 = (int)y;
        var x1 = global::System.Math.Min(x0 + 1, maxX);
        var y1 = global::System.Math.Min(y0 + 1, maxY);
        var fx = x - x0;
        var fy = y - y0;

        var a = image.pixels[y0 * image.width + x0];
        var b = image.pixels[y0 * image.width + x1];
        var c = image.pixels[y1 * image.width + x0];
        var d = image.pixels[y1 * image.width + x1];

        return new global::Ferrite.Color32(
            Lerp(a.r, b.r, c.r, d.r, fx, fy),
            Lerp(a.g, b.g, c.g, d.g, fx, fy),
            Lerp(a.b, b.b, c.b, d.b, fx, fy),
            Lerp(a.a, b.a, c.a, d.a, fx, fy));
    }

    private static byte Lerp(byte a, byte b, byte c, byte d, float fx, float fy)
    {
        var top = a + (b - a) * fx;
        var bottom = c + (d - c) * fx;
        return (byte)global::System.Math.Max(0, global::System.Math.Min(255, (int)global::System.Math.Round(top + (bottom - top) * fy)));
    }

    private void Blend(int x, int y, global::Ferrite.Color32 source)
    {
        if (x < 0 || y < 0 || x >= _target.width || y >= _target.height)
        {
            return;
        }

        var i = y * _target.width + x;
        if (CompositingMode == CompositingMode.SourceCopy || source.a == 255)
        {
            _target.pixels[i] = source;
            return;
        }

        var target = _target.pixels[i];
        var sa = source.a / 255f;
        var da = target.a / 255f * (1f - sa);
        var oa = sa + da;
        if (oa <= 0f)
        {
            _target.pixels[i] = new global::Ferrite.Color32(0, 0, 0, 0);
            return;
        }

        _target.pixels[i] = new global::Ferrite.Color32(
            Mix(source.r, target.r, sa, da, oa),
            Mix(source.g, target.g, sa, da, oa),
            Mix(source.b, target.b, sa, da, oa),
            (byte)global::System.Math.Round(oa * 255f));
    }

    private static byte Mix(byte s, byte t, float sa, float da, float oa)
    {
        return (byte)global::System.Math.Max(0, global::System.Math.Min(255, (int)global::System.Math.Round((s * sa + t * da) / oa)));
    }
}
