using System.Drawing.Drawing2D;

namespace LumiaSecondScreen;

internal static class UiTheme
{
    public static readonly Color Background = Color.FromArgb(8, 13, 24);
    public static readonly Color Card = Color.FromArgb(17, 26, 43);
    public static readonly Color CardBorder = Color.FromArgb(35, 49, 72);
    public static readonly Color Input = Color.FromArgb(10, 18, 31);
    public static readonly Color Text = Color.FromArgb(235, 243, 255);
    public static readonly Color Muted = Color.FromArgb(132, 153, 178);
    public static readonly Color Dim = Color.FromArgb(94, 114, 138);
    public static readonly Color Accent = Color.FromArgb(34, 211, 238);
    public static readonly Color AccentDark = Color.FromArgb(8, 145, 178);
    public static readonly Color AccentText = Color.FromArgb(8, 31, 43);
    public static readonly Color Success = Color.FromArgb(52, 211, 153);
    public static readonly Color SuccessBack = Color.FromArgb(15, 53, 48);
    public static readonly Color Warning = Color.FromArgb(251, 191, 36);
    public static readonly Color InfoBack = Color.FromArgb(18, 47, 67);
    public static readonly Color StoppedBack = Color.FromArgb(37, 45, 60);
    public static readonly Color Preview = Color.FromArgb(5, 9, 18);
    public static readonly Color Divider = Color.FromArgb(29, 42, 62);

    public static Font Font(float size, FontStyle style = FontStyle.Regular) =>
        new("Microsoft YaHei UI", size, style, GraphicsUnit.Point);

    public static Button MakeButton(string text, bool accent = false, bool small = false)
    {
        var button = new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = accent ? Accent : Color.FromArgb(25, 39, 61),
            ForeColor = accent ? AccentText : Text,
            Font = Font(small ? 9f : 10f, accent ? FontStyle.Bold : FontStyle.Regular),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
            TabStop = true,
        };
        button.FlatAppearance.BorderSize = accent ? 0 : 1;
        button.FlatAppearance.BorderColor = Color.FromArgb(52, 73, 103);
        button.FlatAppearance.MouseOverBackColor = accent ? Color.FromArgb(103, 232, 249) : Color.FromArgb(34, 54, 82);
        button.FlatAppearance.MouseDownBackColor = accent ? Color.FromArgb(6, 170, 200) : Color.FromArgb(23, 39, 60);
        return button;
    }
}

internal sealed class CardPanel : Panel
{
    public CardPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = UiTheme.Card;
        Margin = Padding.Empty;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = RoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), 16);
        using var brush = new SolidBrush(BackColor);
        using var pen = new Pen(UiTheme.CardBorder, 1f);
        g.FillPath(brush, path);
        g.DrawPath(pen, path);
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        int diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class TagLabel : Label
{
    public int Radius = 12;
    public Color BorderColor = Color.Transparent;

    public TagLabel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        AutoSize = false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = new GraphicsPath();
        int d = Radius * 2;
        var b = new Rectangle(0, 0, Width - 1, Height - 1);
        path.AddArc(b.X, b.Y, d, d, 180, 90);
        path.AddArc(b.Right - d, b.Y, d, d, 270, 90);
        path.AddArc(b.Right - d, b.Bottom - d, d, d, 0, 90);
        path.AddArc(b.X, b.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        using var fill = new SolidBrush(BackColor);
        g.FillPath(fill, path);
        if (BorderColor != Color.Transparent)
        {
            using var pen = new Pen(BorderColor, 1f);
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, Text, Font, b, ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}
