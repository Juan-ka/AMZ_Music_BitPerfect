using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AMZ_Music_BitPerfect.Core;

/// <summary>
/// What this app tells other apps about what is playing, in
/// %LOCALAPPDATA%\AMZ_Music_BitPerfect\estado.json. Written whole (to a temporary
/// file, then moved over the old one) each time something it shows changes, and
/// removed when the app closes. <see cref="Updated"/> is the time of that change,
/// not a heartbeat: a reader checks that <see cref="ProcessId"/> is still running
/// with the same <see cref="ProcessStart"/> (after a crash the file stays behind).
/// <para>
/// Format version 1 (JSON, UTF-8, camelCase keys): version, app, appVersion,
/// processId, processStart and updated (ISO 8601, UTC), state ("inactive", "ok",
/// "equalized", "attention", "problem"), headline, dac {endpointId, name, rate},
/// amazonPlaying, playing and best (null, or {quality, bits, rate}: what Amazon
/// decodes and its best version), verification {state ("silent", "intact",
/// "altered", "notVerifiable", "equalized"), text}, reloading and dacInUseBy (null,
/// or the app using the DAC, during which its rate is not changed). Version 1 only
/// gains fields; a change that breaks readers raises the version. The headline and
/// verification text are for people, in the interface language (Spanish or English):
/// readers should rely on the codes.
/// </para>
/// </summary>
public sealed record PublishedState(
    int ProcessId,
    DateTime ProcessStart,
    DateTime Updated,
    string State,
    string Headline,
    string DacEndpointId,
    string DacName,
    int DacRate,
    bool AmazonPlaying,
    string PlayingQuality,
    AudioFormat Playing,
    string BestQuality,
    AudioFormat Best,
    IntegrityState Verification,
    string VerificationText,
    bool Reloading,
    string? DacInUseBy)
{
    public const int Version = 1;
    public const string AppName = "AMZ_Music_BitPerfect";
    public const string FileName = "estado.json";

    public static string NameOf(IntegrityState state) => state switch
    {
        IntegrityState.Silent => "silent",
        IntegrityState.Intact => "intact",
        IntegrityState.Altered => "altered",
        IntegrityState.NotVerifiable => "notVerifiable",
        IntegrityState.Equalized => "equalized",
        _ => "unknown",
    };

    public string ToJson(string appVersion)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteNumber("version", Version);
            w.WriteString("app", AppName);
            w.WriteString("appVersion", appVersion);
            w.WriteNumber("processId", ProcessId);
            w.WriteString("processStart", Utc(ProcessStart));
            w.WriteString("updated", Utc(Updated));
            w.WriteString("state", State);
            w.WriteString("headline", Headline);
            w.WriteStartObject("dac");
            w.WriteString("endpointId", DacEndpointId);
            w.WriteString("name", DacName);
            w.WriteNumber("rate", DacRate);
            w.WriteEndObject();
            w.WriteBoolean("amazonPlaying", AmazonPlaying);
            WriteFormat(w, "playing", PlayingQuality, Playing);
            WriteFormat(w, "best", BestQuality, Best);
            w.WriteStartObject("verification");
            w.WriteString("state", NameOf(Verification));
            w.WriteString("text", VerificationText);
            w.WriteEndObject();
            w.WriteBoolean("reloading", Reloading);
            if (DacInUseBy is null) w.WriteNull("dacInUseBy");
            else w.WriteString("dacInUseBy", DacInUseBy);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteFormat(Utf8JsonWriter w, string name, string quality, AudioFormat format)
    {
        if (!format.IsKnown)
        {
            w.WriteNull(name);
            return;
        }
        w.WriteStartObject(name);
        w.WriteString("quality", quality);
        w.WriteNumber("bits", format.Bits);
        w.WriteNumber("rate", format.Rate);
        w.WriteEndObject();
    }

    private static string Utc(DateTime time) =>
        (time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc))
            .ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
}
