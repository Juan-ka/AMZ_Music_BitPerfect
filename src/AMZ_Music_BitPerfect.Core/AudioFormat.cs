using System.Text.RegularExpressions;

namespace AMZ_Music_BitPerfect.Core;

/// <summary>Bit depth and sample rate of a stream or of the DAC.</summary>
public readonly record struct AudioFormat(int Bits, int Rate)
{
    public bool IsKnown => Bits > 0 && Rate > 0;

    /// <summary>Higher rate wins; at equal rate, more bits win.</summary>
    public bool IsBetterThan(AudioFormat other) =>
        Rate > other.Rate || (Rate == other.Rate && Bits > other.Bits);

    public override string ToString() => IsKnown ? $"{Bits}/{Rate / 1000.0:0.#}k" : "?";
}

/// <summary>Amazon Music's quality codes as they appear in its log.</summary>
public static partial class AmazonQuality
{
    [GeneratedRegex(@"^(?<tier>U?HD)(?<rate>44|48|88|96|176|192)$", RegexOptions.IgnoreCase)]
    private static partial Regex LosslessCode();

    /// <summary>
    /// HD44 and HD48 are 16-bit FLAC; UHD44 to UHD192 are 24-bit FLAC.
    /// Anything else (LOW, MEDIUM, HIGH, UNKNOWN…) is lossy or unknown.
    /// </summary>
    public static bool IsLossless(string? code) => code is not null && LosslessCode().IsMatch(code);

    /// <summary>The format a lossless code decodes to, or an unknown format.</summary>
    public static AudioFormat FormatOf(string? code)
    {
        if (code is null) return default;
        var m = LosslessCode().Match(code);
        if (!m.Success) return default;
        int rate = m.Groups["rate"].Value switch
        {
            "44" => 44100,
            "48" => 48000,
            "88" => 88200,
            "96" => 96000,
            "176" => 176400,
            _ => 192000,
        };
        bool ultra = m.Groups["tier"].Value.Equals("UHD", StringComparison.OrdinalIgnoreCase);
        return new AudioFormat(ultra ? 24 : 16, rate);
    }
}
