using System.Globalization;
using System.Text.Json;

namespace AMZ_Music_BitPerfect.Core;

/// <summary>
/// A request from a compatible equalizer to play through another output (format
/// version 1). Without one, the app works exactly as before.
/// </summary>
public sealed record PlayRequest(string EndpointId, string Name, DateTime Requested)
{
    public const string FileName = "peticion.json";

    /// <summary>A request counts only this long after it is made: a file left behind is not obeyed later.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(10);

    /// <summary>The request in the file, or null if it is not one this app knows.</summary>
    public static PlayRequest? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out int v) || v != 1)
                return null;
            if (Text(root, "app") != "EasyEqualizerjk" || Text(root, "action") != "playOn") return null;
            var endpointId = Text(root, "endpointId");
            if (EasyEqualizerjkState.FileNameFor(endpointId) is null) return null;   // not an audio endpoint id
            if (!DateTime.TryParse(Text(root, "requested"), CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var requested))
                return null;
            return new PlayRequest(endpointId, Text(root, "name"), requested);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}

/// <summary>Hands out each request once, while it is recent.</summary>
public sealed class PlayRequests
{
    private static readonly TimeSpan ClockSlack = TimeSpan.FromSeconds(5);
    private DateTime _lastTaken = DateTime.MinValue;

    /// <summary>
    /// The request to act on now, or null: no file, not a request
    /// this app knows, too old, from the future or already taken.
    /// </summary>
    public PlayRequest? Take(string? json, DateTime nowUtc)
    {
        if (json is null || PlayRequest.Parse(json) is not { } request) return null;
        if (request.Requested <= _lastTaken) return null;
        var age = nowUtc - request.Requested;
        if (age > PlayRequest.MaxAge || age < -ClockSlack) return null;
        _lastTaken = request.Requested;
        return request;
    }
}
