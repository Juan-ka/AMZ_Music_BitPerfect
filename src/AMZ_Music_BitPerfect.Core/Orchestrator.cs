namespace AMZ_Music_BitPerfect.Core;

public sealed record OrchestratorSettings
{
    /// <summary>Reload a song once when Amazon prepared a worse version than exists.</summary>
    public bool ReloadEnabled { get; init; } = true;

    /// <summary>While Amazon is paused or stopped, keep the DAC at its maximum.</summary>
    public bool ParkAtMaxWhenIdle { get; init; } = true;

    public TimeSpan IdleDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Longest wait for Amazon to see the DAC at its maximum before sending Previous anyway.</summary>
    public TimeSpan CapabilityTimeout { get; init; } = TimeSpan.FromSeconds(2);

    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan NextRetryDelay { get; init; } = TimeSpan.FromSeconds(1.5);

    /// <summary>Once the song plays again, how long to wait for Amazon to reopen the DAC at its rate before giving the sound back anyway.</summary>
    public TimeSpan OutputTimeout { get; init; } = TimeSpan.FromSeconds(1.5);

    /// <summary>Amazon is never kept muted longer than this, whatever happens.</summary>
    public TimeSpan MaxSilence { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>A click Amazon logs this soon after the app sent the same command is the app's own.</summary>
    public TimeSpan OwnCommandWindow { get; init; } = TimeSpan.FromSeconds(1);
}

public enum ReloadPhase
{
    None,
    /// <summary>Amazon muted and the DAC raised to its maximum; waiting for Amazon to register it.</summary>
    RaisingDac,
    /// <summary>Previous sent; waiting for Amazon to go to the song before (or to restart this one).</summary>
    WaitingRestart,
    /// <summary>Previous went to the song before; sending Next to come back.</summary>
    ReturningFromPrevious,
    /// <summary>The song plays again in its best version: DAC to its rate, then the sound comes back.</summary>
    Settling,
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
    ReloadPhase Reload,
    bool Reloaded = false);

/// <summary>
/// Decides what to do with the DAC from what Amazon logs. Rules found in Phase 0:
/// <list type="bullet">
/// <item>In shared mode Amazon reopens its output by itself when the DAC's format changes.</item>
/// <item>Amazon records the DAC's rate when it (re)builds its queue — at playback start,
/// when a song is chosen and on Previous — and prepares every upcoming song with it.
/// Previous rebuilds the queue also when it goes to the song before.</item>
/// <item>Bit-perfect needs the DAC at the rate of what is actually decoded.</item>
/// </list>
/// When a song was prepared worse than its best version, the reload is silent: Amazon
/// is muted, the DAC goes to its maximum, Previous (and Next to come back if it went to
/// the song before) makes Amazon prepare it again, and the sound returns once the DAC
/// is at the new version's rate. About two seconds of silence instead of a restart.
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
    private AttributesUpdated? _attributes;

    // Amazon and DAC state.
    private bool _amazonPlaying;
    private bool _playingKnown;
    private DateTime? _notPlayingSince;
    private bool _parkedAtMax;
    private bool _exclusiveMode;
    private bool _exclusiveOutput;
    private AudioFormat _capability;
    private string? _dacBusyBy;

    // Reload.
    private ReloadPhase _phase = ReloadPhase.None;
    private DateTime _deadline;
    private string _reloadAsin = "";
    private string _intermediateAsin = "";
    private int _nextAttempts;
    private bool _awaitingOutput;
    private bool _muted;
    private DateTime _mutedAt;
    private DateTime _previousSentAt = DateTime.MinValue;
    private DateTime _nextSentAt = DateTime.MinValue;
    // The song reloaded during its current play: it is not reloaded again (no loops if
    // Amazon keeps preparing it worse), until another song plays. Picking it again later
    // is a new chance, e.g. after reopening Amazon.
    private string _reloadedAsin = "";

    private string _lastReport = "";

    public Orchestrator(IDacControl dac, IPlayerControl player, IClock clock, OrchestratorSettings? settings = null)
    {
        _dac = dac;
        _player = player;
        _clock = clock;
        _settings = settings ?? new OrchestratorSettings();
    }

    /// <summary>Human-readable account of each decision (in the interface language, for the activity log and the UI).</summary>
    public event Action<string>? Activity;

    public OrchestratorSettings Settings => _settings;

    public void UpdateSettings(OrchestratorSettings settings)
    {
        _settings = settings;
        if (!settings.ReloadEnabled && _phase != ReloadPhase.None) EndReload(L.T("recarga desactivada en los ajustes", "reload turned off in the settings"));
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
        _phase,
        WasReloaded(_asin));

    private bool WasReloaded(string asin) =>
        _reloadedAsin.Length > 0 && _reloadedAsin.Equals(asin, StringComparison.OrdinalIgnoreCase);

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
            Park(L.T("Amazon no está sonando: DAC al máximo para que la próxima música se prepare en la mejor calidad", "Amazon is not playing: DAC at its maximum so the next music is prepared in the best quality"));
        else
            Evaluate();
    }

    /// <summary>Gives Amazon its sound back if a reload left it muted (the app is closing).</summary>
    public void Stop()
    {
        if (_phase != ReloadPhase.None) EndReload(L.T("la app se cierra: cancelo la recarga", "the app is closing: reload cancelled"));
    }

    public void Handle(AmazonEvent e)
    {
        Apply(e);
        switch (e)
        {
            case TrackStarted started:
                OnTrackStarted(started);
                break;
            case AttributesUpdated { IsKnown: true } attributes:
                if (_phase == ReloadPhase.Settling) OnReloadedAttributes(attributes);
                else Evaluate();
                break;
            case CapabilityUpdated capability when _phase == ReloadPhase.RaisingDac && capability.Capability.Rate == _dac.MaxRate:
                SendPrevious();
                break;
            // Amazon ignores Next until the song after the one it went back to is ready.
            // Seen live: the song before is initialised first and the reloaded one about 1 s
            // later, in the rebuilt queue (a new instance); Next works from that moment.
            case TrackInitialized initialized when _phase == ReloadPhase.ReturningFromPrevious && _nextAttempts == 0
                                                   && initialized.Asin.Equals(_reloadAsin, StringComparison.OrdinalIgnoreCase):
                SendNext();
                break;
            case OutputOpened opened when _phase == ReloadPhase.Settling && _awaitingOutput && opened.Rate == _dac.CurrentRate:
                FinishReload();
                break;
            case UserCommand command when _phase != ReloadPhase.None && !IsOwn(command):
                EndReload(L.T("has usado Amazon durante la recarga: la cancelo", "you used Amazon during the reload: reload cancelled"));
                break;
            case ExclusiveModeChanged { Enabled: true }:
                Report(L.T("Aviso: el modo exclusivo de Amazon está activado. No aporta nada con esta app y Amazon lo abandona al primer cambio de frecuencia; conviene desactivarlo.", "Warning: Amazon's exclusive mode is on. It adds nothing with this app and Amazon drops it at the first rate change; better turn it off."));
                break;
            case OutputOpened { Exclusive: true } opened:
                Report(L.T($"Amazon abrió el DAC en modo exclusivo a {Khz(opened.Rate)}: no se puede verificar el bit-perfect hasta que vuelva a modo compartido.", $"Amazon opened the DAC in exclusive mode at {Khz(opened.Rate)}: bit-perfect cannot be verified until it goes back to shared mode."));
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

    /// <summary>
    /// Another app is using the DAC (a compatible equalizer), or null when it is free.
    /// Meanwhile the DAC's format is not
    /// changed and no reload starts: changing it would break the other app's audio. When
    /// the DAC is free again it goes where it should (the song's rate, or the maximum after
    /// a while in pause).
    /// </summary>
    public void SetDacBusy(string? by)
    {
        if (by == _dacBusyBy) return;
        _dacBusyBy = by;
        if (by is not null)
        {
            if (_phase != ReloadPhase.None) EndReload(L.T($"{by} está usando el DAC: cancelo la recarga", $"{by} is using the DAC: reload cancelled"));
            Report(L.T($"{by} está usando el DAC: no cambio su frecuencia hasta que termine", $"{by} is using the DAC: its rate stays as it is until it finishes"));
            return;
        }
        Report(L.T("El DAC vuelve a estar libre", "The DAC is free again"));
        if (_amazonPlaying) Evaluate();
    }

    /// <summary>Call regularly (every 100–200 ms): runs timeouts and the idle rule.</summary>
    public void Tick()
    {
        var now = _clock.Now;
        if (_muted && now - _mutedAt >= _settings.MaxSilence)
        {
            EndReload(L.T("la recarga tardaba demasiado: devuelvo el sonido", "the reload was taking too long: sound restored"));
            Evaluate();
        }

        switch (_phase)
        {
            case ReloadPhase.RaisingDac when now >= _deadline:
                SendPrevious();   // capability log line not seen; try anyway
                break;
            case ReloadPhase.WaitingRestart when now >= _deadline:
                EndReload(L.T("Amazon no respondió a «anterior»", "Amazon did not respond to “previous”"));
                Evaluate();
                break;
            case ReloadPhase.ReturningFromPrevious when now >= _deadline:
                if (_nextAttempts < 3) SendNext();
                else
                {
                    EndReload(L.T("Amazon no volvió a la canción con «siguiente»", "Amazon did not go back to the song with “next”"));
                    Evaluate();
                }
                break;
            case ReloadPhase.Settling when now >= _deadline:
                if (_awaitingOutput) FinishReload();
                else
                {
                    EndReload(L.T("Amazon no informó de la calidad tras la recarga: devuelvo el sonido", "Amazon did not report the quality after the reload: sound restored"));
                    Evaluate();
                }
                break;
        }

        if (!_amazonPlaying && _phase == ReloadPhase.None && _settings.ParkAtMaxWhenIdle && !_parkedAtMax && _dacBusyBy is null
            && _notPlayingSince is { } since && now - since >= _settings.IdleDelay)
            Park(L.T("Amazon en pausa: DAC al máximo para que la próxima música se prepare en la mejor calidad", "Amazon paused: DAC at its maximum so the next music is prepared in the best quality"));
    }

    private void Park(string why)
    {
        if (_dacBusyBy is not null) return;   // parks once the DAC is free
        _parkedAtMax = true;
        SwitchTo(_dac.MaxRate, why);
    }

    // ---- State ---------------------------------------------------------------

    private void Apply(AmazonEvent e)
    {
        switch (e)
        {
            case TrackStarted started:
                _asin = started.Asin;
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
        if (_dacBusyBy is not null || _phase != ReloadPhase.None || _attributes is not { } a) return;
        // Parked at the maximum during a pause: Amazon logs its attributes again
        // when it reopens the output, but the DAC must stay up until playback resumes.
        if (_parkedAtMax && !_amazonPlaying) return;
        var best = BestFormat(a);

        if (!AmazonQuality.IsLossless(a.Quality))
        {
            // Lossy fast start (LOW after a resume or seek): aim at the best lossless
            // version so it plays untouched as soon as Amazon switches to it.
            if (best.IsKnown) SwitchTo(Math.Min(best.Rate, _dac.MaxRate), L.T($"Amazon arranca en calidad {a.Quality} (con pérdida); preparo el DAC para {a.BestQuality}", $"Amazon starts in {a.Quality} quality (lossy); getting the DAC ready for {a.BestQuality}"));
            return;
        }

        var playing = PlayingFormat(a);
        bool reachable = best.IsKnown && best.Rate <= _dac.MaxRate;
        if (_settings.ReloadEnabled && reachable && best.IsBetterThan(playing) && !WasReloaded(_asin))
        {
            StartReload(a);
            return;
        }
        if (best.IsBetterThan(playing) && WasReloaded(_asin))
            Report(L.T($"{_asin}: suena {a.Quality} aunque existe {a.BestQuality}; mantengo el bit-perfect de lo que suena", $"{_asin}: playing {a.Quality} although {a.BestQuality} exists; keeping what plays bit-perfect"));
        SwitchTo(playing.Rate, L.T($"{_asin} suena en {a.Quality} ({playing})", $"{_asin} plays in {a.Quality} ({playing})"));
    }

    private void OnTrackStarted(TrackStarted started)
    {
        bool isReloadSong = started.Asin.Equals(_reloadAsin, StringComparison.OrdinalIgnoreCase);
        switch (_phase)
        {
            case ReloadPhase.None:
                if (!WasReloaded(started.Asin)) _reloadedAsin = "";   // another song: a new chance for any
                return;   // wait for its attributes
            case ReloadPhase.RaisingDac:
                // Before our Previous: the user changed song, or this one ended.
                CancelForAnotherSong();
                return;
            case ReloadPhase.WaitingRestart:
                if (isReloadSong)
                    BeginSettling();   // Previous restarted it (it was the first of the list)
                else
                {
                    // Previous went to the song before (silently): come back with Next as soon
                    // as Amazon has prepared the reloaded song again (an earlier Next is ignored).
                    // If that line never shows up, Next is sent anyway when the deadline passes.
                    _phase = ReloadPhase.ReturningFromPrevious;
                    _intermediateAsin = started.Asin;
                    _nextAttempts = 0;
                    _deadline = _clock.Now + _settings.CapabilityTimeout;
                    Report(L.T($"Amazon fue a la canción anterior ({started.Asin}) y ya preparó la cola de nuevo", $"Amazon went to the previous song ({started.Asin}) and has prepared the queue again"));
                }
                return;
            case ReloadPhase.ReturningFromPrevious:
                if (isReloadSong) BeginSettling();
                else if (!started.Asin.Equals(_intermediateAsin, StringComparison.OrdinalIgnoreCase))
                    CancelForAnotherSong();
                return;
            case ReloadPhase.Settling:
                if (!isReloadSong) CancelForAnotherSong();
                return;
        }
    }

    private void CancelForAnotherSong()
    {
        EndReload(L.T("has cambiado de canción: cancelo la recarga", "you changed song: reload cancelled"));
        _reloadedAsin = "";
    }

    // ---- Reload --------------------------------------------------------------

    private void StartReload(AttributesUpdated a)
    {
        _reloadAsin = _asin;
        _phase = ReloadPhase.RaisingDac;
        _deadline = _clock.Now + _settings.CapabilityTimeout;
        Report(L.T($"{_asin}: Amazon la preparó en {a.Quality} pero existe {a.BestQuality}; la recargo en silencio con el DAC al máximo", $"{_asin}: Amazon prepared it in {a.Quality} but {a.BestQuality} exists; reloading it silently with the DAC at its maximum"));
        Mute();
        if (_dac.CurrentRate == _dac.MaxRate && _capability.Rate == _dac.MaxRate)
        {
            SendPrevious();   // Amazon already sees the maximum
            return;
        }
        SwitchTo(_dac.MaxRate, L.T("DAC al máximo para que Amazon prepare la mejor versión", "DAC at its maximum so Amazon prepares the best version"));
    }

    private void SendPrevious()
    {
        _reloadedAsin = _reloadAsin;   // at most one reload per play of the song
        _phase = ReloadPhase.WaitingRestart;
        _deadline = _clock.Now + _settings.CommandTimeout;
        _previousSentAt = _clock.Now;
        if (_player.Previous())
            Report(L.T("«anterior» enviado para que Amazon vuelva a preparar la cola", "“previous” sent so Amazon prepares the queue again"));
        else
        {
            EndReload(L.T("no se pudo enviar «anterior» a Amazon", "could not send “previous” to Amazon"));
            Evaluate();
        }
    }

    private void SendNext()
    {
        _nextAttempts++;
        _deadline = _clock.Now + _settings.NextRetryDelay;
        _nextSentAt = _clock.Now;
        Report(_player.Next() ? L.T($"«siguiente» enviado para volver a la canción (intento {_nextAttempts})", $"“next” sent to go back to the song (attempt {_nextAttempts})") : L.T("no se pudo enviar «siguiente» a Amazon", "could not send “next” to Amazon"));
    }

    private void BeginSettling()
    {
        _phase = ReloadPhase.Settling;
        _awaitingOutput = false;
        _deadline = _clock.Now + _settings.CommandTimeout;   // waiting for its attributes
    }

    /// <summary>The song plays again: put the DAC at the new version's rate, then give the sound back.</summary>
    private void OnReloadedAttributes(AttributesUpdated a)
    {
        var best = BestFormat(a);
        if (!AmazonQuality.IsLossless(a.Quality))
        {
            // Lossy fast start: get the DAC ready for the lossless version and keep waiting.
            if (best.IsKnown) SwitchTo(Math.Min(best.Rate, _dac.MaxRate), L.T($"Amazon arranca en calidad {a.Quality} (con pérdida); preparo el DAC para {a.BestQuality}", $"Amazon starts in {a.Quality} quality (lossy); getting the DAC ready for {a.BestQuality}"));
            return;
        }
        var playing = PlayingFormat(a);
        if (best.IsBetterThan(playing))
        {
            EndReload(L.T($"{_asin}: Amazon no la mejoró ({a.Quality}); mantengo el bit-perfect de lo que suena", $"{_asin}: Amazon did not improve it ({a.Quality}); keeping what plays bit-perfect"));
            Evaluate();
            return;
        }
        int before = _dac.CurrentRate;
        SwitchTo(playing.Rate, L.T($"{_asin} suena en {a.Quality} ({playing})", $"{_asin} plays in {a.Quality} ({playing})"));
        if (_dac.CurrentRate == before)
        {
            FinishReload();   // no format change, nothing to wait for
            return;
        }
        _awaitingOutput = true;   // Amazon reopens the DAC at the new rate in about 0.4 s
        _deadline = _clock.Now + _settings.OutputTimeout;
    }

    private void FinishReload() =>
        EndReload(L.T($"{_reloadAsin} recargada: suena en su mejor versión y Amazon ha preparado la cola en la mejor calidad", $"{_reloadAsin} reloaded: it plays in its best version and Amazon has prepared the queue in the best quality"));

    private void EndReload(string why)
    {
        _phase = ReloadPhase.None;
        _intermediateAsin = "";
        _nextAttempts = 0;
        _awaitingOutput = false;
        Unmute();
        Report(why);
    }

    private void Mute()
    {
        if (_muted) return;
        _muted = _player.SetMuted(true);
        _mutedAt = _clock.Now;
    }

    private void Unmute()
    {
        if (!_muted) return;
        _player.SetMuted(false);
        _muted = false;
    }

    /// <summary>Our own Previous or Next, in case Amazon logs it like a click.</summary>
    private bool IsOwn(UserCommand command)
    {
        var now = _clock.Now;
        return command.Name switch
        {
            "PlayPreviousTrack" => now - _previousSentAt < _settings.OwnCommandWindow,
            "PlayNextTrack" => now - _nextSentAt < _settings.OwnCommandWindow,
            _ => false,
        };
    }

    // ---- DAC -----------------------------------------------------------------

    private void SwitchTo(int rate, string why)
    {
        if (rate <= 0 || _dacBusyBy is not null) return;
        _parkedAtMax = _parkedAtMax && rate == _dac.MaxRate;
        int current = _dac.CurrentRate;
        if (current == rate) return;
        var error = _dac.SetRate(rate);
        Report(error is null
            ? L.T($"DAC de {Khz(current)} a {Khz(rate)}: {why}", $"DAC from {Khz(current)} to {Khz(rate)}: {why}")
            : L.T($"No se pudo poner el DAC a {Khz(rate)} ({error})", $"Could not set the DAC to {Khz(rate)} ({error})"));
    }

    private static string Khz(int rate) => rate > 0 ? $"{rate / 1000.0:0.#} kHz" : "?";

    private void Report(string message)
    {
        if (message == _lastReport) return;
        _lastReport = message;
        Activity?.Invoke(message);
    }
}
