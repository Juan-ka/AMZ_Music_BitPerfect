namespace AmazonBitPerfect.Core;

public sealed record OrchestratorSettings
{
    /// <summary>Restart a song once when Amazon prepared a worse version than exists.</summary>
    public bool ReloadEnabled { get; init; } = true;

    /// <summary>While Amazon is paused or stopped, keep the DAC at its maximum.</summary>
    public bool ParkAtMaxWhenIdle { get; init; } = true;

    public TimeSpan IdleDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Amazon's Previous restarts the current song only after a few seconds; earlier it goes back.</summary>
    public TimeSpan RestartAfter { get; init; } = TimeSpan.FromSeconds(4.5);

    public TimeSpan CapabilityTimeout { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan NextRetryDelay { get; init; } = TimeSpan.FromSeconds(1.5);
}

public enum ReloadPhase
{
    None,
    /// <summary>Waiting until the song has played long enough for Previous to restart it.</summary>
    WaitingToRestart,
    /// <summary>DAC raised to its maximum; waiting for Amazon to register the new capability.</summary>
    RaisingDac,
    /// <summary>Previous sent; waiting for the song to start again.</summary>
    WaitingRestart,
    /// <summary>Previous went to the song before; sending Next to come back.</summary>
    ReturningFromPrevious,
}

public sealed record OrchestratorSnapshot(
    string Asin,
    string PlayingQuality,
    AudioFormat Playing,
    string BestQuality,
    AudioFormat Best,
    int DacRate,
    bool AmazonPlaying,
    bool ParkedAtMax,
    bool ExclusiveMode,
    bool ExclusiveOutput,
    ReloadPhase Reload);

/// <summary>
/// Decides what to do with the DAC from what Amazon logs. Rules found in Phase 0:
/// <list type="bullet">
/// <item>In shared mode Amazon reopens its output by itself when the DAC's format changes.</item>
/// <item>Amazon records the DAC's rate when it (re)builds its queue — at playback start,
/// when a song is chosen and on Previous — and prepares every upcoming song with it.</item>
/// <item>Bit-perfect needs the DAC at the rate of what is actually decoded.</item>
/// </list>
/// Single-threaded: call every method from the same thread.
/// </summary>
public sealed class Orchestrator
{
    private readonly IDacControl _dac;
    private readonly IPlayerControl _player;
    private readonly IClock _clock;
    private OrchestratorSettings _settings;

    // Current playback.
    private string _asin = "";
    private string _previousAsin = "";
    private DateTime _trackStartedAt;
    private AttributesUpdated? _attributes;

    // Amazon and DAC state.
    private bool _amazonPlaying;
    private bool _playingKnown;
    private DateTime? _notPlayingSince;
    private bool _parkedAtMax;
    private bool _exclusiveMode;
    private bool _exclusiveOutput;
    private AudioFormat _capability;

    // Reload.
    private ReloadPhase _phase = ReloadPhase.None;
    private DateTime _deadline;
    private string _reloadAsin = "";
    private string _asinBeforeReload = "";
    private string _intermediateAsin = "";
    private int _nextAttempts;
    private readonly HashSet<string> _reloaded = new(StringComparer.OrdinalIgnoreCase);

    private string _lastReport = "";

    public Orchestrator(IDacControl dac, IPlayerControl player, IClock clock, OrchestratorSettings? settings = null)
    {
        _dac = dac;
        _player = player;
        _clock = clock;
        _settings = settings ?? new OrchestratorSettings();
    }

    /// <summary>Human-readable account of each decision (Spanish, for the activity log and the UI).</summary>
    public event Action<string>? Activity;

    public OrchestratorSettings Settings => _settings;

    public void UpdateSettings(OrchestratorSettings settings)
    {
        _settings = settings;
        if (!settings.ReloadEnabled && _phase != ReloadPhase.None) EndReload("recarga desactivada en los ajustes");
    }

    public OrchestratorSnapshot Snapshot => new(
        _asin,
        _attributes?.Quality ?? "",
        PlayingFormat(_attributes),
        _attributes?.BestQuality ?? "",
        BestFormat(_attributes),
        _dac.CurrentRate,
        _amazonPlaying,
        _parkedAtMax,
        _exclusiveMode,
        _exclusiveOutput,
        _phase);

    /// <summary>Rebuilds state from log lines written before the app started, without acting.</summary>
    public void Prime(AmazonEvent e) => Apply(e);

    /// <summary>
    /// Acts on the state rebuilt by <see cref="Prime"/> (call once, after priming and
    /// <see cref="SetPlaying"/>). If Amazon is not playing, the DAC goes straight to its
    /// maximum instead of the paused song's rate, as after a pause.
    /// </summary>
    public void Start()
    {
        if (!_amazonPlaying && _settings.ParkAtMaxWhenIdle)
            Park("Amazon no está sonando: DAC al máximo para que la próxima música se prepare en la mejor calidad");
        else
            Evaluate();
    }

    public void Handle(AmazonEvent e)
    {
        string asinBefore = _asin;
        Apply(e);
        switch (e)
        {
            case TrackStarted started:
                OnTrackStarted(started, asinBefore);
                break;
            case AttributesUpdated { IsKnown: true }:
                Evaluate();
                break;
            case CapabilityUpdated capability when _phase == ReloadPhase.RaisingDac && capability.Capability.Rate == _dac.MaxRate:
                SendPrevious();
                break;
            case TrackInitialized initialized when _phase == ReloadPhase.ReturningFromPrevious && _nextAttempts == 0
                                                   && initialized.Asin.Equals(_intermediateAsin, StringComparison.OrdinalIgnoreCase):
                SendNext();
                break;
            case ExclusiveModeChanged { Enabled: true }:
                Report("Aviso: el modo exclusivo de Amazon está activado. No aporta nada con esta app y Amazon lo abandona al primer cambio de frecuencia; conviene desactivarlo.");
                break;
            case OutputOpened { Exclusive: true } opened:
                Report($"Amazon abrió el DAC en modo exclusivo a {Khz(opened.Rate)}: no se puede verificar el bit-perfect hasta que vuelva a modo compartido.");
                break;
        }
    }

    /// <summary>Whether Amazon is playing (from Windows' media controls or its audio session).</summary>
    public void SetPlaying(bool playing)
    {
        // The first call always counts: "not playing" at startup must start the idle timer.
        if (_playingKnown && playing == _amazonPlaying) return;
        _playingKnown = true;
        _amazonPlaying = playing;
        if (playing)
        {
            // Resuming: back to the song's rate, whether the DAC was parked or not.
            _notPlayingSince = null;
            _parkedAtMax = false;
            Evaluate();
        }
        else
        {
            _notPlayingSince = _clock.Now;
        }
    }

    /// <summary>Call regularly (every 100–200 ms): runs timeouts and the idle rule.</summary>
    public void Tick()
    {
        var now = _clock.Now;
        switch (_phase)
        {
            case ReloadPhase.WaitingToRestart when now >= _deadline:
                RaiseDacForRestart();
                break;
            case ReloadPhase.RaisingDac when now >= _deadline:
                SendPrevious();   // capability log line not seen; try anyway
                break;
            case ReloadPhase.WaitingRestart when now >= _deadline:
                EndReload("Amazon no reinició la pista");
                Evaluate();
                break;
            case ReloadPhase.ReturningFromPrevious when now >= _deadline:
                if (_nextAttempts < 3) SendNext();
                else
                {
                    EndReload("Amazon no volvió a la pista con «siguiente»");
                    Evaluate();
                }
                break;
        }

        if (!_amazonPlaying && _phase == ReloadPhase.None && _settings.ParkAtMaxWhenIdle && !_parkedAtMax
            && _notPlayingSince is { } since && now - since >= _settings.IdleDelay)
            Park("Amazon en pausa: DAC al máximo para que la próxima música se prepare en la mejor calidad");
    }

    private void Park(string why)
    {
        _parkedAtMax = true;
        SwitchTo(_dac.MaxRate, why);
    }

    // ---- State ---------------------------------------------------------------

    private void Apply(AmazonEvent e)
    {
        switch (e)
        {
            case TrackStarted started:
                if (!started.Asin.Equals(_asin, StringComparison.OrdinalIgnoreCase)) _previousAsin = _asin;
                _asin = started.Asin;
                _trackStartedAt = started.Time;
                _attributes = null;   // never pair the previous song's attributes with this one
                break;
            case AttributesUpdated { IsKnown: true } attributes when _asin.Length > 0:
                _attributes = attributes;
                break;
            case CapabilityUpdated capability:
                _capability = capability.Capability;
                break;
            case ExclusiveModeChanged exclusive:
                _exclusiveMode = exclusive.Enabled;
                break;
            case OutputOpened opened:
                _exclusiveOutput = opened.Exclusive;
                break;
        }
    }

    private static AudioFormat PlayingFormat(AttributesUpdated? a) =>
        a is not null && AmazonQuality.IsLossless(a.Quality) ? AmazonQuality.FormatOf(a.Quality) : default;

    private static AudioFormat BestFormat(AttributesUpdated? a) =>
        a is null ? default : AmazonQuality.IsLossless(a.BestQuality) ? AmazonQuality.FormatOf(a.BestQuality) : a.Best;

    // ---- Decisions -----------------------------------------------------------

    private void Evaluate()
    {
        if (_phase != ReloadPhase.None || _attributes is not { } a) return;
        // Parked at the maximum during a pause: Amazon logs its attributes again
        // when it reopens the output, but the DAC must stay up until playback resumes.
        if (_parkedAtMax && !_amazonPlaying) return;
        var best = BestFormat(a);

        if (!AmazonQuality.IsLossless(a.Quality))
        {
            // Lossy fast start (LOW after a resume or seek): aim at the best lossless
            // version so it plays untouched as soon as Amazon switches to it.
            if (best.IsKnown) SwitchTo(Math.Min(best.Rate, _dac.MaxRate), $"Amazon arranca en calidad {a.Quality} (con pérdida); preparo el DAC para {a.BestQuality}");
            return;
        }

        var playing = PlayingFormat(a);
        bool reachable = best.IsKnown && best.Rate <= _dac.MaxRate;
        if (_settings.ReloadEnabled && reachable && best.IsBetterThan(playing) && !_reloaded.Contains(_asin))
        {
            StartReload(a, playing);
            return;
        }
        if (best.IsBetterThan(playing) && _reloaded.Contains(_asin))
            Report($"{_asin}: suena {a.Quality} aunque existe {a.BestQuality}; mantengo el bit-perfect de lo que suena");
        SwitchTo(playing.Rate, $"{_asin} suena en {a.Quality} ({playing})");
    }

    private void OnTrackStarted(TrackStarted started, string asinBefore)
    {
        switch (_phase)
        {
            case ReloadPhase.None:
                return;   // wait for its attributes
            case ReloadPhase.WaitingToRestart or ReloadPhase.RaisingDac:
                EndReload("has cambiado de pista: cancelo la recarga");
                return;
            case ReloadPhase.WaitingRestart:
                if (started.Asin.Equals(_reloadAsin, StringComparison.OrdinalIgnoreCase))
                    EndReload($"{_reloadAsin} reiniciada; Amazon vuelve a preparar la cola en la mejor calidad");
                else if (started.Asin.Equals(_asinBeforeReload, StringComparison.OrdinalIgnoreCase))
                {
                    // Previous went to the song before instead of restarting: come back with
                    // Next once that song is ready (a Next sent while it loads can be ignored).
                    _phase = ReloadPhase.ReturningFromPrevious;
                    _intermediateAsin = started.Asin;
                    _nextAttempts = 0;
                    _deadline = _clock.Now + _settings.CapabilityTimeout;
                    Report($"Amazon fue a la pista anterior ({started.Asin}); vuelvo con «siguiente»");
                }
                else
                    EndReload("has cambiado de pista: cancelo la recarga");
                return;
            case ReloadPhase.ReturningFromPrevious:
                if (started.Asin.Equals(_reloadAsin, StringComparison.OrdinalIgnoreCase))
                    EndReload($"{_reloadAsin} recargada; Amazon vuelve a preparar la cola en la mejor calidad");
                else if (!started.Asin.Equals(_intermediateAsin, StringComparison.OrdinalIgnoreCase))
                    EndReload("has cambiado de pista: cancelo la recarga");
                return;
        }
    }

    // ---- Reload --------------------------------------------------------------

    private void StartReload(AttributesUpdated a, AudioFormat playing)
    {
        _reloadAsin = _asin;
        _asinBeforeReload = _previousAsin;
        _phase = ReloadPhase.WaitingToRestart;
        var restartAt = _trackStartedAt + _settings.RestartAfter;
        _deadline = restartAt > _clock.Now ? restartAt : _clock.Now;
        Report($"{_asin}: Amazon la preparó en {a.Quality} pero existe {a.BestQuality}; la reiniciaré con el DAC al máximo para que prepare la mejor versión");
        // Meanwhile, the prepared version arrives untouched.
        SwitchTo(playing.Rate, $"mientras tanto, bit-perfect de {a.Quality}");
    }

    private void RaiseDacForRestart()
    {
        _phase = ReloadPhase.RaisingDac;
        _deadline = _clock.Now + _settings.CapabilityTimeout;
        if (_dac.CurrentRate == _dac.MaxRate && _capability.Rate == _dac.MaxRate)
        {
            SendPrevious();
            return;
        }
        SwitchTo(_dac.MaxRate, "DAC al máximo antes de reiniciar la pista");
    }

    private void SendPrevious()
    {
        _reloaded.Add(_reloadAsin);   // at most one restart per song
        _phase = ReloadPhase.WaitingRestart;
        _deadline = _clock.Now + _settings.CommandTimeout;
        Report(_player.Previous() ? "«anterior» enviado para reiniciar la pista" : "no se pudo enviar «anterior» a Amazon");
    }

    private void SendNext()
    {
        _nextAttempts++;
        _deadline = _clock.Now + _settings.NextRetryDelay;
        Report(_player.Next() ? $"«siguiente» enviado (intento {_nextAttempts})" : "no se pudo enviar «siguiente» a Amazon");
    }

    private void EndReload(string why)
    {
        _phase = ReloadPhase.None;
        _intermediateAsin = "";
        _nextAttempts = 0;
        Report(why);
    }

    // ---- DAC -----------------------------------------------------------------

    private void SwitchTo(int rate, string why)
    {
        if (rate <= 0) return;
        _parkedAtMax = _parkedAtMax && rate == _dac.MaxRate;
        int current = _dac.CurrentRate;
        if (current == rate) return;
        var error = _dac.SetRate(rate);
        Report(error is null
            ? $"DAC de {Khz(current)} a {Khz(rate)}: {why}"
            : $"No se pudo poner el DAC a {Khz(rate)} ({error})");
    }

    private static string Khz(int rate) => rate > 0 ? $"{rate / 1000.0:0.#} kHz" : "?";

    private void Report(string message)
    {
        if (message == _lastReport) return;
        _lastReport = message;
        Activity?.Invoke(message);
    }
}
