using System.IO;
using System.Text.Json;
using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.App;

/// <summary>User settings, stored in %APPDATA%\AMZ_Music_BitPerfect\ajustes.json.</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string? DacEndpointId { get; set; }
    public bool ReloadEnabled { get; set; } = true;
    public bool ParkAtMaxWhenIdle { get; set; } = true;

    /// <summary>The first-run wizard was finished or closed (it can be opened again from the settings).</summary>
    public bool WizardCompleted { get; set; }

    /// <summary>"auto" (the Windows language: Spanish if it is Spanish, otherwise English), "es" or "en".</summary>
    public string Language { get; set; } = L.Automatic;

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AMZ_Music_BitPerfect");
    private static string FilePath => Path.Combine(Folder, "ajustes.json");

    public static AppSettings Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings()
                : new AppSettings();
        }
        catch (Exception)
        {
            return new AppSettings();   // a damaged file must not stop the app
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (IOException)
        {
            // Not saved this time: the setting still applies until the app closes.
        }
    }
}
