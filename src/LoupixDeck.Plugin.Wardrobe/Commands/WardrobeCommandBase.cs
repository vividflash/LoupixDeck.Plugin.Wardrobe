using LoupixDeck.Plugin.Wardrobe.Api;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Wardrobe.Commands;

/// <summary>
/// Common plumbing for every Wardrobe command: self-drawn key (render reads the snapshot only and never throws),
/// error wrapping (a thrown exception never reaches the host) and one helper that runs an action and flashes a
/// short text when it fails.
/// </summary>
internal abstract class WardrobeCommandBase : IDisplayImageCommand
{
    public const string Group = "Wardrobe";
    public const string Prefix = "Wardrobe.";
    internal static readonly TimeSpan OverlayDuration = TimeSpan.FromMilliseconds(1500);

    protected WardrobeCommandBase(WardrobeService service, IPluginHost host)
    {
        Service = service;
        Host = host;
    }

    protected WardrobeService Service { get; }
    protected IPluginHost Host { get; }

    public abstract CommandDescriptor Descriptor { get; }

    public virtual ButtonTargets SupportedTargets => ButtonTargets.TouchButton | ButtonTargets.SimpleButton;

    public TimeSpan UpdateInterval => TimeSpan.FromSeconds(1);

    public string Name => Descriptor.CommandName;

    /// <summary>Snapshot parts the key's look depends on (a change of <see cref="ChangeKind.Status"/> always redraws).</summary>
    internal abstract ChangeKind DependsOn { get; }

    public async Task Execute(CommandContext ctx)
    {
        try
        {
            await Run(ctx).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Host.Logger.Error($"{Name}: failed", ex);
            Overlay(ctx, "failed");
        }
    }

    public bool RenderImage(CommandContext ctx, IRenderCanvas canvas)
    {
        try
        {
            Render(ctx, canvas, Service.Snapshot);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>The command's action. Exceptions are logged and flashed as "failed".</summary>
    protected abstract Task Run(CommandContext ctx);

    /// <summary>Draws the key from <paramref name="s"/>; reads nothing else that could block.</summary>
    protected abstract void Render(CommandContext ctx, IRenderCanvas canvas, WardrobeSnapshot s);

    /// <summary>
    /// Runs an action. Not connected, or an answer that is not ok, flashes a short text (the failure is logged at
    /// Warn); 202 not done flashes nothing. True when the answer was ok.
    /// </summary>
    protected async Task<bool> RunAction(CommandContext ctx, string path, IReadOnlyDictionary<string, string>? query = null)
    {
        var status = Service.Status;
        if (status != WardrobeStatus.Connected)
        {
            Overlay(ctx, OfflineText(status));
            return false;
        }

        var result = await Service.RunActionAsync(path, query).ConfigureAwait(false);
        if (result.Ok) return true;
        Host.Logger.Warn($"{Name}: {result.ErrorCode} {result.ErrorMessage}");
        Overlay(ctx, ErrorText(result.ErrorCode));
        return false;
    }

    /// <summary>The flashed text for an error code of the API.</summary>
    internal static string ErrorText(string? code) => code switch
    {
        "not_found" => "not found",
        "not_allowed" => "not now",
        "vts_refused" => "allow in VTS",
        "failed" => "failed",
        ActionResult.Unreachable => "Wardrobe off",
        _ => "error",
    };

    /// <summary>The flashed text while not connected.</summary>
    internal static string OfflineText(WardrobeStatus status) => status switch
    {
        WardrobeStatus.NoKey => "no key",
        WardrobeStatus.Unauthorized => "key wrong",
        WardrobeStatus.Incompatible => "wrong version",
        _ => "Wardrobe off",
    };

    /// <summary>Flashes a short text on the touch slot of the pressed key (touch only). Best effort.</summary>
    protected void Overlay(CommandContext ctx, string text)
    {
        try
        {
            if (ctx.SourceIndex is not { } index) return;
            var slot = ctx.Target switch
            {
                ButtonTargets.TouchButton => index,
                ButtonTargets.RotaryEncoder => Host.GetTouchSlotForRotary(index),
                _ => -1,
            };
            if (slot >= 0) Host.OverlayTouchText(slot, Localization.Tr(text), OverlayDuration);
        }
        catch
        {
            // Feedback is best effort.
        }
    }

    /// <summary>Parameter <paramref name="index"/>, trimmed; empty when missing. The host ends the
    /// parameter list at the first ')', so a file name like "akari_fly (@walfieee)" arrives as
    /// "akari_fly (@walfieee": every unmatched '(' gets its ')' back.</summary>
    protected static string Param(CommandContext ctx, int index) =>
        index < ctx.Parameters.Length ? CloseParens(ctx.Parameters[index]?.Trim() ?? "") : "";

    internal static string CloseParens(string value)
    {
        var open = value.Count(c => c == '(') - value.Count(c => c == ')');
        return open > 0 ? value + new string(')', open) : value;
    }

    /// <summary>A required parameter is empty: flashes "not set" and returns true.</summary>
    protected bool Missing(CommandContext ctx, string value)
    {
        if (value.Length > 0) return false;
        Overlay(ctx, "not set");
        return true;
    }

    protected static KeyLook Look(WardrobeSnapshot s, bool lit, bool amber = false) =>
        !s.IsConnected ? KeyLook.Dim : lit ? KeyLook.Lit : amber ? KeyLook.Amber : KeyLook.Off;

    protected static bool Busy(WardrobeSnapshot s) => s.IsConnected && s.Queue.Running is not null;

    protected static CommandDescriptor Describe(string name, string displayName, string description,
        params string[] parameters) => new()
    {
        CommandName = Prefix + name,
        DisplayName = displayName,
        Group = Group,
        Description = description,
        ButtonLayout = new ButtonLayoutDescriptor { Mode = ButtonLayoutMode.None },
        ParameterTemplate = parameters.Length == 0 ? null : "(" + string.Join(",", parameters.Select(p => "{" + p + "}")) + ")",
        Parameters = [.. parameters.Select(p => new CommandParameter(p, typeof(string)) { DefaultValue = "" })],
    };
}

/// <summary>A command without parameters: one request, a caption, an optional lit rule.</summary>
internal sealed class SimpleCommand(
    WardrobeService service,
    IPluginHost host,
    CommandDescriptor descriptor,
    string path,
    Func<WardrobeSnapshot, string> caption,
    ChangeKind dependsOn,
    Func<WardrobeSnapshot, bool>? lit = null,
    Func<WardrobeSnapshot, bool>? amber = null,
    bool outfitKey = false) : WardrobeCommandBase(service, host)
{
    public override CommandDescriptor Descriptor { get; } = descriptor;

    internal string Path { get; } = path;

    internal override ChangeKind DependsOn { get; } = dependsOn | (outfitKey ? ChangeKind.Queue : ChangeKind.None);

    protected override Task Run(CommandContext ctx) => RunAction(ctx, Path);

    protected override void Render(CommandContext ctx, IRenderCanvas canvas, WardrobeSnapshot s)
    {
        var connected = s.IsConnected;
        var look = Look(s, connected && lit?.Invoke(s) == true, connected && amber?.Invoke(s) == true);
        KeyDrawing.Text(canvas, Localization.Tr(caption(s)), look, outfitKey && Busy(s));
    }
}
