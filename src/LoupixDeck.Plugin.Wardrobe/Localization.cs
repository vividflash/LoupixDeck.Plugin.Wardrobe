using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Wardrobe;

/// <summary>
/// Thin wrapper around <see cref="IPluginHost.Tr"/> for texts the plugin draws or flashes itself. Fixed descriptor
/// texts need no call: the host looks them up by their exact English text.
/// </summary>
internal static class Localization
{
    private static IPluginHost? _host;

    /// <summary>Called from <see cref="WardrobePlugin.Initialize"/>.</summary>
    internal static void SetHost(IPluginHost? host) => _host = host;

    /// <summary>Translates <paramref name="english"/>; unchanged when there is no host.</summary>
    internal static string Tr(string english) => _host?.Tr(english) ?? english;
}
