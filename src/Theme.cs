using System.Drawing.Drawing2D;
using System.Globalization;
using System.Media;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PlexBackupApp;

/// <summary>Dark or light, as Windows' own setting for apps (Settings, Personalisation, Colours), changing with it while
/// the app's open. Light is Windows' ordinary look, untouched; a high contrast theme is left to Windows too.</summary>
static class Theme
{
    public static bool Dark { get; private set; } = Ask();

    public static readonly Color Back = Color.FromArgb(32, 32, 32), Field = Color.FromArgb(45, 45, 45), Raised = Color.FromArgb(58, 58, 58),
        Hover = Color.FromArgb(70, 70, 70), Line = Color.FromArgb(95, 95, 95), Words = Color.FromArgb(240, 240, 240), Faint = Color.FromArgb(125, 125, 125),
        Picked = Color.FromArgb(92, 66, 12), Accent = Color.FromArgb(229, 160, 13);     // (StormAmp's orange)
    public static Color Good => Dark ? Color.FromArgb(108, 203, 127) : Color.FromArgb(20, 115, 50);
    public static Color Bad => Dark ? Color.FromArgb(255, 153, 120) : Color.FromArgb(175, 50, 20);
    public static Color Quiet => Dark ? Color.FromArgb(170, 170, 170) : SystemColors.GrayText;

    static readonly List<Form> forms = new();
    static readonly HashSet<Control> hooked = new();
    static readonly List<ContextMenuStrip> menus = new();

    [DllImport("uxtheme", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string ids);
    [DllImport("uxtheme", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
    [DllImport("uxtheme", EntryPoint = "#136")] static extern void FlushMenuThemes();
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int what, ref int value, int size);
    [DllImport("user32")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);

    static bool Ask()
    {
        if (SystemInformation.HighContrast) return false;
        if (Env.Theme != null) return Env.Theme == "dark";
        try { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return k?.GetValue("AppsUseLightTheme") is int and 0; }
        catch (Exception) { return false; }
    }

    /// <summary>Lets Windows' own parts (scroll bars, the folder window) go dark. Not documented, so it may not be there.</summary>
    static void Allow() { try { SetPreferredAppMode(Env.Theme == null ? 1 : Dark ? 2 : 3); FlushMenuThemes(); } catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { } }

    /// <summary>Once, at the start.</summary>
    public static void Watch(Control ui)
    {
        Allow();
        SystemEvents.UserPreferenceChanged += (_, _) => { try { ui.BeginInvoke(Look); } catch (InvalidOperationException) { } };
    }

    public static event Action Changed;

    static void Look()
    {
        bool now = Ask();
        if (now == Dark) return;
        Dark = now;
        Allow();
        forms.RemoveAll(f => f.IsDisposed);
        foreach (var f in forms.ToList()) Paint(f);
        foreach (var m in menus) Paint(m);
        Changed?.Invoke();
    }

    /// <summary>A window, once everything's in it.</summary>
    public static void On(Form f)
    {
        forms.Add(f);
        f.Disposed += (_, _) => forms.Remove(f);
        f.HandleCreated += (_, _) => Title(f);
        Paint(f);
    }

    public static void On(ContextMenuStrip m) { menus.Add(m); Paint(m); }

    static void Paint(ContextMenuStrip m)
    {
        m.Renderer = Dark ? new DarkMenu() : null;
        if (!Dark) m.RenderMode = ToolStripRenderMode.ManagerRenderMode;
        m.BackColor = Dark ? Field : Color.Empty;
    }

    static void Title(Form f)
    {
        int on = Dark ? 1 : 0;
        if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref on, 4);
    }

    static void Paint(Form f)
    {
        f.BackColor = Dark ? Back : Color.Empty;
        f.ForeColor = Dark ? Words : Color.Empty;
        if (f.IsHandleCreated) Title(f);
        foreach (Control c in f.Controls) Dress(c);
        f.Invalidate(true);
    }

    /// <summary>Windows' own dark look for a control's frame and scroll bars.</summary>
    static void Native(Control c, string dark)
    {
        void Do() => SetWindowTheme(c.Handle, Dark ? dark : null, null);
        if (hooked.Add(c)) { c.HandleCreated += (_, _) => Do(); c.Disposed += (_, _) => hooked.Remove(c); }
        if (c.IsHandleCreated) Do();
    }

    /// <summary>Draws over a control after it has drawn itself; only when dark.</summary>
    static void Over(Control c, Action<Graphics> draw)
    {
        if (!hooked.Add(c)) return;
        c.Paint += (_, e) => { if (Dark) draw(e.Graphics); };
        c.EnabledChanged += (_, _) => c.Invalidate();
        c.Disposed += (_, _) => hooked.Remove(c);
    }

    static void Colours(Control c, Color back) { c.BackColor = Dark ? back : Color.Empty; c.ForeColor = Dark ? Words : Color.Empty; }

    public static void Dress(Control c)
    {
        switch (c)
        {
            case Label l: if (l.Tag as string == "quiet") l.ForeColor = Quiet; break;
            case Button b: Over(b, g => Draw(b, g)); break;
            case CheckBox k: Over(k, g => Draw(k, k.Checked, false, g)); break;
            case RadioButton r: Over(r, g => Draw(r, r.Checked, true, g)); break;
            case TextBox t:
                Colours(t, Field);
                if (!Dark && t.ReadOnly) t.BackColor = SystemColors.Window;
                if (t.Multiline) t.BorderStyle = Dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D;
                Native(t, t.Multiline ? "DarkMode_Explorer" : "DarkMode_CFD");
                break;
            case ComboBox m: Colours(m, Field); Native(m, "DarkMode_CFD"); break;
            case NumericUpDown n:
                Colours(n, Field);
                n.BorderStyle = Dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D;
                Over(n.Controls[0], g => Arrows(n.Controls[0], n.Enabled, g));
                return;
            case CheckedListBox x: Colours(x, Field); x.BorderStyle = Dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D; Native(x, "DarkMode_Explorer"); break;
            case ListView v: Dress(v); break;
            case DataGridView d: Dress(d); return;
            case TabPage p: p.BackColor = Dark ? Back : Color.Empty; p.UseVisualStyleBackColor = !Dark; break;
            case ScrollableControl s when s.AutoScroll: Native(s, "DarkMode_Explorer"); break;
        }
        foreach (Control i in c.Controls) Dress(i);
    }

    static void Dress(ListView v)
    {
        Colours(v, Field);
        v.BorderStyle = Dark ? BorderStyle.FixedSingle : BorderStyle.Fixed3D;
        Native(v, "DarkMode_ItemsView");
        void Header() { IntPtr h = SendMessage(v.Handle, 0x101F, 0, 0); if (h != IntPtr.Zero) SetWindowTheme(h, Dark ? "DarkMode_ItemsView" : null, null); }
        if (v.Tag == null)
        {
            v.Tag = "dressed";
            v.HandleCreated += (_, _) => Header();
            // (drawn here: Windows has no dark words for the headings, and can't be relied on for a picked row's)
            v.DrawSubItem += (_, e) =>
            {
                using var b = new SolidBrush(!e.Item.Selected ? Field : v.Focused ? Picked : Hover);
                e.Graphics.FillRectangle(b, e.Bounds);
                var r = e.Bounds; r.Inflate(-6, 0);
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, v.Font, r, Words, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
            v.DrawColumnHeader += (_, e) =>
            {
                using var b = new SolidBrush(Raised); using var p = new Pen(Line);
                e.Graphics.FillRectangle(b, e.Bounds);
                e.Graphics.DrawLine(p, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 5);
                var r = e.Bounds; r.Inflate(-6, 0);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, v.Font, r, Words, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
        }
        v.OwnerDraw = Dark;
        if (v.IsHandleCreated) Header();
    }

    static void Dress(DataGridView d)
    {
        d.EnableHeadersVisualStyles = !Dark;
        d.BackgroundColor = Dark ? Field : SystemColors.Window;
        d.GridColor = Dark ? Line : SystemColors.ControlDark;
        d.BorderStyle = BorderStyle.FixedSingle;
        d.ColumnHeadersBorderStyle = Dark ? DataGridViewHeaderBorderStyle.Single : DataGridViewHeaderBorderStyle.Raised;
        var (cell, head) = (d.DefaultCellStyle, d.ColumnHeadersDefaultCellStyle);
        cell.BackColor = Dark ? Field : SystemColors.Window; cell.ForeColor = Dark ? Words : SystemColors.ControlText;
        cell.SelectionBackColor = Dark ? Picked : SystemColors.Highlight; cell.SelectionForeColor = Dark ? Words : SystemColors.HighlightText;
        head.BackColor = head.SelectionBackColor = Dark ? Raised : SystemColors.Control; head.ForeColor = head.SelectionForeColor = Dark ? Words : SystemColors.WindowText;
        foreach (Control c in d.Controls) if (c is ScrollBar) Native(c, "DarkMode_Explorer");
        if (hooked.Add(d))
        {
            d.Disposed += (_, _) => hooked.Remove(d);
            d.CellPainting += (_, e) =>
            {
                if (!Dark || e.RowIndex < 0 || d.Columns[e.ColumnIndex] is not DataGridViewComboBoxColumn) return;
                bool on = (e.State & DataGridViewElementStates.Selected) != 0;
                e.PaintBackground(e.CellBounds, on);
                int w = S(d, 22);
                var r = new Rectangle(e.CellBounds.X + 2, e.CellBounds.Y, e.CellBounds.Width - w - 2, e.CellBounds.Height);
                TextRenderer.DrawText(e.Graphics, e.FormattedValue as string, e.CellStyle.Font, r, Words, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                float x = e.CellBounds.Right - w / 2f, y = e.CellBounds.Y + e.CellBounds.Height / 2f, s = S(d, 4);
                using var p = new Pen(Words, 1.2f * d.DeviceDpi / 96);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.DrawLines(p, new PointF[] { new(x - s, y - s / 2), new(x, y + s / 2), new(x + s, y - s / 2) });
                e.Handled = true;
            };
            d.EditingControlShowing += (_, e) => Colours(e.Control, Field);
        }
    }

    // ---- what Windows has no dark look for
    static int S(Control c, int n) => n * c.DeviceDpi / 96;

    public static GraphicsPath Round(Rectangle r, int by)
    {
        var p = new GraphicsPath();
        by *= 2;
        p.AddArc(r.X, r.Y, by, by, 180, 90); p.AddArc(r.Right - by, r.Y, by, by, 270, 90);
        p.AddArc(r.Right - by, r.Bottom - by, by, by, 0, 90); p.AddArc(r.X, r.Bottom - by, by, by, 90, 90);
        p.CloseFigure();
        return p;
    }

    static bool Under(Control c) => c.Enabled && c.ClientRectangle.Contains(c.PointToClient(Control.MousePosition));

    static void Draw(Button b, Graphics g)
    {
        g.Clear(b.Parent?.BackColor ?? Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = b.ClientRectangle; r.Inflate(-1, -1); r.Width--; r.Height--;
        bool over = Under(b), down = over && b.Capture;
        using var path = Round(r, S(b, 4));
        using var fill = new SolidBrush(!b.Enabled ? Back : down ? Field : over ? Hover : Raised);
        using var edge = new Pen(!b.Enabled ? Raised : b.Focused ? Accent : Line);
        g.FillPath(fill, path);
        g.DrawPath(edge, path);
        TextRenderer.DrawText(g, b.Text, b.Font, b.ClientRectangle, b.Enabled ? Words : Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }

    static void Draw(ButtonBase c, bool on, bool round, Graphics g)
    {
        g.Clear(c.Parent?.BackColor ?? Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int size = S(c, 13);
        var box = new Rectangle(0, (c.Height - size) / 2, size, size);
        using (var path = new GraphicsPath())
        {
            if (round) path.AddEllipse(box); else path.AddPath(Round(box, S(c, 2)), false);
            using var fill = new SolidBrush(on ? c.Enabled ? Accent : Faint : Under(c) ? Hover : Field);
            using var edge = new Pen(on && c.Enabled ? Accent : c.Enabled ? Color.FromArgb(150, 150, 150) : Line);
            g.FillPath(fill, path);
            g.DrawPath(edge, path);
        }
        if (on && round) { int d = S(c, 4); using var dot = new SolidBrush(Back); g.FillEllipse(dot, Rectangle.Inflate(box, -d, -d)); }
        else if (on)
        {
            using var tick = new Pen(Back, 1.8f * c.DeviceDpi / 96);
            PointF At(float x, float y) => new(box.X + x * size, box.Y + y * size);
            g.DrawLines(tick, new[] { At(.22f, .52f), At(.42f, .72f), At(.78f, .30f) });
        }
        g.SmoothingMode = SmoothingMode.Default;
        var words = new Rectangle(size + S(c, 3), 0, c.Width - size - S(c, 3), c.Height);
        TextRenderer.DrawText(g, c.Text, c.Font, words, c.Enabled ? Words : Faint, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        if (c.Focused && FocusShown(c)) ControlPaint.DrawFocusRectangle(g, words, Words, Back);
    }

    static bool FocusShown(Control c) => (SendMessage(c.Handle, 0x129, 0, 0) & 1) == 0;      // (as Windows: once the keyboard's used)

    static void Arrows(Control c, bool enabled, Graphics g)
    {
        using var back = new SolidBrush(Raised); using var fill = new SolidBrush(enabled ? Words : Faint);
        g.FillRectangle(back, c.ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float x = c.Width / 2f, q = c.Height / 4f, s = S(c, 3);
        g.FillPolygon(fill, new PointF[] { new(x - s, q + s / 2), new(x + s, q + s / 2), new(x, q - s / 2) });
        g.FillPolygon(fill, new PointF[] { new(x - s, 3 * q - s / 2), new(x + s, 3 * q - s / 2), new(x, 3 * q + s / 2) });
    }

    class DarkColours : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Field;
        public override Color ImageMarginGradientBegin => Field;
        public override Color ImageMarginGradientMiddle => Field;
        public override Color ImageMarginGradientEnd => Field;
        public override Color MenuBorder => Line;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Field;
    }

    class DarkMenu : ToolStripProfessionalRenderer
    {
        public DarkMenu() : base(new DarkColours()) { }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) => TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, e.Item.Enabled ? Words : Faint, e.TextFormat);
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) { if (e.Item.Enabled) base.OnRenderMenuItemBackground(e); }
    }
}

/// <summary>Tabs that can be dark: Windows' own when light.</summary>
class Tabs : TabControl
{
    [StructLayout(LayoutKind.Sequential)] struct PAINT { public IntPtr hdc; public int erase, l, t, r, b, restore, update; public long a1, a2, a3, a4; }
    [DllImport("user32")] static extern IntPtr BeginPaint(IntPtr h, out PAINT p);
    [DllImport("user32")] static extern bool EndPaint(IntPtr h, ref PAINT p);

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int l, t, r, b; }
    [DllImport("user32")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, out RECT r);
    /// <summary>GetTabRect, but never making the window again if it's just gone.</summary>
    static Rectangle Where(IntPtr h, int tab) { SendMessage(h, 0x130A, tab, out var r); return Rectangle.FromLTRB(r.l, r.t, r.r, r.b); }

    protected override void WndProc(ref Message m)
    {
        if (Theme.Dark && m.Msg == 0x14) { m.Result = 1; return; }          // WM_ERASEBKGND
        // (not while the window's going: asking for its handle then would make it again)
        if (Theme.Dark && m.Msg == 0xF && IsHandleCreated && !Disposing && !IsDisposed)      // WM_PAINT
        {
            var hdc = BeginPaint(m.HWnd, out var p);
            try { using var g = Graphics.FromHdc(hdc); Draw(g, m.HWnd); } finally { EndPaint(m.HWnd, ref p); }
            m.Result = 0;
            return;
        }
        base.WndProc(ref m);
    }

    void Draw(Graphics to, IntPtr h)
    {
        if (Width <= 0 || Height <= 0) return;
        using var buffer = BufferedGraphicsManager.Current.Allocate(to, ClientRectangle);
        var g = buffer.Graphics;
        g.Clear(Theme.Back);
        using var line = new Pen(Theme.Raised);
        if (TabCount > 0) g.DrawLine(line, 0, Where(h, 0).Bottom, Width, Where(h, 0).Bottom);
        for (int i = 0; i < TabCount; i++)
        {
            var r = Where(h, i);
            bool on = i == SelectedIndex;
            TextRenderer.DrawText(g, TabPages[i].Text, Font, r, on ? Theme.Words : Theme.Quiet, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (on) { using var b = new SolidBrush(Theme.Accent); g.FillRectangle(b, r.X + 6, r.Bottom - 2, r.Width - 12, 3); }
            if (on && Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(r, -4, -4), Theme.Words, Theme.Back);
        }
        buffer.Render();
    }

    protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); if (Theme.Dark) Invalidate(); }
}

/// <summary>A progress bar (Windows' own can't be dark). Value out of 1000, or Busy when there's no telling.</summary>
class Bar : Control
{
    readonly System.Windows.Forms.Timer tick = new() { Interval = 30 };
    int value, at;
    bool busy;
    public Bar() { DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true); TabStop = false; AccessibleRole = AccessibleRole.ProgressBar; tick.Tick += (_, _) => { if (Visible) { at = (at + 12) % 1300; Invalidate(); } }; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public int Value { set { if (this.value != value) { this.value = value; Invalidate(); } } }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public bool Busy { set { if (busy != value) { busy = value; tick.Enabled = value; Invalidate(); } } }
    protected override void Dispose(bool disposing) { if (disposing) tick.Dispose(); base.Dispose(disposing); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using var track = new SolidBrush(Theme.Dark ? Theme.Raised : Color.FromArgb(225, 225, 225));
        using var fill = new SolidBrush(Theme.Dark ? Theme.Accent : Color.FromArgb(199, 119, 0));
        g.FillRectangle(track, ClientRectangle);
        if (busy) g.FillRectangle(fill, Width * (at - 300) / 1000, 0, Width * 300 / 1000, Height);
        else g.FillRectangle(fill, 0, 0, (int)((long)Width * value / 1000), Height);
    }
}

/// <summary>A time of day, in minutes: the arrows go by quarter hours, and any time can be typed.</summary>
class TimeBox : NumericUpDown
{
    public TimeBox() { Minimum = 0; Maximum = 1439; }
    public override void UpButton() => Go(((int)Value / 15 + 1) * 15 % 1440);
    public override void DownButton() => Go((((int)Value + 14) / 15 * 15 - 15 + 1440) % 1440);
    void Go(int to) { if (UserEdit) ParseEditText(); Value = to; }

    protected override void UpdateEditText()
    {
        if (UserEdit) ParseEditText();
        ChangingText = true;
        Text = DateTime.Today.AddMinutes((double)Value).ToString("h:mm tt", CultureInfo.CurrentCulture);
    }

    protected new void ParseEditText() { UserEdit = false; if (Read(Text) is int m) Value = m; }
    protected override void ValidateEditText() { ParseEditText(); UpdateEditText(); }
    protected override void OnTextBoxKeyPress(object source, KeyPressEventArgs e) { }       // (letters too: am and pm)

    /// <summary>"5", "5:30 pm", "17:30", "5.30pm" in minutes; null for anything else.</summary>
    public static int? Read(string s)
    {
        s = s.Trim().Replace('.', ':');
        if (int.TryParse(s, out int h)) return h is >= 0 and < 24 ? h * 60 : null;
        foreach (var c in new[] { CultureInfo.CurrentCulture, CultureInfo.InvariantCulture })
            if (DateTime.TryParseExact(s, new[] { "h:mm tt", "h:mmtt", "h tt", "htt", "H:mm" }, c, DateTimeStyles.AllowWhiteSpaces, out var d)) return d.Hour * 60 + d.Minute;
        return null;
    }
}

/// <summary>A message: Windows' own when light, one like it when dark (Windows' can't be).</summary>
static class Msg
{
    public static DialogResult Show(IWin32Window owner, string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton first = MessageBoxDefaultButton.Button1)
    {
        if (!Theme.Dark) return MessageBox.Show(owner, text, title, buttons, icon, first);
        using var d = Make(text, title, buttons, icon, first, owner != null);
        (icon switch { MessageBoxIcon.Warning => SystemSounds.Exclamation, MessageBoxIcon.Question => SystemSounds.Question, _ => SystemSounds.Asterisk }).Play();
        return d.ShowDialog(owner);
    }

    /// <summary>A question with answers of its own. Which was pressed, from 0: the last one when it's closed.</summary>
    public static int Ask(IWin32Window owner, string text, string title, int first, params string[] answers)
    {
        using var d = Make(text, title, MessageBoxButtons.OK, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1, owner != null, answers, first);
        SystemSounds.Question.Play();
        d.ShowDialog(owner);
        return d.Tag is int n ? n : answers.Length - 1;
    }

    public static Form Make(string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton first, bool owned, string[] answers = null, int start = 0)
    {
        var d = new Form
        {
            Text = title, Font = new Font("Segoe UI", 9.5f), AutoScaleMode = AutoScaleMode.Font, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowIcon = false, ShowInTaskbar = !owned,
            StartPosition = owned ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(16), KeyPreview = true
        };
        var all = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Location = new Point(16, 16) };
        var picture = (icon switch { MessageBoxIcon.Warning => SystemIcons.Warning, MessageBoxIcon.Question => SystemIcons.Question, _ => SystemIcons.Information }).ToBitmap();
        d.Disposed += (_, _) => picture.Dispose();
        all.Controls.Add(new PictureBox { Image = picture, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(32, 32), Margin = new Padding(0, 0, 14, 0) }, 0, 0);
        all.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(480, 0), MinimumSize = new Size(200, 32), UseMnemonic = false, Margin = new Padding(0, 4, 0, 14) }, 1, 0);
        var row = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        foreach (var (t, r) in answers?.Select(a => (a, DialogResult.None)).ToArray() ?? buttons switch
        {
            MessageBoxButtons.YesNo => new[] { ("Yes", DialogResult.Yes), ("No", DialogResult.No) },
            MessageBoxButtons.YesNoCancel => new[] { ("Yes", DialogResult.Yes), ("No", DialogResult.No), ("Cancel", DialogResult.Cancel) },
            _ => new[] { ("OK", DialogResult.OK) }
        }) row.Controls.Add(new Button { Text = t, DialogResult = r, AutoSize = true, MinimumSize = new Size(84, 0), Padding = new Padding(8, 3, 8, 3) });
        for (int i = 0; answers != null && i < answers.Length; i++) { int n = i; ((Button)row.Controls[i]).Click += (_, _) => { d.Tag = n; d.Close(); }; }
        all.Controls.Add(row, 0, 1);
        all.SetColumnSpan(row, 2);
        d.Controls.Add(all);
        d.CancelButton = (Button)row.Controls[^1];
        d.ActiveControl = row.Controls[answers != null ? start : first == MessageBoxDefaultButton.Button2 ? 1 : 0];
        d.KeyDown += (_, e) => { if (e.Control && e.KeyCode == Keys.C) { try { Clipboard.SetText(text); } catch (ExternalException) { } } };
        Theme.On(d);
        return d;
    }
}
