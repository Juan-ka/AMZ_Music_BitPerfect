using System.Collections.Concurrent;
using System.Diagnostics;
using AMZ_Music_BitPerfect.Core;
using AMZ_Music_BitPerfect.Windows.Amazon;
using AMZ_Music_BitPerfect.Windows.Audio;

namespace AMZ_Music_BitPerfect.Windows;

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
    /// <summary>
    /// Playing through an equalizer on the DAC on purpose, with
    /// no resampling: not bit-perfect, but nothing wrong.
    /// </summary>
    Equalized,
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
    IReadOnlyList<EngineWarning> Warnings,
    ReloadPhase Reload,
    IReadOnlyList<TrackRecord> History);

public enum WarningKind
{
    AudioEngine,
    DacMissing,
    AmazonElsewhere,
    AmazonVolume,
    OtherApps,
    DacVolume,
    ExclusiveMode,
}

/// <param name="Fix">Label of the button that solves it, or null if the user has to do it.</param>
public sealed record EngineWarning(WarningKind Kind, string Text, string? Fix = null);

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

    private IntegrityVerdict _verdict = new(IntegrityState.Silent, L.T("sin audio", "no audio"));
    private int _alteredStreak;
    private int _intactStreak;
    private int _equalizedStreak;
    private ExternalEqualizer? _equalizer;
    private readonly EqualizerPresence _equalizerPresence = new();
    private string? _dacInUseBy;
    private readonly PublishedStateFile _published = new();
    private readonly DateTime _processStart = Process.GetCurrentProcess().StartTime.ToUniversalTime();
    private string _verifiedSong = "";
    private string _streakSong = "";
    private bool _alteredRecorded;
    private bool _sessionActive;
    private readonly TrackHistory _history = new();
    private IReadOnlyList<EngineWarning> _warnings = [];
    private string _lastStatusKey = "";
    private string _routedForPid = "";
    private readonly PlayRequests _requests = new();

    public Engine(EngineSettings settings) => _settings = settings;

    public event Action<EngineStatus>? StatusChanged;
    public event Action<string>? Activity;

    /// <summary>
    /// The engine moved to another DAC because a compatible equalizer asked (the
    /// endpoint id, for the settings).
    /// </summary>
    public event Action<string>? DacChosenByRequest;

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
        Report(enabled ? L.T("Recarga automática activada", "Automatic reload on") : L.T("Recarga automática desactivada", "Automatic reload off"));
    });

    public void SetParkEnabled(bool enabled) => _commands.Enqueue(() =>
    {
        _settings = _settings with { Orchestrator = _settings.Orchestrator with { ParkAtMaxWhenIdle = enabled } };
        _orchestrator?.UpdateSettings(_settings.Orchestrator);
        Report(enabled ? L.T("DAC al máximo en pausa: activado", "DAC at its maximum when paused: on") : L.T("DAC al máximo en pausa: desactivado", "DAC at its maximum when paused: off"));
    });

    public void SelectDac(string endpointId) => _commands.Enqueue(() =>
    {
        _settings = _settings with { DacEndpointId = endpointId };
        SetUpDac();
    });

    /// <summary>
    /// Solves a warning the engine can solve by itself (volumes, Amazon's output).
    /// The Windows Audio restart and the Windows default output are done by the UI.
    /// </summary>
    public void Fix(WarningKind kind) => _commands.Enqueue(() =>
    {
        if (_dac is null) return;
        switch (kind)
        {
            case WarningKind.AmazonVolume:
                int sessions = AudioSessions.SetAmazonVolume(_dac.Endpoint, 1.0f);
                Report(sessions > 0 ? L.T("Volumen de Amazon subido al 100 %", "Amazon's volume raised to 100%") : L.T("No encontré el audio de Amazon en el DAC para subir su volumen", "Amazon's audio was not found on the DAC to raise its volume"));
                break;
            case WarningKind.DacVolume:
                Report(_dac.SetWindowsVolumeFull() ? L.T("Volumen de Windows para el DAC subido al 100 %", "Windows volume for the DAC raised to 100%") : L.T("El DAC no está conectado", "The DAC is not connected"));
                break;
            case WarningKind.AmazonElsewhere:
                _routedForPid = "";
                if (AudioSessions.AmazonProcessId() is uint pid)
                {
                    int hr = AppRouting.Set(pid, _dac.Endpoint.Id);
                    _routedForPid = $"{pid}:{_dac.Endpoint.Id}";
                    Report(hr == 0
                        ? L.T($"Salida de Amazon fijada en {_dac.Endpoint.Name}. Si sigue sonando por otro sitio, elige el DAC en los ajustes de Amazon Music", $"Amazon's output set to {_dac.Endpoint.Name}. If it still plays elsewhere, choose the DAC in Amazon Music's settings")
                        : L.T($"No se pudo fijar la salida de Amazon en el DAC (0x{hr:X8})", $"Could not set Amazon's output to the DAC (0x{hr:X8})"));
                }
                break;
        }
        if (_orchestrator is { } orchestrator)   // show the result right away
        {
            var snapshot = orchestrator.Snapshot;
            _warnings = CollectWarnings(snapshot);
            Publish(snapshot);
        }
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
        Report(L.T($"AMZ_Music_BitPerfect iniciado", $"AMZ_Music_BitPerfect started"));
        RestoreAmazonSound();
        SetUpDac();
        // Know whether Amazon is playing before acting: guessing wrong would switch
        // the DAC for nothing (to the paused song's rate, or to the maximum mid-song).
        _media.StartAsync().Wait(TimeSpan.FromSeconds(3));
        if (_dac is not null)
            _sessionActive = AudioSessions.Amazon().Any(s => s.Active && s.EndpointId == _dac.Endpoint.Id);

        var existing = _log.ReadExisting();
        foreach (var e in existing) _orchestrator!.Prime(e);
        Report(_log.LogFound
            ? L.T($"Log de Amazon encontrado; estado reconstruido con {existing.Count} eventos", $"Amazon's log found; state rebuilt from {existing.Count} events")
            : L.T("Amazon Music no está abierto; espero a que se abra", "Amazon Music is not open; waiting for it to open"));
        _orchestrator!.SetPlaying(IsAmazonPlaying());
        UpdateDacInUse();
        _orchestrator.Start();
    }

    private void SetUpDac()
    {
        _integrity?.Dispose();
        var endpoint = ChooseDac();
        if (endpoint is null)
        {
            Report(L.T("No hay ningún dispositivo de salida de audio", "There is no audio output device"));
            return;
        }
        _dac = new DacController(endpoint);
        _equalizer = null;
        _equalizerPresence.Reset();
        _dacInUseBy = null;
        Report(_dac.LayoutsKnown
            ? L.T($"DAC: {endpoint.Name} · máximo para Amazon {_dac.MaxRate / 1000.0:0.#} kHz", $"DAC: {endpoint.Name} · maximum for Amazon {_dac.MaxRate / 1000.0:0.#} kHz")
            : L.T($"DAC: {endpoint.Name} · ahora está ocupado; compruebo sus formatos más tarde", $"DAC: {endpoint.Name} · busy now; its formats will be checked later"));
        _integrity = new IntegrityMonitor(endpoint.Id);
        _orchestrator?.Stop();   // a reload in progress with the previous DAC gives the sound back
        var orchestrator = new Orchestrator(_dac, _commandsToAmazon, new SystemClock(), _settings.Orchestrator);
        orchestrator.Activity += Report;
        bool dacChangedWhileRunning = _orchestrator is not null;
        _orchestrator = orchestrator;
        if (dacChangedWhileRunning)
        {
            // Rebuild the state from the log and act on the song playing now.
            foreach (var e in _log.ReadExisting()) orchestrator.Prime(e);
            orchestrator.SetPlaying(IsAmazonPlaying());
            UpdateDacInUse();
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

    /// <summary>
    /// A request to use another output as the DAC, as if it had been chosen in the
    /// settings (Amazon is routed to it too).
    /// </summary>
    private void HandleEasyEqualizerjkRequest()
    {
        if (_requests.Take(EasyEqualizerjkReader.ReadRequest(), DateTime.UtcNow) is not { } request) return;
        var output = AudioEndpoints.Outputs().FirstOrDefault(o => string.Equals(o.Id, request.EndpointId, StringComparison.OrdinalIgnoreCase));
        if (output is null)
        {
            Report(L.T($"EasyEqualizerjk pide llevar la música a {(request.Name.Length > 0 ? request.Name : "otra salida")}, pero no está conectada", $"EasyEqualizerjk asks to move the music to {(request.Name.Length > 0 ? request.Name : "another output")}, but it is not connected"));
            return;
        }
        if (_dac is not null && string.Equals(_dac.Endpoint.Id, output.Id, StringComparison.OrdinalIgnoreCase))
        {
            Report(L.T($"EasyEqualizerjk pide llevar la música a {output.Name}, que ya es el DAC", $"EasyEqualizerjk asks to move the music to {output.Name}, which is already the DAC"));
            _routedForPid = "";
            EnsureAmazonRouting();
            return;
        }
        Report(L.T($"EasyEqualizerjk pide llevar la música a {output.Name}", $"EasyEqualizerjk asks to move the music to {output.Name}"));
        _settings = _settings with { DacEndpointId = output.Id };
        SetUpDac();
        DacChosenByRequest?.Invoke(output.Id);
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
            Report(L.T($"No puedo fijar la salida de Amazon en el DAC ({problem}); elígela a mano en Amazon", $"Cannot set Amazon's output to the DAC ({problem}); choose it by hand in Amazon"));
            return;
        }
        int hr = AppRouting.Set(pid, _dac.Endpoint.Id);
        Report(hr == 0
            ? L.T($"Amazon Music saldrá siempre por {_dac.Endpoint.Name}", $"Amazon Music will always play through {_dac.Endpoint.Name}")
            : L.T($"No se pudo fijar la salida de Amazon en el DAC (0x{hr:X8})", $"Could not set Amazon's output to the DAC (0x{hr:X8})"));
    }

    private void Step()
    {
        if (_orchestrator is null) return;
        UpdateDacInUse();
        foreach (var e in _log.ReadNew()) _orchestrator.Handle(e);
        _orchestrator.SetPlaying(IsAmazonPlaying());
        _orchestrator.Tick();
    }

    private bool IsAmazonPlaying() => _media.IsPlaying ?? _sessionActive;

    /// <summary>
    /// Whether a compatible equalizer is using the DAC: meanwhile the orchestrator leaves
    /// the DAC's rate alone. Checked every 100 ms (it only looks for a named mutex).
    /// </summary>
    private void UpdateDacInUse()
    {
        _dacInUseBy = _dac is not null && EasyEqualizerjkReader.DacInUse(_dac.Endpoint.Id) ? EasyEqualizerjkState.Name : null;
        _orchestrator?.SetDacBusy(_dacInUseBy);
    }

    /// <summary>If the app closed while Amazon was muted for a reload, give Amazon its sound back.</summary>
    private void RestoreAmazonSound()
    {
        if (_commandsToAmazon.RestoreIfInterrupted())
            Report(L.T("Amazon seguía silenciado por una recarga que se interrumpió: le he devuelto el sonido", "Amazon was still muted by an interrupted reload: its sound is back"));
    }

    private void EverySecond()
    {
        RestoreAmazonSound();
        HandleEasyEqualizerjkRequest();
        if (_dac is null || _orchestrator is null) return;
        var snapshot = _orchestrator.Snapshot;
        if (_integrity is not null)
        {
            int expectedBits = snapshot.Playing.IsKnown ? snapshot.Playing.Bits : 0;
            var stats = _integrity.Take();
            UpdateEqualizer(stats);
            _verdict = IntegrityCheck.Evaluate(stats, expectedBits, _equalizer, snapshot.Playing.IsKnown ? snapshot.Playing.Rate : 0);
            if (_verdict.State == IntegrityState.NotVerifiable && _dacInUseBy is not null)
                _verdict = _verdict with { Text = L.T($"no verificable ({_dacInUseBy} está usando el DAC)", $"not verifiable ({_dacInUseBy} is using the DAC)") };
            // The streaks belong to one song: a new song (or the end of a reload) starts
            // them again and its first window is not counted, since it can hold the tail
            // of what played before. Otherwise a streak carried over from the previous
            // song skipped the second window and its check was never logged.
            var song = snapshot.Reload == ReloadPhase.None ? $"{snapshot.Asin} ({snapshot.PlayingQuality})" : "";
            if (song.Length == 0 || song != _streakSong)
            {
                _alteredStreak = _intactStreak = _equalizedStreak = 0;
            }
            else
            {
                _alteredStreak = _verdict.State == IntegrityState.Altered ? _alteredStreak + 1 : 0;
                _intactStreak = _verdict.State == IntegrityState.Intact ? _intactStreak + 1 : 0;
                _equalizedStreak = _verdict.State == IntegrityState.Equalized ? _equalizedStreak + 1 : 0;
            }
            _streakSong = song;
        }
        _history.Update(snapshot, _media.Title, _media.Artist, DateTime.Now);
        RecordVerification(snapshot);
        _warnings = CollectWarnings(snapshot);
        EnsureAmazonRouting();
        Publish(snapshot);
        _published.Flush();
    }

    /// <summary>
    /// Writes the verdict to the activity log once per song (after two intact
    /// windows, so the tail of the previous song cannot count), and each time the
    /// audio stays altered or recovers, so a listening session can be checked later.
    /// </summary>
    private void RecordVerification(OrchestratorSnapshot s)
    {
        if (!s.AmazonPlaying || s.Reload != ReloadPhase.None || s.Asin.Length == 0) return;
        if (_intactStreak >= 2) _history.Verify(s.Asin, TrackVerification.BitPerfect);
        else if (_equalizedStreak >= 2) _history.Verify(s.Asin, TrackVerification.Equalized);
        else if (_alteredStreak >= 2) _history.Verify(s.Asin, TrackVerification.Altered);
        else if (_verdict.State == IntegrityState.NotVerifiable) _history.Verify(s.Asin, TrackVerification.NotVerifiable);

        var song = $"{s.Asin} ({s.PlayingQuality})";
        if ((_intactStreak >= 2 || _equalizedStreak >= 2) && (song != _verifiedSong || _alteredRecorded))
        {
            Report(L.T($"{song} verificada: {_verdict.Text}", $"{song} verified: {_verdict.Text}"));
            _verifiedSong = song;
            _alteredRecorded = false;
        }
        else if (_alteredStreak == 2)
        {
            Report($"{song}: {_verdict.Text}");
            _alteredRecorded = true;
        }
    }

    /// <summary>
    /// Whether a compatible equalizer processes the DAC now (it only reads a file).
    /// Written to the activity log when it starts and when it stops for a few seconds
    /// with audio reaching the DAC (<see cref="EqualizerPresence"/>).
    /// </summary>
    private void UpdateEqualizer(IntegrityStats stats)
    {
        if (_dac is null) return;
        _equalizer = EasyEqualizerjkReader.Read(_dac.Endpoint.Id, stats.MixRate);
        var (change, which) = _equalizerPresence.Update(_equalizer, stats.NonZero);
        if (change == EqualizerChange.Started)
            Report(L.T($"{which!.Name} ecualiza el DAC ({which.Filters} filtros): la verificación comprueba que no haya remuestreo", $"{which!.Name} equalizes the DAC ({which.Filters} filters): the check makes sure there is no resampling"));
        else if (change == EqualizerChange.Stopped)
            Report(L.T($"{which!.Name} ya no ecualiza el DAC", $"{which!.Name} no longer equalizes the DAC"));
    }

    private IReadOnlyList<EngineWarning> CollectWarnings(OrchestratorSnapshot snapshot)
    {
        var warnings = new List<EngineWarning>();
        if (_dac is null) return warnings;
        if (_integrity?.Failure is { } failure)
        {
            warnings.Add(new(WarningKind.AudioEngine, failure,
                _integrity.FailureKind == AudioFailure.AudioServiceStopped ? L.T("Reiniciar el audio de Windows", "Restart Windows audio") : null));
            return warnings;
        }
        if (!_dac.IsPresent)
        {
            warnings.Add(new(WarningKind.DacMissing, L.T($"{_dac.Endpoint.Name} no está conectado", $"{_dac.Endpoint.Name} is not connected")));
            return warnings;
        }
        var amazon = AudioSessions.Amazon();
        _sessionActive = amazon.Any(s => s.Active && s.EndpointId == _dac.Endpoint.Id);
        if (amazon.Any(s => s.Active && s.EndpointId != _dac.Endpoint.Id))
            warnings.Add(new(WarningKind.AmazonElsewhere, L.T("Amazon está sonando por otro dispositivo, no por el DAC", "Amazon is playing through another device, not the DAC"), L.T("Llevar Amazon al DAC", "Move Amazon to the DAC")));
        bool mutedForReload = snapshot.Reload != ReloadPhase.None || _commandsToAmazon.MutedByUs;
        if (!mutedForReload && amazon.FirstOrDefault(s => s.EndpointId == _dac.Endpoint.Id && (s.Volume < 0.999f || s.Muted)) is { } quiet)
            warnings.Add(new(WarningKind.AmazonVolume,
                L.T($"El volumen de Amazon está al {(quiet.Muted ? 0 : quiet.Volume * 100):0} %: debe estar al 100 % (el volumen se ajusta en el DAC)", $"Amazon's volume is at {(quiet.Muted ? 0 : quiet.Volume * 100):0}%: it must be at 100% (set the volume on the DAC)"), L.T("Subir al 100 %", "Raise to 100%")));
        var others = AudioSessions.On(_dac.Endpoint)
            .Where(s => s.Active && !AudioSessions.IsAmazon(s) && s.ProcessId != Environment.ProcessId)
            .Select(s => s.ProcessName).Distinct().ToList();
        if (others.Count > 0)
        {
            // Windows' own sounds and most apps follow the Windows default output.
            bool defaultIsDac = string.Equals(AudioEndpoints.WindowsDefault()?.Id, _dac.Endpoint.Id, StringComparison.OrdinalIgnoreCase);
            warnings.Add(new(WarningKind.OtherApps, L.T($"También suena por el DAC: {string.Join(", ", others)}", $"Also playing through the DAC: {string.Join(", ", others)}"),
                defaultIsDac ? L.T("Elegir otra salida para Windows", "Choose another output for Windows") : null));
        }
        if (_dac.WindowsVolume is { } volume && (volume.Level < 0.999f || volume.Muted))
            warnings.Add(new(WarningKind.DacVolume,
                L.T($"El volumen de Windows para el DAC está al {(volume.Muted ? 0 : volume.Level * 100):0} %: debe estar al 100 %", $"The Windows volume for the DAC is at {(volume.Muted ? 0 : volume.Level * 100):0}%: it must be at 100%"), L.T("Subir al 100 %", "Raise to 100%")));
        if (snapshot.ExclusiveMode)
            warnings.Add(new(WarningKind.ExclusiveMode, L.T("El modo exclusivo de Amazon está activado: desactívalo en los ajustes de Amazon Music (no aporta nada con esta app)", "Amazon's exclusive mode is on: turn it off in Amazon Music's settings (it adds nothing with this app)")));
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
        else if (!present) { state = OverallState.Inactive; headline = L.T("DAC desconectado", "DAC disconnected"); }
        else if (!running) { state = OverallState.Inactive; headline = L.T("Amazon Music cerrado", "Amazon Music closed"); }
        else if (_dacInUseBy is not null)
        {
            // Another app is using the DAC: its rate stays as it is until it is free.
            state = s.AmazonPlaying ? OverallState.Attention : OverallState.Inactive;
            headline = s.AmazonPlaying ? L.T($"{_dacInUseBy} está usando el DAC: no cambio su frecuencia hasta que termine", $"{_dacInUseBy} is using the DAC: its rate stays as it is until it finishes") : L.T($"{_dacInUseBy} está usando el DAC", $"{_dacInUseBy} is using the DAC");
        }
        else if (!s.AmazonPlaying) { state = OverallState.Inactive; headline = s.ParkedAtMax ? L.T($"En pausa · DAC a {Khz(dacRate)}", $"Paused · DAC at {Khz(dacRate)}") : L.T("En pausa", "Paused"); }
        else if (s.Reload != ReloadPhase.None) { state = OverallState.Attention; headline = L.T("Recargando la pista para la mejor calidad", "Reloading the track for the best quality"); }
        else if (_verdict.State == IntegrityState.Intact)
        {
            state = _warnings.Count > 0 ? OverallState.Attention : OverallState.Ok;
            headline = $"{s.Playing} · bit-perfect";
        }
        else if (_verdict.State == IntegrityState.Equalized)
        {
            state = _warnings.Count > 0 ? OverallState.Attention : OverallState.Equalized;
            headline = L.T($"{s.Playing} · con EQ ({_equalizer?.Name ?? EasyEqualizerjkState.Name})", $"{s.Playing} · with EQ ({_equalizer?.Name ?? EasyEqualizerjkState.Name})");
        }
        else if (_verdict.State == IntegrityState.NotVerifiable) { state = OverallState.Attention; headline = L.T($"{Khz(dacRate)} · no verificable (modo exclusivo)", $"{Khz(dacRate)} · not verifiable (exclusive mode)"); }
        else if (_verdict.State == IntegrityState.Altered && _alteredStreak >= 2) { state = OverallState.Problem; headline = L.T($"Audio alterado · {_verdict.Text}", $"Audio altered · {_verdict.Text}"); }
        else { state = OverallState.Attention; headline = L.T("Comprobando…", "Checking…"); }

        var status = new EngineStatus(state, headline, _media.Title, _media.Artist,
            s.PlayingQuality, s.Playing, s.BestQuality, s.Best,
            _dac?.Endpoint.Name ?? "", dacRate, _verdict, _warnings, s.Reload, _history.Items);

        var key = $"{state}|{headline}|{status.Title}|{status.Artist}|{s.PlayingQuality}|{s.BestQuality}|{dacRate}|{_verdict.Text}|{string.Join(";", _warnings)}|{s.Reload}|{_history.Version}";
        if (key == _lastStatusKey) return;
        _lastStatusKey = key;
        StatusChanged?.Invoke(status);
        PublishForOtherApps(status, s);
    }

    /// <summary>Tells other apps what plays and at what resolution: <see cref="PublishedState"/>.</summary>
    private void PublishForOtherApps(EngineStatus status, OrchestratorSnapshot s)
    {
        string state = status.State switch
        {
            OverallState.Ok => "ok",
            OverallState.Equalized => "equalized",
            OverallState.Attention => "attention",
            OverallState.Problem => "problem",
            _ => "inactive",
        };
        _published.Write(new PublishedState(Environment.ProcessId, _processStart, DateTime.UtcNow, state, status.Headline,
            _dac?.Endpoint.Id ?? "", status.DacName, status.DacRate, s.AmazonPlaying,
            s.PlayingQuality, s.Playing, s.BestQuality, s.Best, _verdict.State, _verdict.Text,
            s.Reload != ReloadPhase.None, _dacInUseBy));
    }

    private void ShutDown()
    {
        _orchestrator?.Stop();   // never leave Amazon muted
        _integrity?.Dispose();
        _media.Dispose();
        _published.Remove();
        if (_dac is { IsPresent: true } dac && dac.CurrentRate != dac.MaxRate && EasyEqualizerjkReader.DacInUse(dac.Endpoint.Id))
            Report(L.T($"Al salir no toco el DAC: {EasyEqualizerjkState.Name} lo está usando", $"Leaving the DAC as it is on exit: {EasyEqualizerjkState.Name} is using it"));
        else if (_dac is { IsPresent: true } && _dac.CurrentRate != _dac.MaxRate)
        {
            var error = _dac.SetRate(_dac.MaxRate);
            Report(error is null ? L.T($"Al salir dejo el DAC al máximo ({Khz(_dac.MaxRate)})", $"On exit the DAC is left at its maximum ({Khz(_dac.MaxRate)})") : L.T($"Al salir no pude dejar el DAC al máximo ({error})", $"On exit the DAC could not be left at its maximum ({error})"));
        }
        Report(L.T("AMZ_Music_BitPerfect detenido", "AMZ_Music_BitPerfect stopped"));
    }

    private static string Khz(int rate) => rate > 0 ? $"{rate / 1000.0:0.#} kHz" : "?";

    private void Report(string message) => Activity?.Invoke(message);

    private void Safe(Action action)
    {
        try { action(); }
        catch (Exception ex) { Report(L.T($"Error interno: {ex.GetType().Name}: {ex.Message}", $"Internal error: {ex.GetType().Name}: {ex.Message}")); }
    }
}
