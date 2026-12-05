using System.Windows.Markup;
using AMZ_Music_BitPerfect.Core;

namespace AMZ_Music_BitPerfect.App;

/// <summary>
/// A text in XAML in both languages: <c>Text="{local:Tr Es='Ajustes', En='Settings'}"</c>.
/// The language is chosen at startup, before any window is created.
/// Inside the quotes, use ’ for apostrophes. In the content of buttons and check boxes
/// write each underscore as "__": a single one marks the access key.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class Tr : MarkupExtension
{
    public string Es { get; set; } = "";
    public string En { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Es, En);
}
