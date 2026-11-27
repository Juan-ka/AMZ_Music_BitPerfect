using System.Windows;
using AmazonBitPerfect.Core;
using AmazonBitPerfect.Windows;

namespace AmazonBitPerfect.App;

/// <summary>A tray-only app: no main window. The engine does the work on its own thread.</summary>
public partial class App : System.Windows.Application
{
    private readonly ActivityLog _activity = new();
    private AppSettings _settings = new();
    private Mutex? _singleInstance;
    private Engine? _engine;
    private TrayIcon? _tray;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _singleInstance = new Mutex(true, @"Local\AmazonBitPerfect", out bool first);
        if (!first)
        {
            System.Windows.MessageBox.Show("AmazonBitPerfect ya está en marcha: busca su icono junto al reloj.", "AmazonBitPerfect");
            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown();
            return;
        }

        _settings = AppSettings.Load();
        _tray = new TrayIcon(_activity, _settings.ReloadEnabled);
        _tray.ReloadToggled += enabled =>
        {
            _settings.ReloadEnabled = enabled;
            _settings.Save();
            _engine?.SetReloadEnabled(enabled);
        };
        _tray.DacChosen += id =>
        {
            _settings.DacEndpointId = id;
            _settings.Save();
            _engine?.SelectDac(id);
        };
        _tray.ExitRequested += ExitApp;
        _tray.CurrentDac = () => _engine?.DacEndpointId;

        _engine = new Engine(new EngineSettings(_settings.DacEndpointId, new OrchestratorSettings
        {
            ReloadEnabled = _settings.ReloadEnabled,
            ParkAtMaxWhenIdle = _settings.ParkAtMaxWhenIdle,
        }));
        _engine.Activity += _activity.Write;
        _engine.StatusChanged += status => Dispatcher.BeginInvoke(() => _tray?.Update(status));
        _engine.Start();
    }

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _engine?.Dispose();   // leaves the DAC at its maximum
        _tray?.Dispose();
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        ExitApp();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (!_exiting)
        {
            _engine?.Dispose();
            _tray?.Dispose();
        }
        if (_singleInstance is not null)
        {
            _singleInstance.ReleaseMutex();
            _singleInstance.Dispose();
        }
        base.OnExit(e);
    }
}
