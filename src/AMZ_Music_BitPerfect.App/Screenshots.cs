#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AMZ_Music_BitPerfect.Core;
using AMZ_Music_BitPerfect.Windows;
using AMZ_Music_BitPerfect.Windows.Audio;

namespace AMZ_Music_BitPerfect.App;

/// <summary>
/// Development only (Debug builds): <c>AMZ_Music_BitPerfect.exe --capturas &lt;carpeta&gt;</c>
/// draws the panel, the settings and the wizard with sample data, in the light and
/// dark themes, to PNG files, without touching the audio or the settings.
/// </summary>
internal static class Screenshots
{
    public static void Render(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var theme in new[] { ThemeMode.Light, ThemeMode.Dark })
        {
            System.Windows.Application.Current.ThemeMode = theme;
            string suffix = theme == ThemeMode.Light ? "claro" : "oscuro";

            var panel = new PanelWindow();
            panel.Update(SampleStatus());
            Save(panel, Path.Combine(folder, $"panel-{suffix}.png"));

            var outputs = SampleOutputs();
            var settings = new SettingsWindow();
            settings.Load(outputs, outputs[0].Id, outputs[0].Id, new AppSettings(), startWithWindows: true);
            Save(settings, Path.Combine(folder, $"ajustes-{suffix}.png"));

            for (int page = 0; page < 3; page++)
            {
                var wizard = new WizardWindow();
                wizard.Load(outputs, outputs[0].Id, outputs[1].Id);
                wizard.Update(SampleStatus());
                for (int i = 0; i < page; i++) wizard.Advance();
                Save(wizard, Path.Combine(folder, $"asistente{page + 1}-{suffix}.png"));
            }
        }
    }

    private static IReadOnlyList<AudioEndpoint> SampleOutputs() =>
    [
        new("dac", "Altavoces (OPPO HA-1 USB AUDIO 2.0 DAC)"),
        new("monitor", "PA32U (NVIDIA High Definition Audio)"),
        new("chord", "Chord Mojo"),
    ];

    private static EngineStatus SampleStatus()
    {
        var now = DateTime.Now;
        return new EngineStatus(
            OverallState.Attention, "24/96k · bit-perfect", "I Say a Little Prayer", "Dionne Warwick",
            "UHD96", new AudioFormat(24, 96000), "UHD96", new AudioFormat(24, 96000),
            "Altavoces (OPPO HA-1 USB AUDIO 2.0 DAC)", 96000,
            new IntegrityVerdict(IntegrityState.Intact, "24 bit intacto (bit-perfect)"),
            [new EngineWarning(WarningKind.AmazonVolume, "El volumen de Amazon está al 80 %: debe estar al 100 % (el volumen se ajusta en el DAC)", "Subir al 100 %")],
            ReloadPhase.None,
            [
                new("B01", "I Say a Little Prayer", "Dionne Warwick", "UHD96", new(24, 96000), "UHD96", new(24, 96000), true, TrackVerification.Pending, now),
                new("B02", "Walk On By", "Dionne Warwick", "HD44", new(16, 44100), "HD44", new(16, 44100), false, TrackVerification.BitPerfect, now.AddMinutes(-3)),
                new("B03", "Alfie", "Dionne Warwick", "UHD192", new(24, 192000), "UHD192", new(24, 192000), false, TrackVerification.BitPerfect, now.AddMinutes(-7)),
                new("B04", "Una canción con un título muy largo que no cabe en el panel", "Artista", "UHD48", new(24, 48000), "UHD48", new(24, 48000), false, TrackVerification.Altered, now.AddMinutes(-10)),
            ]);
    }

    private static void Save(Window window, string path)
    {
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = 0;
        if (window is not PanelWindow) window.Background = (Brush)System.Windows.Application.Current.FindResource("ApplicationBackgroundBrush");
        window.Show();
        window.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(window);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(path)) encoder.Save(file);
        window.Close();
    }
}
#endif
