using System.Windows;
using System.Windows.Controls;
using AMZ_Music_BitPerfect.Windows;
using AMZ_Music_BitPerfect.Windows.Audio;
using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.App;

/// <summary>
/// First-run setup in three steps: the DAC, where Windows' own sounds go, and the
/// last checks (with start with Windows). Each step applies when moving on.
/// </summary>
public partial class WizardWindow : Window
{
    private readonly StackPanel[] _pages;
    private int _page;
    private bool _finished;
    private EngineStatus? _status;

    public WizardWindow()
    {
        InitializeComponent();
        _pages = [Page1, Page2, Page3];
        BackButton.Click += (_, _) => Go(_page - 1);
        NextButton.Click += (_, _) => Next();
        DacCombo.SelectionChanged += (_, _) => UpdateWindowsHint();
        WindowsCombo.SelectionChanged += (_, _) => UpdateWindowsHint();
        Closed += (_, _) => Done?.Invoke(_finished, StartupCheck.IsChecked == true);
        Go(0);
    }

    public event Action<string>? DacChosen;
    public event Action<string>? WindowsOutputChosen;
    public event Action<EngineWarning>? FixRequested;

    /// <summary>When the window closes: whether the user pressed Finish, and the start-with-Windows choice.</summary>
    public event Action<bool, bool>? Done;

    public void Load(IReadOnlyList<AudioEndpoint> outputs, string? dacId, string? windowsDefaultId)
    {
        DacCombo.ItemsSource = outputs;
        DacCombo.SelectedItem = outputs.FirstOrDefault(o => o.Id == dacId);   // unknown: the user picks it
        WindowsCombo.ItemsSource = outputs;
        WindowsCombo.SelectedItem = outputs.FirstOrDefault(o => o.Id == windowsDefaultId);
        UpdateWindowsHint();
    }

    public void Update(EngineStatus status)
    {
        _status = status;
        if (_page == 2) ShowChecks();
    }

    private void Next()
    {
        switch (_page)
        {
            case 0:
                if (DacCombo.SelectedItem is AudioEndpoint dac)
                {
                    DacChosen?.Invoke(dac.Id);
                    // Suggest another device for Windows when it uses the DAC now.
                    if (WindowsCombo.SelectedItem is AudioEndpoint current && current.Id == dac.Id &&
                        WindowsCombo.ItemsSource is IEnumerable<AudioEndpoint> all && all.FirstOrDefault(o => o.Id != dac.Id) is { } other)
                        WindowsCombo.SelectedItem = other;
                }
                Go(1);
                break;
            case 1:
                if (WindowsCombo.SelectedItem is AudioEndpoint output) WindowsOutputChosen?.Invoke(output.Id);
                Go(2);
                break;
            default:
                _finished = true;
                Close();
                break;
        }
    }

#if DEBUG
    /// <summary>For the screenshots: next page without applying anything.</summary>
    internal void Advance() => Go(_page + 1);
#endif

    private void Go(int page)
    {
        _page = Math.Clamp(page, 0, _pages.Length - 1);
        for (int i = 0; i < _pages.Length; i++) _pages[i].Visibility = i == _page ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = _page > 0 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = _page == _pages.Length - 1 ? L.T("Terminar", "Finish") : L.T("Siguiente", "Next");
        StepText.Text = L.T($"Paso {_page + 1} de {_pages.Length}", $"Step {_page + 1} of {_pages.Length}");
        if (_page == 2) ShowChecks();
    }

    private void UpdateWindowsHint()
    {
        bool same = DacCombo.SelectedItem is AudioEndpoint dac && WindowsCombo.SelectedItem is AudioEndpoint output && dac.Id == output.Id;
        WindowsHint.Text = same
            ? L.T("⚠ Es el mismo que el DAC. Elige otro dispositivo si tienes alguno.", "⚠ It is the same as the DAC. Choose another device if you have one.")
            : L.T("Bien: la música irá al DAC y lo demás a este dispositivo.", "Good: the music will go to the DAC and everything else to this device.");
        WindowsHint.Foreground = same ? StatusText.Resource("SystemFillColorCautionBrush") : StatusText.Resource("TextFillColorSecondaryBrush");
    }

    private void ShowChecks()
    {
        ChecksList.Children.Clear();
        var warnings = _status?.Warnings ?? [];
        if (warnings.Count == 0)
        {
            ChecksList.Children.Add(new TextBlock
            {
                Text = L.T("✓  No hay nada que corregir ahora mismo.", "✓  Nothing to fix right now."),
                Style = (Style)FindResource("Texto"),
                Foreground = StatusText.Resource("SystemFillColorSuccessBrush"),
            });
            return;
        }
        foreach (var warning in warnings)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            if (warning.Fix is { } fix && warning.Kind != WarningKind.OtherApps)
            {
                var button = new Button { Content = fix, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                button.Click += (_, _) => FixRequested?.Invoke(warning);
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
            }
            row.Children.Add(new TextBlock { Text = "⚠  " + warning.Text, Style = (Style)FindResource("Texto"), VerticalAlignment = VerticalAlignment.Center });
            ChecksList.Children.Add(row);
        }
    }
}
