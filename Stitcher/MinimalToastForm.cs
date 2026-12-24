using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace Stitcher;

/// <summary>
/// Non-intrusive, theme-aware floating pill notification displayed above the Windows taskbar.
/// </summary>
public sealed class MinimalToastForm : Form
{
    private static MinimalToastForm? _currentToast;
    private readonly System.Windows.Forms.Timer _closeTimer;
    private readonly string _text;
    private readonly Action? _onClick;
    private readonly bool _isLightTheme;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE: prevents stealing focus from active windows
            cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW: hides the toast from Alt+Tab switcher
            return cp;
        }
    }

    private MinimalToastForm(string text, Action? onClick)
    {
        _text = text;
        _onClick = onClick;
        _isLightTheme = IsSystemLightTheme();

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        Cursor = onClick is not null ? Cursors.Hand : Cursors.Default;

        // Calculate exact pill dimensions based on rendered text width
        using var font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        Size textSize = TextRenderer.MeasureText(text, font);
        Width = textSize.Width + 28;
        Height = 34;

        // Position at the bottom-right corner just above the taskbar
        var workArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        Location = new Point(workArea.Right - Width - 14, workArea.Bottom - Height - 14);

        // Apply smooth rounded corners window region
        using var path = CreateRoundedRect(new Rectangle(0, 0, Width, Height), 8);
        Region = new Region(path);

        Click += (_, _) =>
        {
            _onClick?.Invoke();
            CloseToast();
        };

        _closeTimer = new System.Windows.Forms.Timer { Interval = 3100 };
        _closeTimer.Tick += (_, _) => CloseToast();
        _closeTimer.Start();
    }

    /// <summary>
    /// Displays a toast notification, replacing any currently visible toast.
    /// </summary>
    public static void ShowToast(string text, Action? onClick = null)
    {
        _currentToast?.CloseToast();
        _currentToast = new MinimalToastForm(text, onClick);
        _currentToast.Show();
    }

    private void CloseToast()
    {
        _closeTimer.Stop();
        _closeTimer.Dispose();
        if (_currentToast == this)
            _currentToast = null;
        Close();
        Dispose();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Color bgColor = _isLightTheme ? Color.FromArgb(248, 249, 251) : Color.FromArgb(32, 34, 38);
        Color borderColor = _isLightTheme ? Color.FromArgb(210, 214, 220) : Color.FromArgb(62, 66, 74);
        Color textColor = _isLightTheme ? Color.FromArgb(28, 32, 38) : Color.FromArgb(236, 240, 245);

        using var bgBrush = new SolidBrush(bgColor);
        using var borderPen = new Pen(borderColor, 1f);
        using var path = CreateRoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), 8);

        g.FillPath(bgBrush, path);
        g.DrawPath(borderPen, path);

        using var font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        TextRenderer.DrawText(
            g,
            _text,
            font,
            new Rectangle(0, 0, Width, Height),
            textColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
        );
    }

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

    private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
