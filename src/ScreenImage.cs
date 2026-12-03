using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ScreenTranslate;

internal sealed record EncodedImage(byte[] Bytes, string Extension, string ContentType)
{
    internal string Fingerprint => Convert.ToHexString(SHA256.HashData(Bytes));
}

internal static class ScreenImage
{
    private const uint SourceCopyWithLayeredWindows = 0x00CC0020 | 0x40000000;
    private const int UploadLimit = 990_000;
    private const int MaxSide = 2520;
    private static readonly ImageCodecInfo Jpeg = ImageCodecInfo.GetImageEncoders().First(codec => codec.MimeType == "image/jpeg");

    internal static Bitmap Capture(Rectangle region)
    {
        var bitmap = new Bitmap(region.Width, region.Height, PixelFormat.Format24bppRgb);
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            nint desktop = GetDC(0);
            if (desktop == 0)
                throw new Win32Exception();

            try
            {
                nint destination = graphics.GetHdc();
                try
                {
                    if (!BitBlt(destination, 0, 0, region.Width, region.Height, desktop, region.X, region.Y, SourceCopyWithLayeredWindows))
                        throw new Win32Exception();
                }
                finally
                {
                    graphics.ReleaseHdc(destination);
                }
            }
            finally
            {
                ReleaseDC(0, desktop);
            }

            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    internal static EncodedImage Encode(Bitmap source)
    {
        double scale = Math.Min(1, (double)MaxSide / Math.Max(source.Width, source.Height));
        using var originalSize = scale < 1 ? ScaleImage(source, scale) : null;
        Bitmap image = originalSize ?? source;
        using var buffer = new MemoryStream();
        image.Save(buffer, ImageFormat.Png);
        if (buffer.Length <= UploadLimit)
            return new EncodedImage(buffer.ToArray(), "png", "image/png");

        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(Encoder.Quality, 87L);
        for (double jpegScale = 1; ; jpegScale *= 0.75)
        {
            using var reduced = jpegScale < 1 ? ScaleImage(image, jpegScale) : null;
            buffer.SetLength(0);
            (reduced ?? image).Save(buffer, Jpeg, parameters);
            if (buffer.Length <= UploadLimit)
                return new EncodedImage(buffer.ToArray(), "jpg", "image/jpeg");
        }
    }

    private static Bitmap ScaleImage(Bitmap source, double scale)
    {
        var resized = new Bitmap(Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)), PixelFormat.Format24bppRgb);
        using var graphics = Graphics.FromImage(resized);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.DrawImage(source, new Rectangle(0, 0, resized.Width, resized.Height));
        return resized;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint deviceContext);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(nint destination, int x, int y, int width, int height, nint source, int sourceX, int sourceY, uint operation);
}
