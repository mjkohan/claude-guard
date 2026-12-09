using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ClaudeGuard;

/// <summary>Tray icons drawn at runtime: a small shield in green, amber or red.</summary>
internal static class Icons
{
    public static readonly Icon Ok = Make(Color.FromArgb(46, 160, 67));
    public static readonly Icon Unknown = Make(Color.FromArgb(212, 160, 23));
    public static readonly Icon Bad = Make(Color.FromArgb(207, 34, 46));

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    private static Icon Make(Color fill)
    {
        const int s = 32;
        using var bmp = new Bitmap(s, s);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = new GraphicsPath();
            // Shield outline
            path.AddLine(16, 2, 29, 7);
            path.AddBezier(29, 7, 29, 20, 24, 26, 16, 30);
            path.AddBezier(16, 30, 8, 26, 3, 20, 3, 7);
            path.CloseFigure();
            using var brush = new SolidBrush(fill);
            using var pen = new Pen(Color.FromArgb(230, 255, 255, 255), 2f);
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }
        var h = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(h).Clone(); }
        finally { DestroyIcon(h); }
    }
}
