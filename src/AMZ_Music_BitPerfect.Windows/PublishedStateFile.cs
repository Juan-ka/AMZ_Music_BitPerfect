using System.Text;
using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.Windows;

/// <summary>
/// Keeps %LOCALAPPDATA%\AMZ_Music_BitPerfect\estado.json up to date for other apps
/// (see <see cref="PublishedState"/>). Never fails: if the file is busy, the newest
/// state is written on the next <see cref="Flush"/>.
/// </summary>
public sealed class PublishedStateFile
{
    private readonly string _path;
    private readonly string _appVersion;
    private string? _pending;

    public PublishedStateFile(string? folder = null)
    {
        folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), PublishedState.AppName);
        _path = Path.Combine(folder, PublishedState.FileName);
        _appVersion = typeof(PublishedStateFile).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "";
    }

    public string FilePath => _path;

    public void Write(PublishedState state)
    {
        _pending = state.ToJson(_appVersion);
        Flush();
    }

    /// <summary>Writes the last state if it could not be written before.</summary>
    public void Flush()
    {
        if (_pending is null) return;
        string temporary = _path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(temporary, _pending, new UTF8Encoding(false));
            File.Move(temporary, _path, overwrite: true);   // whole or nothing for a reader
            _pending = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The app closes: nothing is playing through it any more.</summary>
    public void Remove()
    {
        _pending = null;
        foreach (var file in new[] { _path, _path + ".tmp" })
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
