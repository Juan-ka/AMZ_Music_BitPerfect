using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using AmazonBitPerfect.Windows;
using AmazonBitPerfect.Windows.Audio;
using Forms = System.Windows.Forms;

namespace AmazonBitPerfect.App;

/// <summary>
/// The icon next to the clock: its colour is the state, the tooltip the song
/// and the format, and its menu the details, the settings and the exit.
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
    private bool _reloadEnabled;

    public TrayIcon(ActivityLog activity, bool reloadEnabled)
    {
        _activity = activity;
        _reloadEnabled = reloadEnabled;
        _icons = new()
        {
            [OverallState.Inactive] = Dot(Color.FromArgb(140, 140, 140)),
            [OverallState.Ok] = Dot(Color.FromArgb(46, 160, 67)),
            [OverallState.Attention] = Dot(Color.FromArgb(214, 158, 46)),
            [OverallState.Problem] = Dot(Color.FromArgb(207, 34, 46)),
        };
        _menu.Opening += (_, _) => BuildMenu();
        _icon = new Forms.NotifyIcon
        {
            Icon = _icons[OverallState.Inactive],
            Text = "AmazonBitPerfect · iniciando",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        // Left click opens the same menu as right click.
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                typeof(Forms.NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(_icon, null);
        };
    }

    public event Action<bool>? ReloadToggled;
    public event Action<string>? DacChosen;
    public event Action? ExitRequested;

    /// <summary>Endpoint id of the DAC in use, to tick it in the menu.</summary>
    public Func<string?> CurrentDac { get; set; } = () => null;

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
        _shownWarnings.IntersectWith(status.Warnings);
        foreach (var warning in status.Warnings.Where(w => _shownWarnings.Add(w)))
            _icon.ShowBalloonTip(6000, "AmazonBitPerfect", warning, Forms.ToolTipIcon.Warning);
        if (status.State == OverallState.Problem && _lastState != OverallState.Problem)
            _icon.ShowBalloonTip(6000, "AmazonBitPerfect", status.Headline, Forms.ToolTipIcon.Error);
    }

    private void BuildMenu()
    {
        _menu.Items.Clear();
        var s = _status;
        Info("AmazonBitPerfect", bold: true);
        if (s is null)
        {
            Info("Iniciando…");
        }
        else
        {
            if (s.Title.Length > 0) Info($"{s.Title}{(s.Artist.Length > 0 ? " – " + s.Artist : "")}");
            Info(s.Headline);
            if (s.PlayingQuality.Length > 0)
                Info($"Suena {s.PlayingQuality} ({s.Playing}) · mejor versión {s.BestQuality} ({s.Best})");
            if (s.DacName.Length > 0)
                Info($"DAC: {s.DacName} a {(s.DacRate > 0 ? $"{s.DacRate / 1000.0:0.#} kHz" : "?")}");
            Info($"Verificación: {s.Integrity.Text}");
            foreach (var warning in s.Warnings) Info("⚠ " + warning);
        }

        _menu.Items.Add(new Forms.ToolStripSeparator());
        var reload = new Forms.ToolStripMenuItem("Recargar la pista si Amazon la preparó en peor calidad") { Checked = _reloadEnabled, CheckOnClick = true };
        reload.CheckedChanged += (_, _) =>
        {
            _reloadEnabled = reload.Checked;
            ReloadToggled?.Invoke(_reloadEnabled);
        };
        _menu.Items.Add(reload);

        var dacs = new Forms.ToolStripMenuItem("DAC");
        string? current = CurrentDac();
        foreach (var output in AudioEndpoints.Outputs())
        {
            var item = new Forms.ToolStripMenuItem(output.Name) { Checked = output.Id == current };
            item.Click += (_, _) => DacChosen?.Invoke(output.Id);
            dacs.DropDownItems.Add(item);
        }
        _menu.Items.Add(dacs);

        var recent = new Forms.ToolStripMenuItem("Actividad reciente");
        foreach (var line in _activity.Recent.Reverse()) recent.DropDownItems.Add(new Forms.ToolStripMenuItem(Fit(line, 140)) { Enabled = false });
        recent.DropDownItems.Add(new Forms.ToolStripSeparator());
        var open = new Forms.ToolStripMenuItem("Abrir el registro completo");
        open.Click += (_, _) => OpenActivityFile();
        recent.DropDownItems.Add(open);
        _menu.Items.Add(recent);

        _menu.Items.Add(new Forms.ToolStripSeparator());
        var exit = new Forms.ToolStripMenuItem("Salir (deja el DAC a su máximo)");
        exit.Click += (_, _) => ExitRequested?.Invoke();
        _menu.Items.Add(exit);
    }

    private void Info(string text, bool bold = false)
    {
        var item = new Forms.ToolStripMenuItem(Fit(text, 120)) { Enabled = !bold ? false : true };
        if (bold) item.Font = new Font(item.Font, FontStyle.Bold);
        _menu.Items.Add(item);
    }

    private void OpenActivityFile()
    {
        var file = _activity.TodayFile;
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
            using var rim = new Pen(ControlPaint.Dark(color), 2.5f);
            g.FillEllipse(fill, 3, 3, 26, 26);
            g.DrawEllipse(rim, 3, 3, 26, 26);
        }
        IntPtr handle = bitmap.GetHicon();
        var icon = (Icon)Icon.FromHandle(handle).Clone();
        DestroyIcon(handle);
        return icon;
    }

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

file static class ControlPaint
{
    public static Color Dark(Color c) => Color.FromArgb(c.A, c.R * 2 / 3, c.G * 2 / 3, c.B * 2 / 3);
}
