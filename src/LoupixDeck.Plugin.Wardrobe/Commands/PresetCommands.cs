using LoupixDeck.Plugin.Wardrobe.Api;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Wardrobe.Commands;

/// <summary>Applies a preset (by id, or by name); green when all of it is worn, amber for some.</summary>
internal sealed class PresetApplyCommand(WardrobeService service, IPluginHost host) : WardrobeCommandBase(service, host)
{
    public const string CommandName = Prefix + "PresetApply";

    public override CommandDescriptor Descriptor { get; } = Describe("PresetApply", "Apply preset",
        "Puts on a saved preset; green when all of it is worn, amber for some", "Preset");

    internal override ChangeKind DependsOn => ChangeKind.Presets | ChangeKind.Outfit | ChangeKind.Queue;

    protected override async Task Run(CommandContext ctx)
    {
        var id = Param(ctx, 0);
        if (Missing(ctx, id)) return;
        await RunAction(ctx, WardrobeClient.PathOf("presets", id, "apply")).ConfigureAwait(false);
    }

    protected override void Render(CommandContext ctx, IRenderCanvas canvas, WardrobeSnapshot s)
    {
        var id = Param(ctx, 0);
        var preset = s.FindPreset(id);
        if (s.IsConnected && preset is null)
        {
            KeyDrawing.Text(canvas, id, KeyLook.Dim, second: "?");
            return;
        }
        var look = Look(s, preset?.Worn == Preset.WornAll, preset?.Worn == Preset.WornSome);
        KeyDrawing.Text(canvas, preset?.Name ?? id, look, Busy(s));
    }
}

/// <summary>
/// Applies the preset in a position of Wardrobe's preset order (Outfit 1 = the first chip), so the key keeps
/// working when presets are deleted and saved again. Shows that preset's name; an empty slot shows "Outfit N".
/// </summary>
internal sealed class PresetSlotCommand(WardrobeService service, IPluginHost host) : WardrobeCommandBase(service, host)
{
    public const string CommandName = Prefix + "PresetSlot";
    internal const int MenuSlots = 9;

    public override CommandDescriptor Descriptor { get; } = Describe("PresetSlot", "Outfit slot",
        "Puts on the preset in this position of Wardrobe's preset list (1 = first); green when all of it is worn, amber for some",
        "Slot");

    internal override ChangeKind DependsOn => ChangeKind.Presets | ChangeKind.Outfit | ChangeKind.Queue;

    /// <summary>The 1-based slot number, or 0 when the parameter is not a positive number.</summary>
    internal static int ParseSlot(string value) =>
        int.TryParse(value.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 0;

    internal static Preset? At(WardrobeSnapshot s, int slot) => slot > 0 && slot <= s.Presets.Count ? s.Presets[slot - 1] : null;

    protected override async Task Run(CommandContext ctx)
    {
        var slot = ParseSlot(Param(ctx, 0));
        if (slot == 0)
        {
            Overlay(ctx, "not set");
            return;
        }
        if (Service.Status == WardrobeStatus.Connected && At(Service.Snapshot, slot) is null)
        {
            Overlay(ctx, "empty");
            return;
        }
        var preset = At(Service.Snapshot, slot);
        await RunAction(ctx, WardrobeClient.PathOf("presets", preset?.Id ?? "", "apply")).ConfigureAwait(false);
    }

    protected override void Render(CommandContext ctx, IRenderCanvas canvas, WardrobeSnapshot s)
    {
        var slot = ParseSlot(Param(ctx, 0));
        var label = string.Format(Localization.Tr("Outfit {0}"), slot > 0 ? slot : "?");
        var preset = At(s, slot);
        if (preset is null)
        {
            KeyDrawing.Text(canvas, label, KeyLook.Dim);
            return;
        }
        var look = Look(s, preset.Worn == Preset.WornAll, preset.Worn == Preset.WornSome);
        KeyDrawing.Text(canvas, preset.Name, look, Busy(s));
    }
}

/// <summary>Saves the worn items as a preset with a typed name.</summary>
internal sealed class PresetSaveCommand(WardrobeService service, IPluginHost host) : WardrobeCommandBase(service, host)
{
    public const string CommandName = Prefix + "PresetSave";

    public override CommandDescriptor Descriptor { get; } = Describe("PresetSave", "Save current as preset",
        "Saves the worn items as a preset; Overwrite true replaces a preset of the same name", "Name", "Overwrite");

    internal override ChangeKind DependsOn => ChangeKind.None;

    protected override async Task Run(CommandContext ctx)
    {
        var name = Param(ctx, 0);
        if (Missing(ctx, name)) return;
        var query = new Dictionary<string, string>
        {
            ["name"] = name,
            ["overwrite"] = IsTrue(Param(ctx, 1)) ? "true" : "false",
        };
        await RunAction(ctx, "presets/save", query).ConfigureAwait(false);
    }

    internal static bool IsTrue(string value) =>
        value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("yes", StringComparison.OrdinalIgnoreCase)
        || value == "1";

    protected override void Render(CommandContext ctx, IRenderCanvas canvas, WardrobeSnapshot s)
    {
        var name = Param(ctx, 0);
        KeyDrawing.Text(canvas, Localization.Tr("Save"), Look(s, false), second: name.Length > 0 ? name : "?");
    }
}
