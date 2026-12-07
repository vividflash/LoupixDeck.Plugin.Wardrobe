using LoupixDeck.Plugin.Wardrobe.Api;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Wardrobe.Commands;

/// <summary>Shows Wardrobe's pill (its VTube Studio state) or why the plugin is not connected; press shows Wardrobe.</summary>
internal sealed class StatusCommand(WardrobeService service, IPluginHost host) : WardrobeCommandBase(service, host)
{
    public const string CommandName = Prefix + "Status";

    public override CommandDescriptor Descriptor { get; } = Describe("Status", "Status",
        "Shows Wardrobe's state (press to show the Wardrobe window)");

    public override ButtonTargets SupportedTargets => ButtonTargets.TouchButton;

    internal override ChangeKind DependsOn => ChangeKind.Connection;

    protected override Task Run(CommandContext ctx) => RunAction(ctx, "app/show");

    protected override void Render(CommandContext ctx, IRenderCanvas canvas, WardrobeSnapshot s)
    {
        var (text, icon, background) = Look(s);
        KeyDrawing.Status(canvas, text, icon, background);
    }

    /// <summary>Text, icon and colour of the status key.</summary>
    internal static (string Text, string Icon, PluginColor Background) Look(WardrobeSnapshot s)
    {
        switch (s.Status)
        {
            case WardrobeStatus.Connected:
                break;
            case WardrobeStatus.NoKey:
                return (Localization.Tr("no key"), KeyDrawing.Locked, KeyDrawing.AmberColor);
            case WardrobeStatus.Unauthorized:
                return (Localization.Tr("key wrong"), KeyDrawing.Locked, KeyDrawing.AmberColor);
            case WardrobeStatus.Incompatible:
                return (Localization.Tr("wrong version"), KeyDrawing.Disconnected, KeyDrawing.OffColor);
            default:
                return (Localization.Tr("Wardrobe off"), KeyDrawing.Disconnected, KeyDrawing.OffColor);
        }

        var c = s.Connection;
        var text = c.Pill.Length > 0 ? c.Pill : c.State.Length > 0 ? c.State : Localization.Tr("connected");
        return c.State switch
        {
            Connection.Live => (text, KeyDrawing.Connected, KeyDrawing.LitColor),
            Connection.Offline => (text, KeyDrawing.Connected, KeyDrawing.OfflineColor),
            Connection.Connecting or Connection.Loading => (text, KeyDrawing.Loading, KeyDrawing.AmberColor),
            Connection.Refused => (text, KeyDrawing.Locked, KeyDrawing.RedColor),
            Connection.NoFiles or Connection.SaveFailed => (text, KeyDrawing.Disconnected, KeyDrawing.RedColor),
            _ => (text, KeyDrawing.Connected, KeyDrawing.OffColor),
        };
    }
}
