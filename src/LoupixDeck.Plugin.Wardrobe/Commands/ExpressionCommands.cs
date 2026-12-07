using LoupixDeck.Plugin.Wardrobe.Api;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Wardrobe.Commands;

/// <summary>One expression command. Only Toggle and Favorite take an item owner (item <c>on</c>/<c>off</c> are refused by the API).</summary>
internal sealed record ExpressionVerb(
    string Name,
    string Word,
    string DisplayName,
    string Description,
    bool TakesOwner,
    bool LitWhenActive,
    bool Favorite = false)
{
    internal static readonly ExpressionVerb Toggle = new("ExpressionToggle", "toggle", "Toggle expression",
        "Turns an expression on or off (Owner empty or head = head expression, else the item's file); lit while active",
        true, true);
    internal static readonly ExpressionVerb On = new("ExpressionOn", "on", "Expression on",
        "Turns a head expression on; lit while active", false, true);
    internal static readonly ExpressionVerb Off = new("ExpressionOff", "off", "Expression off",
        "Turns a head expression off", false, false);
    internal static readonly ExpressionVerb FavoriteToggle = new("ExpressionFavorite", "favorite", "Favorite expression",
        "Marks an expression as a favorite or not (Owner empty or head = head expression); lit while it is one",
        true, false, Favorite: true);

    internal static readonly ExpressionVerb[] All = [Toggle, On, Off, FavoriteToggle];
}

internal sealed class ExpressionCommand(ExpressionVerb verb, WardrobeService service, IPluginHost host)
    : WardrobeCommandBase(service, host)
{
    private const string FileSuffix = ".exp3.json";

    public override CommandDescriptor Descriptor { get; } = verb.TakesOwner
        ? Describe(verb.Name, verb.DisplayName, verb.Description, "Owner", "File")
        : Describe(verb.Name, verb.DisplayName, verb.Description, "File");

    internal ExpressionVerb Verb { get; } = verb;

    internal override ChangeKind DependsOn => ChangeKind.Expressions;

    /// <summary>Owner and file from the parameters; the owner is empty for head-only commands.</summary>
    private (string Owner, string File) Target(CommandContext ctx) =>
        Verb.TakesOwner ? (Param(ctx, 0), Param(ctx, 1)) : ("", Param(ctx, 0));

    internal static bool IsHead(string owner) =>
        owner.Length == 0 || owner.Equals(Expression.HeadOwner, StringComparison.OrdinalIgnoreCase);

    /// <summary>Request path for <paramref name="verb"/> on the expression.</summary>
    internal static string PathFor(ExpressionVerb verb, string owner, string file)
    {
        if (verb.Favorite) return WardrobeClient.PathOf("expressions", IsHead(owner) ? Expression.HeadOwner : owner, file, verb.Word);
        return IsHead(owner)
            ? WardrobeClient.PathOf("expressions", Expression.HeadOwner, file, verb.Word)
            : WardrobeClient.PathOf("expressions", "items", owner, file, verb.Word);
    }

    protected override async Task Run(CommandContext ctx)
    {
        var (owner, file) = Target(ctx);
        if (Missing(ctx, file)) return;
        var query = Verb.Favorite ? new Dictionary<string, string> { ["value"] = "toggle" } : null;
        await RunAction(ctx, PathFor(Verb, owner, file), query).ConfigureAwait(false);
    }

    internal static string ShortName(string file) =>
        file.EndsWith(FileSuffix, StringComparison.OrdinalIgnoreCase) ? file[..^FileSuffix.Length] : file;

    protected override void Render(CommandContext ctx, IRenderCanvas canvas, WardrobeSnapshot s)
    {
        var (owner, file) = Target(ctx);
        var expression = s.FindExpression(owner, file);
        if (s.IsConnected && expression is null)
        {
            KeyDrawing.Text(canvas, ShortName(file), KeyLook.Dim, second: "?");
            return;
        }

        var lit = expression is not null && (Verb.Favorite ? expression.Favorite : Verb.LitWhenActive && expression.Active);
        var caption = expression?.Name ?? ShortName(file);
        if (Verb.Favorite && s.IsConnected)
            KeyDrawing.Icon(canvas, null, caption, Look(s, lit), star: lit);
        else
            KeyDrawing.Text(canvas, caption, Look(s, lit));
    }
}
