using System.Windows;
using AMZ_Music_BitPerfect.Windows.Audio;

namespace AMZ_Music_BitPerfect.App;

/// <summary>Settings: every change applies at once (there is no OK button).</summary>
public partial class SettingsWindow : Window
{
    private bool _loading;

    public SettingsWindow()
    {
        InitializeComponent();
        CloseButton.Click += (_, _) => Close();
        WizardButton.Click += (_, _) => { Close(); WizardRequested?.Invoke(); };

        DacCombo.SelectionChanged += (_, _) =>
        {
            if (_loading || DacCombo.SelectedItem is not AudioEndpoint dac) return;
            DacChosen?.Invoke(dac.Id);
            UpdateWindowsHint();
        };
        WindowsCombo.SelectionChanged += (_, _) =>
        {
            if (_loading || WindowsCombo.SelectedItem is not AudioEndpoint output) return;
            WindowsOutputChosen?.Invoke(output.Id);
            UpdateWindowsHint();
        };
        ReloadCheck.Click += (_, _) => ReloadChanged?.Invoke(ReloadCheck.IsChecked == true);
        ParkCheck.Click += (_, _) => ParkChanged?.Invoke(ParkCheck.IsChecked == true);
        StartupCheck.Click += (_, _) =>
        {
            StartupChanged?.Invoke(StartupCheck.IsChecked == true);
            UpdateStartupHint();
        };
    }

    public event Action<string>? DacChosen;
    public event Action<string>? WindowsOutputChosen;
    public event Action<bool>? ReloadChanged;
    public event Action<bool>? ParkChanged;
    public event Action<bool>? StartupChanged;
    public event Action? WizardRequested;

    public void Load(IReadOnlyList<AudioEndpoint> outputs, string? dacId, string? windowsDefaultId, AppSettings settings, bool startWithWindows)
    {
        _loading = true;
        DacCombo.ItemsSource = outputs;
        DacCombo.SelectedItem = outputs.FirstOrDefault(o => o.Id == dacId);
        WindowsCombo.ItemsSource = outputs;
        WindowsCombo.SelectedItem = outputs.FirstOrDefault(o => o.Id == windowsDefaultId);
        ReloadCheck.IsChecked = settings.ReloadEnabled;
        ParkCheck.IsChecked = settings.ParkAtMaxWhenIdle;
        StartupCheck.IsChecked = startWithWindows;
        _loading = false;
        UpdateWindowsHint();
        UpdateStartupHint();
    }

    private void UpdateWindowsHint()
    {
        bool same = DacCombo.SelectedItem is AudioEndpoint dac && WindowsCombo.SelectedItem is AudioEndpoint output && dac.Id == output.Id;
        WindowsHint.Text = same
            ? "⚠ Es el mismo que el DAC: los avisos de Windows y otras apps se mezclarían con la música y romperían el bit-perfect. Elige otro dispositivo."
            : "Es la salida predeterminada de Windows: la usan los avisos del sistema y las demás apps. Mejor que no sea el DAC.";
        WindowsHint.Foreground = same ? StatusText.Resource("SystemFillColorCautionBrush") : StatusText.Resource("TextFillColorSecondaryBrush");
    }

    private void UpdateStartupHint() =>
        StartupHint.Text = StartupCheck.IsChecked == true
            ? $"Se arrancará desde {Environment.ProcessPath}. Si mueves el .exe, vuelve a activar esta opción."
            : "Tendrás que abrir AMZ_Music_BitPerfect tú cada vez.";
}
