using System.Collections.Concurrent;
using System.Diagnostics;
using AmazonBitPerfect.Core;
using AmazonBitPerfect.Windows.Amazon;
using AmazonBitPerfect.Windows.Audio;

namespace AmazonBitPerfect.Windows;

public enum OverallState
{
    /// <summary>Nothing to do: Amazon closed or paused, or no DAC.</summary>
    Inactive,
    /// <summary>Playing and verified bit-perfect.</summary>
    Ok,
    /// <summary>Playing but not verified yet, switching, reloading, or with a warning.</summary>
    Attention,
    /// <summary>Playing and the samples reaching the DAC are altered.</summary>
    Problem,
}

public sealed record EngineStatus(
    OverallState State,
    string Headline,
    string Title,
    string Artist,
    string PlayingQuality,
    AudioFormat Playing,
    string BestQuality,
    AudioFormat Best,
    string DacName,
    int DacRate,
    IntegrityVerdict Integrity,
    IReadOnlyList<string> Warnings,
    ReloadPhase Reload);

public sealed record EngineSettings(string? DacEndpointId, OrchestratorSettings Orchestrator);

/// <summary>
/// Runs everything on one dedicated thread (Core Audio prefers it): reads
/// Amazon's log every 100 ms, feeds the orchestrator, checks the samples
/// reaching the DAC every second and publishes a status for the UI.
/// </summary>
public sealed class Engine : IDisposable
{
    private static readonly TimeSpan LoopPeriod = TimeSpan.FromMilliseconds(100);

    private readonly ConcurrentQueue<Action> _commands = new();
    private EngineSettings _settings;
    private Thread? _thread;
    private volatile bool _stop;

    private DacController? _dac;
    private IntegrityMonitor? _integrity;
    private Orchestrator? _orchestrator;
    private readonly AmazonLogWatcher _log = new();
    private readonly MediaSessionWatcher _media = new();
    private readonly AmazonCommands _commandsToAmazon = new();

    private IntegrityVerdict _verdict = new(IntegrityState.Silent, "sin audio");
    private int _alteredStreak;
    private int _intactStreak;
    private string _verifiedSong = "";
    private bool _alteredRecorded;
    private bool _sessionActive;
    private IReadOnlyList<string> _warnings = [];
    private string _lastStatusKey = "";
    private string _routedForPid = "";

    public Engine(EngineSettings settings) => _settings = settings;

    public event Action<EngineStatus>? StatusChanged;
    public event Action<string>? Activity;

    /// <summary>The DAC in use (endpoint id), once the engine has started.</summary>
    public string? DacEndpointId => _dac?.Endpoint.Id;

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Motor" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public void SetReloadEnabled(bool enabled) => _commands.Enqueue(() =>
    {
        _settings = _settings with { Orchestrator = _settings.Orchestrator with { ReloadEnabled = enabled } };
        _orchestrator?.UpdateSettings(_settings.Orchestrator);
        Report(enabled ? "Recarga automática activada" : "Recarga automática desactivada");
    });

    public void SelectDac(string endpointId) => _commands.Enqueue(() =>
    {
        _settings = _settings with { DacEndpointId = endpointId };
        SetUpDac();
    });

    /// <summary>Stops the engine and leaves the DAC at its maximum.</summary>
    public void Dispose()
    {
        _stop = true;
        _thread?.Join(3000);
    }

    // ---- Thread -------------------------------------------------------------

    private void Run()
    {
        try
        {
            SetUp();
            var clock = Stopwatch.StartNew();
            long lastSecond = 0;
            while (!_stop)
            {
                var started = clock.Elapsed;
                while (_commands.TryDequeue(out var command)) Safe(command);
                Safe(Step);
                if (clock.ElapsedMilliseconds - lastSecond >= 1000)
                {
                    lastSecond = clock.ElapsedMilliseconds;
                    Safe(EverySecond);
                }
                var remaining = LoopPeriod - (clock.Elapsed - started);
                if (remaining > TimeSpan.Zero) Thread.Sleep(remaining);
            }
        }
        finally
        {
            Safe(ShutDown);
        }
    }

    private void SetUp()
    {
        Report($"AmazonBitPerfect iniciado");
        SetUpDac();
        // Know whether Amazon is playing before acting: guessing wrong would switch
        // the DAC for nothing (to the paused song's rate, or to the maximum mid-song).
        _media.StartAsync().Wait(TimeSpan.FromSeconds(3));
        if (_dac is not null)
            _sessionActive = AudioSessions.Amazon().Any(s => s.Active && s.EndpointId == _dac.Endpoint.Id);

        var existing = _log.ReadExisting();
        foreach (var e in existing) _orchestrator!.Prime(e);
        Report(_log.LogFound
            ? $"Log de Amazon encontrado; estado reconstruido con {existing.Count} eventos"
            : "Amazon Music no está abierto; espero a que se abra");
        _orchestrator!.SetPlaying(IsAmazonPlaying());
        _orchestrator.Start();
    }

    private void SetUpDac()
    {
        _integrity?.Dispose();
        var endpoint = ChooseDac();
        if (endpoint is null)
        {
            Report("No hay ningún dispositivo de salida de audio");
            return;
        }
        _dac = new DacController(endpoint);
        Report(_dac.LayoutsKnown
            ? $"DAC: {endpoint.Name} · máximo para Amazon {_dac.MaxRate / 1000.0:0.#} kHz"
            : $"DAC: {endpoint.Name} · ahora está ocupado; compruebo sus formatos más tarde");
        _integrity = new IntegrityMonitor(endpoint.Id);
        var orchestrator = new Orchestrator(_dac, _commandsToAmazon, new SystemClock(), _settings.Orchestrator);
        orchestrator.Activity += Report;
        bool dacChangedWhileRunning = _orchestrator is not null;
        _orchestrator = orchestrator;
        if (dacChangedWhileRunning)
        {
            // Rebuild the state from the log and act on the song playing now.
            foreach (var e in _log.ReadExisting()) orchestrator.Prime(e);
            orchestrator.SetPlaying(IsAmazonPlaying());
            orchestrator.Start();
        }
        _routedForPid = "";
        EnsureAmazonRouting();
    }

    private AudioEndpoint? ChooseDac()
    {
        var outputs = AudioEndpoints.Outputs();
        if (_settings.DacEndpointId is { } chosen && outputs.FirstOrDefault(o => o.Id == chosen) is { } saved) return saved;
        // Where Amazon is routed, where it is playing, or the Windows default.
        if (AudioSessions.AmazonProcessId() is uint pid && AppRouting.Get(pid) is { } routed && outputs.FirstOrDefault(o => o.Id == routed) is { } route)
            return route;
        if (AudioSessions.Amazon().FirstOrDefault(s => s.Active) is { } playing && outputs.FirstOrDefault(o => o.Id == playing.EndpointId) is { } current)
            return current;
        return AudioEndpoints.WindowsDefault();
    }

    /// <summary>Amazon forgets its output on restart: route it to the DAC at the Windows level.</summary>
    private void EnsureAmazonRouting()
    {
        if (_dac is null || AudioSessions.AmazonProcessId() is not uint pid) return;
        var key = $"{pid}:{_dac.Endpoint.Id}";
        if (key == _routedForPid) return;
        _routedForPid = key;
        if (string.Equals(AppRouting.Get(pid), _dac.Endpoint.Id, StringComparison.OrdinalIgnoreCase)) return;
        if (AppRouting.SelfTest(_dac.Endpoint.Id) is { } problem)
        {
            Report($"No puedo fijar la salida de Amazon en el DAC ({problem}); elígela a mano en Amazon");
            return;
        }
        int hr = AppRouting.Set(pid, _dac.Endpoint.Id);
        Report(hr == 0
            ? $"Amazon Music saldrá siempre por {_dac.Endpoint.Name}"
            : $"No se pudo fijar la salida de Amazon en el DAC (0x{hr:X8})");
    }

    private void Step()
    {
        if (_orchestrator is null) return;
        foreach (var e in _log.ReadNew()) _orchestrator.Handle(e);
        _orchestrator.SetPlaying(IsAmazonPlaying());
        _orchestrator.Tick();
    }

    private bool IsAmazonPlaying() => _media.IsPlaying ?? _sessionActive;

    private void EverySecond()
    {
        if (_dac is null || _orchestrator is null) return;
        var snapshot = _orchestrator.Snapshot;
        if (_integrity is not null)
        {
            int expectedBits = snapshot.Playing.IsKnown ? snapshot.Playing.Bits : 0;
            _verdict = IntegrityCheck.Evaluate(_integrity.Take(), expectedBits);
            _alteredStreak = _verdict.State == IntegrityState.Altered ? _alteredStreak + 1 : 0;
            _intactStreak = _verdict.State == IntegrityState.Intact ? _intactStreak + 1 : 0;
            RecordVerification(snapshot);
        }
        _warnings = CollectWarnings(snapshot);
        EnsureAmazonRouting();
        Publish(snapshot);
    }

    /// <summary>
    /// Writes the verdict to the activity log once per song (after two intact
    /// windows, so the tail of the previous song cannot count), and each time the
    /// audio stays altered or recovers, so a listening session can be checked later.
    /// </summary>
    private void RecordVerification(OrchestratorSnapshot s)
    {
        if (!s.AmazonPlaying || s.Reload != ReloadPhase.None || s.Asin.Length == 0) return;
        var song = $"{s.Asin} ({s.PlayingQuality})";
        if (_intactStreak == 2 && (song != _verifiedSong || _alteredRecorded))
        {
            Report($"{song} verificada: {_verdict.Text}");
            _verifiedSong = song;
            _alteredRecorded = false;
        }
        else if (_alteredStreak == 2)
        {
            Report($"{song}: {_verdict.Text}");
            _alteredRecorded = true;
        }
    }

    private IReadOnlyList<string> CollectWarnings(OrchestratorSnapshot snapshot)
    {
        var warnings = new List<string>();
        if (_dac is null) return warnings;
        if (_integrity?.Failure is { } failure)
        {
            warnings.Add(failure);
            return warnings;
        }
        if (!_dac.IsPresent)
        {
            warnings.Add($"{_dac.Endpoint.Name} no está conectado");
            return warnings;
        }
        var amazon = AudioSessions.Amazon();
        _sessionActive = amazon.Any(s => s.Active && s.EndpointId == _dac.Endpoint.Id);
        if (amazon.FirstOrDefault(s => s.Active && s.EndpointId != _dac.Endpoint.Id) is { } elsewhere)
            warnings.Add("Amazon está sonando por otro dispositivo, no por el DAC");
        if (amazon.FirstOrDefault(s => s.EndpointId == _dac.Endpoint.Id && (s.Volume < 0.999f || s.Muted)) is { } quiet)
            warnings.Add($"El volumen de Amazon está al {quiet.Volume * 100:0} %: súbelo al máximo y usa el volumen del DAC");
        var others = AudioSessions.On(_dac.Endpoint)
            .Where(s => s.Active && !AudioSessions.IsAmazon(s) && s.ProcessId != Environment.ProcessId)
            .Select(s => s.ProcessName).Distinct().ToList();
        if (others.Count > 0)
            warnings.Add($"También suena por el DAC: {string.Join(", ", others)}");
        if (_dac.WindowsVolume is { } volume && (volume.Level < 0.999f || volume.Muted))
            warnings.Add($"El volumen de Windows para el DAC está al {volume.Level * 100:0} %: debe estar al 100 %");
        if (snapshot.ExclusiveMode)
            warnings.Add("El modo exclusivo de Amazon está activado: desactívalo, no aporta nada con esta app");
        return warnings;
    }

    private void Publish(OrchestratorSnapshot s)
    {
        bool running = AmazonCommands.IsRunning && _log.LogFound;
        bool present = _dac?.IsPresent == true;
        var format = _dac?.CurrentFormat;
        int dacRate = format?.Rate ?? 0;

        OverallState state;
        string headline;
        if (_integrity?.Failure is { } failure) { state = OverallState.Problem; headline = failure; }
        else if (!present) { state = OverallState.Inactive; headline = "DAC desconectado"; }
        else if (!running) { state = OverallState.Inactive; headline = "Amazon Music cerrado"; }
        else if (!s.AmazonPlaying) { state = OverallState.Inactive; headline = s.ParkedAtMax ? $"En pausa · DAC a {Khz(dacRate)}" : "En pausa"; }
        else if (s.Reload != ReloadPhase.None) { state = OverallState.Attention; headline = "Recargando la pista para la mejor calidad"; }
        else if (_verdict.State == IntegrityState.Intact)
        {
            state = _warnings.Count > 0 ? OverallState.Attention : OverallState.Ok;
            headline = $"{s.Playing} · bit-perfect";
        }
        else if (_verdict.State == IntegrityState.NotVerifiable) { state = OverallState.Attention; headline = $"{Khz(dacRate)} · no verificable (modo exclusivo)"; }
        else if (_verdict.State == IntegrityState.Altered && _alteredStreak >= 2) { state = OverallState.Problem; headline = $"Audio alterado · {_verdict.Text}"; }
        else { state = OverallState.Attention; headline = "Comprobando…"; }

        var status = new EngineStatus(state, headline, _media.Title, _media.Artist,
            s.PlayingQuality, s.Playing, s.BestQuality, s.Best,
            _dac?.Endpoint.Name ?? "", dacRate, _verdict, _warnings, s.Reload);

        var key = $"{state}|{headline}|{status.Title}|{status.Artist}|{s.PlayingQuality}|{s.BestQuality}|{dacRate}|{_verdict.Text}|{string.Join(";", _warnings)}|{s.Reload}";
        if (key == _lastStatusKey) return;
        _lastStatusKey = key;
        StatusChanged?.Invoke(status);
    }

    private void ShutDown()
    {
        _integrity?.Dispose();
        _media.Dispose();
        if (_dac is { IsPresent: true } dac && dac.CurrentRate != dac.MaxRate)
        {
            var error = dac.SetRate(dac.MaxRate);
            Report(error is null ? $"Al salir dejo el DAC al máximo ({Khz(dac.MaxRate)})" : $"Al salir no pude dejar el DAC al máximo ({error})");
        }
        Report("AmazonBitPerfect detenido");
    }

    private static string Khz(int rate) => rate > 0 ? $"{rate / 1000.0:0.#} kHz" : "?";

    private void Report(string message) => Activity?.Invoke(message);

    private void Safe(Action action)
    {
        try { action(); }
        catch (Exception ex) { Report($"Error interno: {ex.GetType().Name}: {ex.Message}"); }
    }
}
