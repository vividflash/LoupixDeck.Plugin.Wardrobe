using LoupixDeck.Plugin.Wardrobe.Api;
using LoupixDeck.Plugin.Wardrobe.Commands;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Wardrobe;

/// <summary>The live picker built from the snapshot: items, outfit, presets, models, expressions, settings.</summary>
internal static class WardrobeMenu
{
    internal static IReadOnlyList<MenuNode> Build(WardrobeSnapshot s)
    {
        if (!s.IsConnected) return [];
        return
        [
            Folder("Items", ItemFolders(s)),
            Folder("Outfit",
            [
                Leaf("Undo", SimpleCommands.Undo),
                Leaf("Random", SimpleCommands.Random),
                Leaf("Remove all", SimpleCommands.RemoveAll),
                Leaf("Lock", SimpleCommands.Lock),
                Leaf("Lock in place", SimpleCommands.LockIn),
                Leaf("Unlock", SimpleCommands.Unlock),
                Folder("Remove all in", [.. s.Categories.Select(c =>
                    Leaf(c.Label, CategoryRemoveAllCommand.CommandName, ("Category", c.Id), translate: false))]),
            ]),
            Folder("Presets",
            [
                .. Enumerable.Range(1, PresetSlotCommand.MenuSlots).Select(n => Leaf(
                    n <= s.Presets.Count
                        ? string.Format(Localization.Tr("Outfit {0}"), n) + " (" + s.Presets[n - 1].Name + ")"
                        : string.Format(Localization.Tr("Outfit {0}"), n),
                    PresetSlotCommand.CommandName, ("Slot", n.ToString(System.Globalization.CultureInfo.InvariantCulture)), translate: false)),
                .. s.Presets.Select(p =>
                    Folder(p.Name, [Leaf("Apply", PresetApplyCommand.CommandName, ("Preset", p.Id))], translate: false)),
            ]),
            Folder("Models", [.. s.Models.Select(m =>
                Leaf(ModelLabel(m), ModelLoadCommand.CommandName, ("Model", m.Id), translate: false))]),
            Folder("Expressions", ExpressionNodes(s)),
            Folder("Settings", [.. s.Settings.Keys.Select(key => Folder(Localization.Tr(SettingLabels.Of(key)),
                [.. SettingVerb.All.Select(v => Leaf(v.MenuLabel, WardrobeCommandBase.Prefix + v.Name, ("Setting", key)))],
                translate: false))]),
            Folder("VTube Studio",
            [
                Leaf("Connect", SimpleCommands.VtsConnect),
                Leaf("Allow again", SimpleCommands.VtsAllowAgain),
            ]),
            Leaf("Show Wardrobe", SimpleCommands.AppShow),
        ];
    }

    /// <summary>Model name, with the kind in brackets for full and part models.</summary>
    internal static string ModelLabel(Model m) =>
        m.Kind.Equals("full", StringComparison.OrdinalIgnoreCase) || m.Kind.Equals("part", StringComparison.OrdinalIgnoreCase)
            ? $"{m.Name} ({m.Kind})"
            : m.Name;

    /// <summary>One folder per category in Wardrobe's order; items of unknown categories follow by their label.</summary>
    private static List<MenuNode> ItemFolders(WardrobeSnapshot s)
    {
        var folders = new List<MenuNode>();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in s.Categories)
        {
            known.Add(c.Id);
            var items = s.Items.Where(i => WardrobeSnapshot.Same(i.Category, c.Id)).ToList();
            if (items.Count > 0) folders.Add(Folder(c.Label, [.. items.Select(ItemNode)], translate: false));
        }
        foreach (var group in s.Items.Where(i => !known.Contains(i.Category)).GroupBy(i => i.CategoryLabel, StringComparer.OrdinalIgnoreCase))
            folders.Add(Folder(group.Key, [.. group.Select(ItemNode)], translate: false));
        return folders;
    }

    private static MenuNode ItemNode(Item item) =>
        Folder(item.Name, [.. ItemVerb.All.Select(v => Leaf(v.MenuLabel, WardrobeCommandBase.Prefix + v.Name, ("Item", item.File)))],
            translate: false);

    private static List<MenuNode> ExpressionNodes(WardrobeSnapshot s)
    {
        var head = s.Expressions.Where(x => x.IsHead).Select(x => Folder(x.Name,
        [
            Leaf("Toggle", WardrobeCommandBase.Prefix + ExpressionVerb.Toggle.Name, ("Owner", Expression.HeadOwner), ("File", x.File)),
            Leaf("On", WardrobeCommandBase.Prefix + ExpressionVerb.On.Name, ("File", x.File)),
            Leaf("Off", WardrobeCommandBase.Prefix + ExpressionVerb.Off.Name, ("File", x.File)),
            Leaf("Favorite", WardrobeCommandBase.Prefix + ExpressionVerb.FavoriteToggle.Name, ("Owner", Expression.HeadOwner), ("File", x.File)),
        ], translate: false));

        var nodes = new List<MenuNode>
        {
            Folder("Head", [.. head]),
            Leaf("Deactivate all", SimpleCommands.ExpressionsOff),
        };
        foreach (var owner in s.Expressions.Where(x => !x.IsHead).GroupBy(x => x.Owner, StringComparer.OrdinalIgnoreCase))
        {
            var ownerName = s.FindItem(owner.Key)?.Name ?? owner.Key;
            nodes.Add(Folder(ownerName, [.. owner.Select(x => Folder(x.Name,
            [
                Leaf("Toggle", WardrobeCommandBase.Prefix + ExpressionVerb.Toggle.Name, ("Owner", x.Owner), ("File", x.File)),
                Leaf("Favorite", WardrobeCommandBase.Prefix + ExpressionVerb.FavoriteToggle.Name, ("Owner", x.Owner), ("File", x.File)),
            ], translate: false))], translate: false));
        }
        return nodes;
    }

    private static MenuNode Folder(string name, IReadOnlyList<MenuNode> children, bool translate = true) =>
        new() { Name = translate ? Localization.Tr(name) : name, Children = children };

    private static MenuNode Leaf(string name, string command, params (string Key, string Value)[] parameters) =>
        Leaf(name, command, true, parameters);

    private static MenuNode Leaf(string name, string command, (string Key, string Value) parameter, bool translate) =>
        Leaf(name, command, translate, parameter);

    private static MenuNode Leaf(string name, string command, bool translate, params (string Key, string Value)[] parameters) => new()
    {
        Name = translate ? Localization.Tr(name) : name,
        CommandName = command,
        Parameters = parameters.ToDictionary(p => p.Key, p => p.Value),
    };
}
