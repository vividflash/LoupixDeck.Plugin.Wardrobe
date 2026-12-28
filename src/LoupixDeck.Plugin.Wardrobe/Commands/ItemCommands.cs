using LoupixDeck.Plugin.Wardrobe.Api;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Wardrobe.Commands;

/// <summary>One item command: the action word, texts and how the key is lit.</summary>
internal sealed record ItemVerb(
    string Name,
    string Word,
    string DisplayName,
    string Description,
    string MenuLabel,
    bool LitWhenWorn,
    string? Mark = null)
{
    internal static readonly ItemVerb Toggle = new("ItemToggle", "toggle", "Toggle item",
        "Puts an item on or takes it off; lit while worn", "Toggle", true);
    internal static readonly ItemVerb On = new("ItemOn", "on", "Put on item",
        "Puts an item on; lit while worn", "Put on", true);
    internal static readonly ItemVerb Off = new("ItemOff", "off", "Take off item",
        "Takes an item off", "Take off", false, "off");

    internal static readonly ItemVerb[] All = [Toggle, On, Off];
}

/// <summary>An item key: Wardrobe's icon, the item's name, lit while worn, <c>x2</c> badge for more than one.</summary>
internal sealed class ItemCommand(ItemVerb verb, WardrobeService service, IPluginHost host) : WardrobeCommandBase(service, host)
{
    public override CommandDescriptor Descriptor { get; } =
        Describe(verb.Name, verb.DisplayName, verb.Description, "Item");

    internal ItemVerb Verb { get; } = verb;

    internal override ChangeKind DependsOn =>
        ChangeKind.Outfit | ChangeKind.Items | ChangeKind.Icons | ChangeKind.Queue;

    protected override async Task Run(CommandContext ctx)
    {
        var file = Param(ctx, 0);
        if (Missing(ctx, file)) return;
        await RunAction(ctx, WardrobeClient.PathOf("items", file, Verb.Word)).ConfigureAwait(false);
    }

    protected override void Render(CommandContext ctx, IRenderCanvas canvas, WardrobeSnapshot s)
    {
        var file = Param(ctx, 0);
        var fallback = KeyDrawing.EmbeddedIcon(KeyDrawing.Outfit);
        if (!s.IsConnected)
        {
            KeyDrawing.Icon(canvas, fallback, file, KeyLook.Dim, mark: Verb.Mark);
            return;
        }

        var item = s.FindItem(file);
        if (item is null)
        {
            KeyDrawing.Icon(canvas, fallback, file, KeyLook.Dim, mark: Verb.Mark, question: true);
            return;
        }

        var png = Service.TryGetItemIcon(item.File, out var icon) && icon is not null ? icon : fallback;
        var worn = s.WornCount(item.File);
        var lit = Verb.LitWhenWorn && worn > 0;
        KeyDrawing.Icon(canvas, png, item.Name, lit ? KeyLook.Lit : KeyLook.Off,
            count: worn, busy: Busy(s), mark: Verb.Mark);
    }
}
