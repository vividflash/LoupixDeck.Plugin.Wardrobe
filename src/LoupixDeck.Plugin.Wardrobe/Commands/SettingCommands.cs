using LoupixDeck.Plugin.Wardrobe.Api;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Wardrobe.Commands;

/// <summary>One setting command.</summary>
internal sealed record SettingVerb(string Name, string Word, string DisplayName, string Description, string MenuLabel, bool LitWhenOn)
{
    internal static readonly SettingVerb Toggle = new("SettingToggle", "toggle", "Toggle setting",
        "Turns a Wardrobe setting on or off; lit while on", "Toggle", true);
    internal static readonly SettingVerb On = new("SettingOn", "on", "Setting on",
        "Turns a Wardrobe setting on; lit while on", "On", true);
    internal static readonly SettingVerb Off = new("SettingOff", "off", "Setting off",
        "Turns a Wardrobe setting off", "Off", false);

    internal static readonly SettingVerb[] All = [Toggle, On, Off];
}

/// <summary>Labels of Wardrobe's settings as Wardrobe shows them; unknown keys show the key.</summary>
internal static class SettingLabels
{
    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["lockItemsAfterSwap"] = "Lock Items After Each Swap",
        ["fastLockedSwaps"] = "Fast Locked Swaps",
        ["restoreModelPositionAfterSwap"] = "Restore Model Position After Swap",
        ["reapplyLastLoadoutOnModelLoad"] = "Re-Apply Last Outfit on Head Load",
        ["preloadOnVtsExit"] = "Preload Last Outfit When VTS Closes",
    };

    internal static string Of(string key) => Labels.TryGetValue(key, out var label) ? label : key;
}

internal sealed class SettingCommand(SettingVerb verb, WardrobeService service, IPluginHost host) : WardrobeCommandBase(service, host)
{
    public override CommandDescriptor Descriptor { get; } = Describe(verb.Name, verb.DisplayName, verb.Description, "Setting");

    internal SettingVerb Verb { get; } = verb;

    internal override ChangeKind DependsOn => ChangeKind.Settings;

    protected override async Task Run(CommandContext ctx)
    {
        var key = Param(ctx, 0);
        if (Missing(ctx, key)) return;
        await RunAction(ctx, WardrobeClient.PathOf("settings", key, Verb.Word)).ConfigureAwait(false);
    }

    protected override void Render(CommandContext ctx, IRenderCanvas canvas, WardrobeSnapshot s)
    {
        var key = Param(ctx, 0);
        var label = Localization.Tr(SettingLabels.Of(key));
        var value = s.GetSetting(key);
        if (s.IsConnected && value is null)
        {
            KeyDrawing.Text(canvas, label, KeyLook.Dim, second: "?");
            return;
        }
        KeyDrawing.Text(canvas, label, Look(s, Verb.LitWhenOn && value == true));
    }
}
