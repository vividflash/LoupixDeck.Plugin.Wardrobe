using LoupixDeck.Plugin.Wardrobe.Api;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Wardrobe.Commands;

/// <summary>The commands without parameters: outfit, lock, VTube Studio, expressions off, show Wardrobe.</summary>
internal static class SimpleCommands
{
    internal const string Undo = WardrobeCommandBase.Prefix + "Undo";
    internal const string Random = WardrobeCommandBase.Prefix + "Random";
    internal const string RemoveAll = WardrobeCommandBase.Prefix + "RemoveAll";
    internal const string Lock = WardrobeCommandBase.Prefix + "Lock";
    internal const string LockIn = WardrobeCommandBase.Prefix + "LockIn";
    internal const string Unlock = WardrobeCommandBase.Prefix + "Unlock";
    internal const string VtsConnect = WardrobeCommandBase.Prefix + "VtsConnect";
    internal const string VtsAllowAgain = WardrobeCommandBase.Prefix + "VtsAllowAgain";
    internal const string ExpressionsOff = WardrobeCommandBase.Prefix + "ExpressionsOff";
    internal const string AppShow = WardrobeCommandBase.Prefix + "AppShow";

    internal static IEnumerable<WardrobeCommandBase> Create(WardrobeService service, IPluginHost host)
    {
        SimpleCommand Make(string name, string display, string description, string path, Func<WardrobeSnapshot, string> caption,
            ChangeKind dependsOn, Func<WardrobeSnapshot, bool>? lit = null, Func<WardrobeSnapshot, bool>? amber = null,
            bool outfitKey = false) =>
            new(service, host, Describe(name, display, description), path, caption, dependsOn, lit, amber, outfitKey);

        yield return Make("Undo", "Undo", "Undoes the last outfit change; lit when there is one, caption says what it undoes",
            "outfit/undo", s => s.IsConnected && s.Undo.Available && !string.IsNullOrEmpty(s.Undo.Label) ? s.Undo.Label! : "Undo",
            ChangeKind.Undo, lit: s => s.Undo.Available, outfitKey: true);
        yield return Make("Random", "Random outfit", "Puts on a random outfit", "outfit/random", _ => "Random",
            ChangeKind.None, outfitKey: true);
        yield return Make("RemoveAll", "Remove all", "Takes off every outfit item", "outfit/remove-all", _ => "Remove all",
            ChangeKind.None, outfitKey: true);
        yield return Make("Lock", "Lock items", "Locks the worn items to the model", "lock", _ => "Lock",
            ChangeKind.None, outfitKey: true);
        yield return Make("LockIn", "Lock in place", "Locks the worn items in place", "lock-in", _ => "Lock in place",
            ChangeKind.None, outfitKey: true);
        yield return Make("Unlock", "Unlock items", "Unlocks the worn items", "unlock", _ => "Unlock",
            ChangeKind.None, outfitKey: true);
        yield return Make("VtsConnect", "Connect to VTube Studio", "Connects Wardrobe to VTube Studio; lit while connected",
            "vts/connect", _ => "Connect VTS", ChangeKind.Connection, lit: s => s.Connection.State == Connection.Live);
        yield return Make("VtsAllowAgain", "Allow again in VTube Studio",
            "Asks VTube Studio again after it refused Wardrobe; amber while it needs a press",
            "vts/allow-again", _ => "Allow again", ChangeKind.Connection, amber: s => s.Connection.State == Connection.Refused);
        yield return Make("ExpressionsOff", "Expressions off", "Turns off every head expression",
            "expressions/head/deactivate-all", _ => "Expressions off", ChangeKind.None);
        yield return Make("AppShow", "Show Wardrobe", "Shows the Wardrobe window", "app/show", _ => "Show Wardrobe",
            ChangeKind.None);
    }

    private static CommandDescriptor Describe(string name, string display, string description) => new()
    {
        CommandName = WardrobeCommandBase.Prefix + name,
        DisplayName = display,
        Group = WardrobeCommandBase.Group,
        Description = description,
        ButtonLayout = new ButtonLayoutDescriptor { Mode = ButtonLayoutMode.None },
    };
}

/// <summary>Takes off every item of a category; lit while one is worn.</summary>
internal sealed class CategoryRemoveAllCommand(WardrobeService service, IPluginHost host) : WardrobeCommandBase(service, host)
{
    public const string CommandName = Prefix + "CategoryRemoveAll";

    public override CommandDescriptor Descriptor { get; } = Describe("CategoryRemoveAll", "Remove all in category",
        "Takes off every item of a category; lit while one is worn", "Category");

    internal override ChangeKind DependsOn => ChangeKind.Outfit | ChangeKind.Categories | ChangeKind.Queue;

    protected override async Task Run(CommandContext ctx)
    {
        var id = Param(ctx, 0);
        if (Missing(ctx, id)) return;
        await RunAction(ctx, WardrobeClient.PathOf("categories", id, "remove-all")).ConfigureAwait(false);
    }

    protected override void Render(CommandContext ctx, IRenderCanvas canvas, WardrobeSnapshot s)
    {
        var id = Param(ctx, 0);
        var category = s.FindCategory(id);
        var title = Localization.Tr("Remove all");
        if (s.IsConnected && category is null)
        {
            KeyDrawing.Text(canvas, title, KeyLook.Dim, second: id + " ?");
            return;
        }
        KeyDrawing.Text(canvas, title, Look(s, s.CategoryWornCount(id) > 0), Busy(s), category?.Label ?? id);
    }
}
