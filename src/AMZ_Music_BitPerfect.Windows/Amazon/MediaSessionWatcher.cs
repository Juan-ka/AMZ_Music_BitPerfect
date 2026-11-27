using Windows.Media.Control;

namespace AMZ_Music_BitPerfect.Windows.Amazon;

/// <summary>
/// Amazon Music's entry in Windows' media controls (the one in the volume
/// flyout): song title, artist and whether it is playing.
/// </summary>
public sealed class MediaSessionWatcher : IDisposable
{
    private readonly object _gate = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;

    public bool Available { get; private set; }

    /// <summary>Null while Amazon has no media session (closed, or nothing loaded yet).</summary>
    public bool? IsPlaying { get; private set; }

    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.SessionsChanged += (_, _) => Attach();
            Available = true;
            Attach();
        }
        catch (Exception)
        {
            Available = false;   // media controls unavailable: the engine falls back to audio sessions
        }
    }

    private void Attach()
    {
        var manager = _manager;
        if (manager is null) return;
        GlobalSystemMediaTransportControlsSession? found = null;
        try
        {
            found = manager.GetSessions().FirstOrDefault(s =>
                s.SourceAppUserModelId.Contains("AmazonMusic", StringComparison.OrdinalIgnoreCase) ||
                s.SourceAppUserModelId.Contains("Amazon Music", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception) { }

        lock (_gate)
        {
            if (ReferenceEquals(found, _session)) return;
            if (_session is not null)
            {
                _session.PlaybackInfoChanged -= OnPlaybackChanged;
                _session.MediaPropertiesChanged -= OnPropertiesChanged;
            }
            _session = found;
            if (found is null)
            {
                IsPlaying = null;
                Title = Artist = "";
                return;
            }
            found.PlaybackInfoChanged += OnPlaybackChanged;
            found.MediaPropertiesChanged += OnPropertiesChanged;
        }
        ReadPlayback();
        _ = ReadPropertiesAsync();
    }

    private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) => ReadPlayback();

    private void OnPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) => _ = ReadPropertiesAsync();

    private void ReadPlayback()
    {
        try
        {
            var status = _session?.GetPlaybackInfo()?.PlaybackStatus;
            IsPlaying = status is null ? null : status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        }
        catch (Exception) { }
    }

    private async Task ReadPropertiesAsync()
    {
        try
        {
            if (_session is not { } session) return;
            var properties = await session.TryGetMediaPropertiesAsync();
            Title = properties?.Title ?? "";
            Artist = properties?.Artist ?? "";
        }
        catch (Exception) { }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_session is null) return;
            _session.PlaybackInfoChanged -= OnPlaybackChanged;
            _session.MediaPropertiesChanged -= OnPropertiesChanged;
            _session = null;
        }
    }
}
