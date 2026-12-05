using System.Windows;
using AMZ_Music_BitPerfect.Core;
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
        LanguageCombo.ItemsSource = LanguageChoices;
        LanguageCombo.SelectionChanged += (_, _) =>
        {
            if (_loading || LanguageCombo.SelectedItem is not LanguageChoice choice) return;
            LanguageChanged?.Invoke(choice.Code);
            UpdateLanguageHint();
        };
        RestartButton.Click += (_, _) => RestartRequested?.Invoke();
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
    public event Action<string>? LanguageChanged;
    public event Action? RestartRequested;

    /// <summary>One entry of the language list; each language is named in itself.</summary>
    public sealed record LanguageChoice(string Code, string Name);

    private static readonly LanguageChoice[] LanguageChoices =
    [
        new(L.Automatic, L.T("Automático (el idioma de Windows)", "Automatic (the Windows language)")),
        new(L.SpanishCode, "Español"),
        new(L.EnglishCode, "English"),
    ];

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
        LanguageCombo.SelectedItem = LanguageChoices.FirstOrDefault(c => c.Code == settings.Language) ?? LanguageChoices[0];
        _loading = false;
        UpdateLanguageHint();
        UpdateWindowsHint();
        UpdateStartupHint();
    }

    private void UpdateWindowsHint()
    {
        bool same = DacCombo.SelectedItem is AudioEndpoint dac && WindowsCombo.SelectedItem is AudioEndpoint output && dac.Id == output.Id;
        WindowsHint.Text = same
            ? L.T("⚠ Es el mismo que el DAC: los avisos de Windows y otras apps se mezclarían con la música y romperían el bit-perfect. Elige otro dispositivo.", "⚠ It is the same as the DAC: Windows notifications and other apps would mix with the music and break bit-perfect. Choose another device.")
            : L.T("Es la salida predeterminada de Windows: la usan los avisos del sistema y las demás apps. Mejor que no sea el DAC.", "It is the Windows default output: system sounds and other apps use it. Better if it is not the DAC.");
        WindowsHint.Foreground = same ? StatusText.Resource("SystemFillColorCautionBrush") : StatusText.Resource("TextFillColorSecondaryBrush");
    }

    private void UpdateStartupHint() =>
        StartupHint.Text = StartupCheck.IsChecked == true
            ? L.T($"Se arrancará desde {Environment.ProcessPath}. Si mueves el .exe, vuelve a activar esta opción.", $"It will start from {Environment.ProcessPath}. If you move the .exe, turn this option on again.")
            : L.T("Tendrás que abrir AMZ_Music_BitPerfect tú cada vez.", "You will have to open AMZ_Music_BitPerfect yourself each time.");

    /// <summary>The language shown now is the one chosen at startup: a change applies after a restart.</summary>
    private void UpdateLanguageHint()
    {
        var chosen = (LanguageCombo.SelectedItem as LanguageChoice)?.Code ?? L.Automatic;
        bool pending = L.Resolve(chosen, AppLanguage.WindowsLanguage) != L.Current;
        LanguageHint.Text = pending
            ? L.T("El cambio de idioma se aplica al reiniciar la app.", "The language change applies when the app restarts.")
            : chosen == L.Automatic
                ? L.T("Español si Windows está en español; inglés para cualquier otro idioma.", "Spanish if Windows is in Spanish; English for any other language.")
                : "";
        RestartButton.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
    }
}
