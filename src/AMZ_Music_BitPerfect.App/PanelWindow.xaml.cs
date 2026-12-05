using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AMZ_Music_BitPerfect.Core;
using AMZ_Music_BitPerfect.Windows;

namespace AMZ_Music_BitPerfect.App;

/// <summary>
/// The panel next to the clock, like Windows' own volume flyout: it opens with a
/// click on the icon and closes when something else is clicked.
/// </summary>
public partial class PanelWindow : Window
{
    private const int HistoryShown = 8;
    private DateTime _hiddenAt = DateTime.MinValue;

    public PanelWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) => HidePanel();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) HidePanel(); };
        SizeChanged += (_, _) => Anchor();
        SettingsButton.Click += (_, _) => { HidePanel(); SettingsRequested?.Invoke(); };
        ActivityButton.Click += (_, _) => { HidePanel(); ActivityRequested?.Invoke(); };
        ExitButton.Click += (_, _) => { HidePanel(); ExitRequested?.Invoke(); };
    }

    public event Action<EngineWarning>? FixRequested;
    public event Action? SettingsRequested;
    public event Action? ActivityRequested;
    public event Action? ExitRequested;

    /// <summary>
    /// A click on the tray icon first takes the focus away from the panel (which
    /// hides it), then arrives as a click: that one must not open it again.
    /// </summary>
    public bool JustHidden => DateTime.Now - _hiddenAt < TimeSpan.FromMilliseconds(400);

    public void ShowPanel()
    {
        if (!IsLoaded)
        {
            // First time: measure it off-screen so it does not flash before taking its place.
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -20000;
            Top = 0;
        }
        Show();
        UpdateLayout();
        Anchor();
        Activate();
    }

    public void HidePanel()
    {
        if (!IsVisible) return;
        _hiddenAt = DateTime.Now;
        Hide();
    }

    /// <summary>Bottom-right corner of the desktop, above the taskbar.</summary>
    private void Anchor()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth;
        Top = area.Bottom - ActualHeight;
    }

    public void Update(EngineStatus s)
    {
        Dot.Fill = StatusText.StateBrush(s.State);
        Headline.Text = s.Headline;

        SongTitle.Text = s.Title.Length > 0 ? s.Title : s.PlayingQuality.Length > 0 ? L.T("(sin título)", "(untitled)") : L.T("Nada sonando", "Nothing playing");
        SongArtist.Text = s.Artist;
        SongArtist.Visibility = s.Artist.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        PlayingText.Text = s.PlayingQuality.Length > 0 ? $"{StatusText.Describe(s.Playing)} ({s.PlayingQuality})" : "—";
        BestText.Text = s.BestQuality.Length > 0 ? $"{StatusText.Describe(s.Best)} ({s.BestQuality})" : "—";
        DacText.Text = s.DacName.Length > 0 ? $"{s.DacName} · {StatusText.Khz(s.DacRate)}" : L.T("ninguno", "none");
        IntegrityText.Text = s.Integrity.Text;

        ShowWarnings(s.Warnings);
        ShowHistory(s.History);
    }

    private void ShowWarnings(IReadOnlyList<EngineWarning> warnings)
    {
        WarningList.Children.Clear();
        foreach (var warning in warnings)
        {
            var row = new DockPanel { LastChildFill = true };
            if (warning.Fix is { } fix)
            {
                var button = new Button { Content = fix, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                button.Click += (_, _) => FixRequested?.Invoke(warning);
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
            }
            row.Children.Add(new TextBlock
            {
                Text = "⚠  " + warning.Text,
                Style = (Style)FindResource("Texto"),
                VerticalAlignment = VerticalAlignment.Center,
            });
            WarningList.Children.Add(new Border
            {
                Style = (Style)FindResource("Tarjeta"),
                BorderBrush = StatusText.Resource("SystemFillColorCautionBrush"),
                Margin = new Thickness(0, 8, 0, 0),
                Child = row,
            });
        }
    }

    private void ShowHistory(IReadOnlyList<TrackRecord> history)
    {
        HistoryList.Children.Clear();
        bool any = history.Count > 0;
        HistoryHeader.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        foreach (var track in history.Take(HistoryShown))
        {
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 2), ToolTip = Details(track) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var mark = new TextBlock { Text = StatusText.Mark(track.Verification), Foreground = StatusText.MarkBrush(track.Verification), FontWeight = FontWeights.Bold, FontSize = 13 };
            var name = new TextBlock
            {
                Text = track.Title.Length > 0 ? (track.Artist.Length > 0 ? $"{track.Title} — {track.Artist}" : track.Title) : track.Asin,
                Style = (Style)FindResource("Texto"),
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var format = new TextBlock
            {
                Text = (track.Reloaded ? "↻ " : "") + track.Playing,
                Style = (Style)FindResource("TextoSuave"),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(name, 1);
            Grid.SetColumn(format, 2);
            grid.Children.Add(mark);
            grid.Children.Add(name);
            grid.Children.Add(format);
            HistoryList.Children.Add(grid);
        }
    }

    private static string Details(TrackRecord t)
    {
        var lines = new List<string>
        {
            $"{t.StartedAt:HH:mm} · {StatusText.MarkMeaning(t.Verification)}",
            L.T($"Sonó {StatusText.Describe(t.Playing)} ({t.Quality})", $"Played {StatusText.Describe(t.Playing)} ({t.Quality})"),
        };
        if (t.Best.IsBetterThan(t.Playing)) lines.Add(L.T($"Existe {StatusText.Describe(t.Best)} ({t.BestQuality})", $"Also available in {StatusText.Describe(t.Best)} ({t.BestQuality})"));
        if (t.Reloaded) lines.Add(L.T("Recargada para sonar en su mejor versión", "Reloaded to play in its best version"));
        return string.Join(Environment.NewLine, lines);
    }
}
