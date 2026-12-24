using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Stitcher;

/// <summary>
/// Procedurally renders vector-style system tray icons and multi-resolution .ico files
/// adapted to the current Windows light/dark theme.
/// </summary>
public static class TrayIconPainter
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static bool IsSystemLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("SystemUsesLightTheme") is int value)
                return value == 1;
        }
        catch { }
        return true;
    }

    public static Icon CreateIdleIcon()
    {
        bool isLight = IsSystemLightTheme();
        Color stroke = isLight ? Color.FromArgb(32, 36, 42) : Color.FromArgb(230, 234, 240);
        Color back = isLight ? Color.FromArgb(100, 108, 118) : Color.FromArgb(150, 158, 168);
        Color accent = isLight ? Color.FromArgb(37, 99, 235) : Color.FromArgb(125, 185, 250);
        return CreateIconFromBitmap(RenderBitmap(16, stroke, back, accent, sparkleAngle: 0f, sparkleScale: 1.0f));
    }

    public static Icon CreateSuccessIcon()
    {
        bool isLight = IsSystemLightTheme();
        Color color = isLight ? Color.FromArgb(13, 148, 102) : Color.FromArgb(110, 215, 165);
        return CreateIconFromBitmap(RenderBitmap(16, color, color, color, sparkleAngle: 0f, sparkleScale: 1.1f));
    }

    /// <summary>
    /// Generates animation frames for the rotating sparkle indicator during background processing.
    /// </summary>
    public static Icon[] CreateBusyFrames()
    {
        bool isLight = IsSystemLightTheme();
        Color color = isLight ? Color.FromArgb(217, 119, 6) : Color.FromArgb(245, 185, 85);
        return new[]
        {
            CreateIconFromBitmap(RenderBitmap(16, color, color, color, sparkleAngle: 0f, sparkleScale: 0.85f)),
            CreateIconFromBitmap(RenderBitmap(16, color, color, color, sparkleAngle: 22.5f, sparkleScale: 1.15f)),
            CreateIconFromBitmap(RenderBitmap(16, color, color, color, sparkleAngle: 45f, sparkleScale: 0.85f)),
            CreateIconFromBitmap(RenderBitmap(16, color, color, color, sparkleAngle: 67.5f, sparkleScale: 1.15f))
        };
    }

    /// <summary>
    /// Writes a multi-size (16x16 and 32x32) PNG-compressed Windows .ico file to disk.
    /// </summary>
    public static void EnsureAppIcoExists(string icoPath)
    {
        Color stroke = Color.FromArgb(32, 36, 42);
        Color back = Color.FromArgb(100, 108, 118);
        Color accent = Color.FromArgb(37, 99, 235);

        using var bmp16 = RenderBitmap(16, stroke, back, accent, 0f, 1.0f);
        using var bmp32 = RenderBitmap(32, stroke, back, accent, 0f, 1.0f);

        byte[] png16 = EncodePng(bmp16);
        byte[] png32 = EncodePng(bmp32);

        using var fs = new FileStream(icoPath, FileMode.Create, FileAccess.Write);
        using var bw = new BinaryWriter(fs);

        // ICO file header (6 bytes)
        bw.Write((short)0); // Reserved
        bw.Write((short)1); // Type: 1 = Icon
        bw.Write((short)2); // Image count

        int offset16 = 6 + 32;
        int offset32 = offset16 + png16.Length;

        WriteIconDirEntry(bw, 16, png16.Length, offset16);
        WriteIconDirEntry(bw, 32, png32.Length, offset32);

        bw.Write(png16);
        bw.Write(png32);
    }

    private static void WriteIconDirEntry(BinaryWriter bw, int size, int dataLength, int offset)
    {
        bw.Write((byte)size);
        bw.Write((byte)size);
        bw.Write((byte)0);
        bw.Write((byte)0);
        bw.Write((short)1);
        bw.Write((short)32);
        bw.Write(dataLength);
        bw.Write(offset);
    }

    private static byte[] EncodePng(Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static Icon CreateIconFromBitmap(Bitmap bmp)
    {
        using (bmp)
        {
            IntPtr hIcon = bmp.GetHicon();
            try
            {
                using var tempIcon = Icon.FromHandle(hIcon);
                return (Icon)tempIcon.Clone();
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }
    }

    private static Bitmap RenderBitmap(int size, Color strokeColor, Color backSheetColor, Color accentColor, float sparkleAngle, float sparkleScale)
    {
        float s = size / 16f;
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        // 1. Back document sheet (top-left L-shape outline)
        using var backPen = new Pen(backSheetColor, 1.35f * s);
        g.DrawLine(backPen, 1.5f * s, 11.5f * s, 1.5f * s, 1.5f * s);
        g.DrawLine(backPen, 1.5f * s, 1.5f * s, 10.0f * s, 1.5f * s);

        // 2. Front document sheet
        using var frontPen = new Pen(strokeColor, 1.45f * s);
        g.DrawRectangle(frontPen, 3.8f * s, 3.8f * s, 8.8f * s, 10.8f * s);

        // 3. Clean alpha cutout beneath the sparkle to prevent border overlap artifacts
        float cx = 12.0f * s;
        float cy = 12.0f * s;
        float rOuter = 4.1f * s * sparkleScale;

        g.CompositingMode = CompositingMode.SourceCopy;
        using (var clearBrush = new SolidBrush(Color.Transparent))
        {
            float clearRadius = rOuter * 0.85f;
            g.FillEllipse(clearBrush, cx - clearRadius, cy - clearRadius, clearRadius * 2, clearRadius * 2);
        }
        g.CompositingMode = CompositingMode.SourceOver;

        // 4. Four-point AI sparkle badge
        DrawSparkle(g, cx, cy, rOuter, sparkleAngle, accentColor);

        return bmp;
    }

    private static void DrawSparkle(Graphics g, float centerX, float centerY, float outerRadius, float angleDegrees, Color color)
    {
        float innerRadius = outerRadius * 0.28f;
        var points = new PointF[8];
        double baseRad = angleDegrees * Math.PI / 180.0;

        for (int i = 0; i < 8; i++)
        {
            double angle = baseRad + i * (Math.PI / 4.0);
            float r = (i % 2 == 0) ? outerRadius : innerRadius;
            points[i] = new PointF(
                centerX + (float)(Math.Cos(angle) * r),
                centerY + (float)(Math.Sin(angle) * r)
            );
        }

        using var fillBrush = new SolidBrush(color);
        g.FillPolygon(fillBrush, points);
    }
}
