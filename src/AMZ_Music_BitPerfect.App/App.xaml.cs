using System.Windows;
using AMZ_Music_BitPerfect.Core;
using AMZ_Music_BitPerfect.Windows;
using AMZ_Music_BitPerfect.Windows.Audio;

namespace AMZ_Music_BitPerfect.App;

/// <summary>
/// A tray app: the engine does the work on its own thread; the icon, the panel,
/// the settings and the first-run wizard show it and change its settings.
/// </summary>
public partial class App : System.Windows.Application
{
    private const string InstanceName = @"Local\AMZ_Music_BitPerfect";
    private const string ShowPanelSignalName = @"Local\AMZ_Music_BitPerfect.MostrarPanel";

    private readonly ActivityLog _activity = new();
    private AppSettings _settings = new();
    private Mutex? _singleInstance;
    private EventWaitHandle? _showPanelSignal;
    private Engine? _engine;
    private TrayIcon? _tray;
    private PanelWindow? _panel;
    private SettingsWindow? _settingsWindow;
    private WizardWindow? _wizard;
    private EngineStatus? _status;
    private bool _wizardPending;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
#if DEBUG
        if (e.Args.Length == 2 && e.Args[0] == "--capturas")
        {
            Screenshots.Render(e.Args[1]);
            Shutdown();
            return;
        }
#endif
        _singleInstance = new Mutex(true, InstanceName, out bool first);
        if (!first)
        {
            // Already running (e.g. the .exe opened twice): show its panel and leave.
            try
            {
                using var signal = EventWaitHandle.OpenExisting(ShowPanelSignalName);
                AllowSetForegroundWindow(AnyProcess);   // let the running app bring its panel to the front
                signal.Set();
            }
            catch (WaitHandleCannotBeOpenedException) { }
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }
        ListenForShowPanel();

        var movedOver = FormerName.MoveOver();   // before anything reads or writes the app's folders
        _settings = AppSettings.Load();
        if (movedOver.Count > 0)
            _activity.Write($"Traído del nombre anterior (AmazonBitPerfect): {string.Join(", ", movedOver)}");
        _tray = new TrayIcon(_activity);
        _tray.PanelRequested += TogglePanel;
        _tray.SettingsRequested += ShowSettings;
        _tray.ExitRequested += ExitApp;

        _panel = new PanelWindow();
        _panel.FixRequested += Fix;
        _panel.SettingsRequested += ShowSettings;
        _panel.ActivityRequested += () => TrayIcon.OpenActivityFile(_activity);
        _panel.ExitRequested += ExitApp;

        _engine = new Engine(new EngineSettings(_settings.DacEndpointId, new OrchestratorSettings
        {
            ReloadEnabled = _settings.ReloadEnabled,
            ParkAtMaxWhenIdle = _settings.ParkAtMaxWhenIdle,
        }));
        _engine.Activity += _activity.Write;
        _engine.StatusChanged += status => Dispatcher.BeginInvoke(() => OnStatus(status));
        // Asked to play through another output: remembered as if chosen in the settings
        _engine.DacChosenByRequest += endpointId => Dispatcher.BeginInvoke(() =>
        {
            if (_exiting) return;
            _settings.DacEndpointId = endpointId;
            _settings.Save();
        });
        _engine.Start();

        // The wizard opens with the engine's first status, once it knows which DAC it is using.
        _wizardPending = !_settings.WizardCompleted;
    }

    private void ListenForShowPanel()
    {
        _showPanelSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowPanelSignalName);
        var signal = _showPanelSignal;
        new Thread(() =>
        {
            try
            {
                while (signal.WaitOne() && !_exiting) Dispatcher.BeginInvoke(ShowPanel);
            }
            catch (ObjectDisposedException) { }   // closing
        }) { IsBackground = true, Name = "Segunda instancia" }.Start();
    }

    private void OnStatus(EngineStatus status)
    {
        if (_exiting) return;
        _status = status;
        _tray?.Update(status);
        if (_panel?.IsVisible == true) _panel.Update(status);
        _wizard?.Update(status);
        if (_wizardPending)
        {
            _wizardPending = false;
            ShowWizard();
        }
    }

    // ---- Windows -----------------------------------------------------------

    private void TogglePanel()
    {
        if (_panel is null) return;
        if (_panel.IsVisible) _panel.HidePanel();
        else if (!_panel.JustHidden) ShowPanel();
    }

    private void ShowPanel()
    {
        if (_panel is null || _exiting) return;
        if (_status is not null) _panel.Update(_status);
        _panel.ShowPanel();
    }

    private void ShowSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }
        var window = new SettingsWindow();
        window.Load(AudioEndpoints.Outputs(), _engine?.DacEndpointId, AudioEndpoints.WindowsDefault()?.Id, _settings, StartWithWindows.IsEnabled);
        window.DacChosen += ChooseDac;
        window.WindowsOutputChosen += ChooseWindowsOutput;
        window.ReloadChanged += enabled =>
        {
            _settings.ReloadEnabled = enabled;
            _settings.Save();
            _engine?.SetReloadEnabled(enabled);
        };
        window.ParkChanged += enabled =>
        {
            _settings.ParkAtMaxWhenIdle = enabled;
            _settings.Save();
            _engine?.SetParkEnabled(enabled);
        };
        window.StartupChanged += SetStartWithWindows;
        window.WizardRequested += ShowWizard;
        window.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow = window;
        window.Show();
        window.Activate();
    }

    private void ShowWizard()
    {
        if (_wizard is not null)
        {
            _wizard.Activate();
            return;
        }
        var wizard = new WizardWindow();
        wizard.Load(AudioEndpoints.Outputs(), _engine?.DacEndpointId, AudioEndpoints.WindowsDefault()?.Id);
        if (_status is not null) wizard.Update(_status);
        wizard.DacChosen += ChooseDac;
        wizard.WindowsOutputChosen += ChooseWindowsOutput;
        wizard.FixRequested += Fix;
        wizard.Done += (finished, startWithWindows) =>
        {
            _wizard = null;
            if (_exiting) return;
            _settings.WizardCompleted = true;   // closed or finished: do not insist; it is in the settings
            _settings.Save();
            if (finished) SetStartWithWindows(startWithWindows);
        };
        _wizard = wizard;
        wizard.Show();
        wizard.Activate();
    }

    // ---- Actions -----------------------------------------------------------

    private void ChooseDac(string endpointId)
    {
        _settings.DacEndpointId = endpointId;
        _settings.Save();
        if (!string.Equals(_engine?.DacEndpointId, endpointId, StringComparison.OrdinalIgnoreCase))
            _engine?.SelectDac(endpointId);
    }

    private void ChooseWindowsOutput(string endpointId)
    {
        if (string.Equals(AudioEndpoints.WindowsDefault()?.Id, endpointId, StringComparison.OrdinalIgnoreCase)) return;
        var name = AudioEndpoints.Outputs().FirstOrDefault(o => o.Id == endpointId)?.Name ?? endpointId;
        _activity.Write(AudioEndpoints.SetWindowsDefault(endpointId)
            ? $"Salida predeterminada de Windows: {name}"
            : $"No se pudo poner {name} como salida predeterminada de Windows");
    }

    private void SetStartWithWindows(bool enabled)
    {
        try
        {
            StartWithWindows.Set(enabled);
            _activity.Write(enabled ? $"Iniciar con Windows: activado ({Environment.ProcessPath})" : "Iniciar con Windows: desactivado");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            _activity.Write($"No se pudo cambiar el inicio con Windows ({ex.Message})");
        }
    }

    private void Fix(EngineWarning warning)
    {
        switch (warning.Kind)
        {
            case WarningKind.AudioEngine:
                if (WindowsAudioService.Restart())
                {
                    _activity.Write("Reiniciando el servicio «Audio de Windows»");
                    System.Windows.MessageBox.Show(
                        "Windows está reiniciando su audio. Si Amazon Music no vuelve a sonar en unos segundos, ciérralo y ábrelo de nuevo.",
                        "AMZ_Music_BitPerfect", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                break;
            case WarningKind.OtherApps:
                ShowSettings();
                break;
            case WarningKind.AmazonVolume or WarningKind.DacVolume:
                var answer = System.Windows.MessageBox.Show(
                    "La música sonará más fuerte que ahora. Antes, baja el volumen de tu DAC o de tu amplificador.\n\n¿Subo el volumen al 100 %?",
                    "AMZ_Music_BitPerfect", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer == MessageBoxResult.Yes) _engine?.Fix(warning.Kind);
                break;
            default:
                _engine?.Fix(warning.Kind);
                break;
        }
    }

    // ---- Exit --------------------------------------------------------------

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _wizard?.Close();
        _settingsWindow?.Close();
        _panel?.Close();
        _engine?.Dispose();   // leaves the DAC at its maximum
        _tray?.Dispose();
        Shutdown();
    }

    private const int AnyProcess = -1;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        ExitApp();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (!_exiting)
        {
            _exiting = true;
            _engine?.Dispose();
            _tray?.Dispose();
        }
        _showPanelSignal?.Dispose();
        if (_singleInstance is not null)
        {
            _singleInstance.ReleaseMutex();
            _singleInstance.Dispose();
        }
        base.OnExit(e);
    }
}
