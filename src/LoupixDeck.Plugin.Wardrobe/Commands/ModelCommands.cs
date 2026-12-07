using LoupixDeck.Plugin.Wardrobe.Api;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Wardrobe.Commands;

/// <summary>Loads a model; lit while it is the loaded head (live) or the working head (offline).</summary>
internal sealed class ModelLoadCommand(WardrobeService service, IPluginHost host) : WardrobeCommandBase(service, host)
{
    public const string CommandName = Prefix + "ModelLoad";

    public override CommandDescriptor Descriptor { get; } = Describe("ModelLoad", "Load model",
        "Loads a model (head, full or part); lit while it is the loaded head", "Model");

    internal override ChangeKind DependsOn =>
        ChangeKind.Head | ChangeKind.Models | ChangeKind.Icons | ChangeKind.Queue | ChangeKind.Connection;

    protected override async Task Run(CommandContext ctx)
    {
        var id = Param(ctx, 0);
        if (Missing(ctx, id)) return;
        await RunAction(ctx, WardrobeClient.PathOf("models", id, "load")).ConfigureAwait(false);
    }

    /// <summary>Whether <paramref name="id"/> is the head: <c>head</c> while live, <c>workingHead</c> otherwise.</summary>
    internal static bool IsCurrent(WardrobeSnapshot s, string id)
    {
        var head = s.Connection.State == Connection.Live ? s.Head : s.WorkingHead;
        return head is not null && WardrobeSnapshot.Same(head.Id, id);
    }

    protected override void Render(CommandContext ctx, IRenderCanvas canvas, WardrobeSnapshot s)
    {
        var id = Param(ctx, 0);
        var fallback = KeyDrawing.EmbeddedIcon(KeyDrawing.Outfit);
        if (!s.IsConnected)
        {
            KeyDrawing.Icon(canvas, fallback, id, KeyLook.Dim);
            return;
        }

        var model = s.FindModel(id);
        if (model is null)
        {
            KeyDrawing.Icon(canvas, fallback, id, KeyLook.Dim, question: true);
            return;
        }

        var png = Service.TryGetModelIcon(model.Id, out var icon) && icon is not null ? icon : fallback;
        KeyDrawing.Icon(canvas, png, model.Name, IsCurrent(s, model.Id) ? KeyLook.Lit : KeyLook.Off, busy: Busy(s));
    }
}
