using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using AMZ_Music_BitPerfect.Windows;
using Forms = System.Windows.Forms;
using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.App;

/// <summary>
/// The icon next to the clock: its colour is the state and the tooltip the song.
/// Left click opens the panel; right click, a short menu.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ContextMenuStrip _menu = new();
    private readonly Dictionary<OverallState, Icon> _icons;
    private readonly ActivityLog _activity;
    private readonly HashSet<string> _shownWarnings = [];
    private EngineStatus? _status;
    private OverallState _lastState = OverallState.Inactive;

    public TrayIcon(ActivityLog activity)
    {
        _activity = activity;
        _icons = new()
        {
            [OverallState.Inactive] = Dot(Color.FromArgb(140, 140, 140)),
            [OverallState.Ok] = Dot(Color.FromArgb(46, 160, 67)),
            [OverallState.Attention] = Dot(Color.FromArgb(214, 158, 46)),
            [OverallState.Problem] = Dot(Color.FromArgb(207, 34, 46)),
            [OverallState.Equalized] = Dot(Color.FromArgb(0, 120, 212)),   // blue: with EQ on purpose, not bit-perfect
        };
        _menu.Opening += (_, _) => BuildMenu();
        _icon = new Forms.NotifyIcon
        {
            Icon = _icons[OverallState.Inactive],
            Text = L.T("AMZ_Music_BitPerfect · iniciando", "AMZ_Music_BitPerfect · starting"),
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) PanelRequested?.Invoke();
        };
        _icon.BalloonTipClicked += (_, _) => PanelRequested?.Invoke();
    }

    public event Action? PanelRequested;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;

    public void Update(EngineStatus status)
    {
        _status = status;
        _icon.Icon = _icons[status.State];
        _icon.Text = Fit(Tooltip(status), 127);
        Notify(status);
        _lastState = status.State;
    }

    private static string Tooltip(EngineStatus s)
    {
        var song = s.Title.Length > 0 ? $"{s.Title}{(s.Artist.Length > 0 ? " – " + s.Artist : "")}\n" : "";
        return $"{song}{s.Headline}";
    }

    private void Notify(EngineStatus status)
    {
        // Each warning is shown once while it lasts; it can show again if it comes back.
        var texts = status.Warnings.Select(w => w.Text).ToHashSet();
        _shownWarnings.IntersectWith(texts);
        foreach (var warning in texts.Where(_shownWarnings.Add))
            _icon.ShowBalloonTip(6000, "AMZ_Music_BitPerfect", warning, Forms.ToolTipIcon.Warning);
        if (status.State == OverallState.Problem && _lastState != OverallState.Problem)
            _icon.ShowBalloonTip(6000, "AMZ_Music_BitPerfect", status.Headline, Forms.ToolTipIcon.Error);
    }

    private void BuildMenu()
    {
        _menu.Items.Clear();
        var panel = new Forms.ToolStripMenuItem(L.T("Abrir el panel", "Open the panel"));
        panel.Font = new Font(panel.Font, FontStyle.Bold);
        panel.Click += (_, _) => PanelRequested?.Invoke();
        _menu.Items.Add(panel);
        var settings = new Forms.ToolStripMenuItem(L.T("Ajustes…", "Settings…"));
        settings.Click += (_, _) => SettingsRequested?.Invoke();
        _menu.Items.Add(settings);

        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(new Forms.ToolStripMenuItem(Fit(_status?.Headline ?? L.T("Iniciando…", "Starting…"), 120)) { Enabled = false });

        var recent = new Forms.ToolStripMenuItem(L.T("Actividad reciente", "Recent activity"));
        foreach (var line in _activity.Recent.Reverse()) recent.DropDownItems.Add(new Forms.ToolStripMenuItem(Fit(line, 140)) { Enabled = false });
        recent.DropDownItems.Add(new Forms.ToolStripSeparator());
        var open = new Forms.ToolStripMenuItem(L.T("Abrir el registro completo", "Open the full log"));
        open.Click += (_, _) => OpenActivityFile(_activity);
        recent.DropDownItems.Add(open);
        _menu.Items.Add(recent);

        _menu.Items.Add(new Forms.ToolStripSeparator());
        var exit = new Forms.ToolStripMenuItem(L.T("Salir (deja el DAC a su máximo)", "Exit (leaves the DAC at its maximum)"));
        exit.Click += (_, _) => ExitRequested?.Invoke();
        _menu.Items.Add(exit);
    }

    public static void OpenActivityFile(ActivityLog activity)
    {
        var file = activity.TodayFile;
        if (System.IO.File.Exists(file))
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
    }

    private static string Fit(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    /// <summary>A round coloured dot with a darker rim, drawn at runtime.</summary>
    private static Icon Dot(Color color)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var fill = new SolidBrush(color);
            using var rim = new Pen(Darker(color), 2.5f);
            g.FillEllipse(fill, 3, 3, 26, 26);
            g.DrawEllipse(rim, 3, 3, 26, 26);
        }
        IntPtr handle = bitmap.GetHicon();
        var icon = (Icon)Icon.FromHandle(handle).Clone();
        DestroyIcon(handle);
        return icon;
    }

    private static Color Darker(Color c) => Color.FromArgb(c.A, c.R * 2 / 3, c.G * 2 / 3, c.B * 2 / 3);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        foreach (var icon in _icons.Values) icon.Dispose();
    }
}
