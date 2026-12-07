using System.Runtime.CompilerServices;
using System.Text.Json;

namespace LoupixDeck.Plugin.Wardrobe.Api;

/// <summary>Connection state of the plugin to Wardrobe's Control API.</summary>
internal enum WardrobeStatus
{
    NotRunning,
    NoKey,
    Unauthorized,
    Incompatible,
    Connected,
}

/// <summary>Which parts of the snapshot changed.</summary>
[Flags]
internal enum ChangeKind
{
    None = 0,
    Status = 1 << 0,
    Connection = 1 << 1,
    Outfit = 1 << 2,
    Head = 1 << 3,
    Queue = 1 << 4,
    Undo = 1 << 5,
    Settings = 1 << 6,
    Items = 1 << 7,
    Categories = 1 << 8,
    Presets = 1 << 9,
    Models = 1 << 10,
    Expressions = 1 << 11,
    Icons = 1 << 12,
}

/// <summary>Wardrobe's VTube Studio connection (<c>state.connection</c>).</summary>
internal sealed record Connection(string State, string Pill, string? VtsVersion)
{
    internal const string Live = "live";
    internal const string Offline = "offline";
    internal const string Connecting = "connecting";
    internal const string Refused = "refused";
    internal const string NoFiles = "no_files";
    internal const string Loading = "loading";
    internal const string SaveFailed = "save_failed";

    internal static readonly Connection Unknown = new("", "", null);

    internal static Connection Parse(JsonElement e) =>
        e.ValueKind != JsonValueKind.Object
            ? Unknown
            : new(JsonRead.Str(e, "state") ?? "", JsonRead.Str(e, "pill") ?? "", JsonRead.Str(e, "vtsVersion"));
}

/// <summary><c>head</c> / <c>workingHead</c>; <see cref="Kind"/> is empty for the working head.</summary>
internal sealed record ModelRef(string Id, string Name, string Kind)
{
    internal static ModelRef? Parse(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        var id = JsonRead.Str(e, "id");
        return id is null ? null : new(id, JsonRead.Str(e, "name") ?? "", JsonRead.Str(e, "kind") ?? "");
    }
}

internal sealed record WornItem(string File, string Name, string Category, int Count)
{
    internal static WornItem? Parse(JsonElement e)
    {
        var file = e.ValueKind == JsonValueKind.Object ? JsonRead.Str(e, "file") : null;
        return file is null
            ? null
            : new(file, JsonRead.Str(e, "name") ?? file, JsonRead.Str(e, "category") ?? "", JsonRead.Int(e, "count", 1));
    }
}

internal sealed record Outfit(string Mode, IReadOnlyList<WornItem> Items)
{
    internal static readonly Outfit Empty = new("", []);

    internal static Outfit Parse(JsonElement e) =>
        e.ValueKind != JsonValueKind.Object
            ? Empty
            : new(JsonRead.Str(e, "mode") ?? "", JsonRead.List(e.TryGetProperty("items", out var i) ? i : default, WornItem.Parse));

    public bool Equals(Outfit? other) =>
        other is not null && Mode == other.Mode && Items.SequenceEqual(other.Items);

    public override int GetHashCode() => HashCode.Combine(Mode, Items.Count);
}

internal sealed record Queue(string? Running, int Queued)
{
    internal static readonly Queue Idle = new(null, 0);

    internal static Queue Parse(JsonElement e) =>
        e.ValueKind != JsonValueKind.Object ? Idle : new(JsonRead.Str(e, "running"), JsonRead.Int(e, "queued", 0));
}

internal sealed record Undo(bool Available, string? Label)
{
    internal static readonly Undo None = new(false, null);

    internal static Undo Parse(JsonElement e) =>
        e.ValueKind != JsonValueKind.Object ? None : new(JsonRead.Bool(e, "available"), JsonRead.Str(e, "label"));
}

internal sealed record Item(
    string File,
    string Name,
    string Category,
    string CategoryLabel,
    string Type,
    bool IsBody,
    bool Multi,
    bool HasLoadingSettings,
    int Worn,
    bool Favorite,
    string? IconUrl)
{
    internal static Item? Parse(JsonElement e)
    {
        var file = e.ValueKind == JsonValueKind.Object ? JsonRead.Str(e, "file") : null;
        if (file is null) return null;
        var category = JsonRead.Str(e, "category") ?? "";
        return new(file, JsonRead.Str(e, "name") ?? file, category, JsonRead.Str(e, "categoryLabel") ?? category,
            JsonRead.Str(e, "type") ?? "", JsonRead.Bool(e, "isBody"), JsonRead.Bool(e, "multi"),
            JsonRead.Bool(e, "hasLoadingSettings"), JsonRead.Int(e, "worn", 0), JsonRead.Bool(e, "favorite"),
            JsonRead.Str(e, "iconUrl"));
    }
}

internal sealed record Category(string Id, string Label, int ItemCount, int WornCount)
{
    internal static Category? Parse(JsonElement e)
    {
        var id = e.ValueKind == JsonValueKind.Object ? JsonRead.Str(e, "id") : null;
        return id is null
            ? null
            : new(id, JsonRead.Str(e, "label") ?? id, JsonRead.Int(e, "itemCount", 0), JsonRead.Int(e, "wornCount", 0));
    }
}

internal sealed record Preset(string Id, string Name, IReadOnlyList<string> Items, IReadOnlyList<string> Missing, string Worn)
{
    internal const string WornAll = "all";
    internal const string WornSome = "some";
    internal const string WornNone = "none";

    internal static Preset? Parse(JsonElement e)
    {
        var id = e.ValueKind == JsonValueKind.Object ? JsonRead.Str(e, "id") : null;
        if (id is null) return null;
        return new(id, JsonRead.Str(e, "name") ?? id, JsonRead.Strings(e, "items"), JsonRead.Strings(e, "missing"),
            JsonRead.Str(e, "worn") ?? WornNone);
    }

    public bool Equals(Preset? other) =>
        other is not null && Id == other.Id && Name == other.Name && Worn == other.Worn
        && Items.SequenceEqual(other.Items) && Missing.SequenceEqual(other.Missing);

    public override int GetHashCode() => HashCode.Combine(Id, Name, Worn);
}

internal sealed record Model(string Id, string Name, string Kind, bool Loaded, bool WorkingHead)
{
    internal static Model? Parse(JsonElement e)
    {
        var id = e.ValueKind == JsonValueKind.Object ? JsonRead.Str(e, "id") : null;
        return id is null
            ? null
            : new(id, JsonRead.Str(e, "name") ?? id, JsonRead.Str(e, "kind") ?? "", JsonRead.Bool(e, "loaded"),
                JsonRead.Bool(e, "workingHead"));
    }
}

internal sealed record Expression(string Owner, string File, string Name, bool Active, bool Hotkey, bool Favorite)
{
    internal const string HeadOwner = "head";

    internal bool IsHead => Owner.Equals(HeadOwner, StringComparison.OrdinalIgnoreCase);

    internal static Expression? Parse(JsonElement e)
    {
        var file = e.ValueKind == JsonValueKind.Object ? JsonRead.Str(e, "file") : null;
        if (file is null) return null;
        return new(JsonRead.Str(e, "owner") ?? HeadOwner, file, JsonRead.Str(e, "name") ?? file, JsonRead.Bool(e, "active"),
            JsonRead.Bool(e, "hotkey"), JsonRead.Bool(e, "favorite"));
    }
}

/// <summary>Immutable view of everything the plugin knows about Wardrobe. Ids compare case-insensitively.</summary>
internal sealed record WardrobeSnapshot
{
    internal static readonly IReadOnlyDictionary<string, bool> NoSettings =
        new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

    internal static readonly WardrobeSnapshot Empty = new();

    public WardrobeStatus Status { get; init; } = WardrobeStatus.NotRunning;
    public string? AppVersion { get; init; }
    public Connection Connection { get; init; } = Connection.Unknown;
    public ModelRef? Head { get; init; }
    public ModelRef? WorkingHead { get; init; }
    public Outfit Outfit { get; init; } = Outfit.Empty;
    public Queue Queue { get; init; } = Queue.Idle;
    public Undo Undo { get; init; } = Undo.None;
    public IReadOnlyDictionary<string, bool> Settings { get; init; } = NoSettings;
    public long? LastSwapMs { get; init; }
    public IReadOnlyList<Item> Items { get; init; } = [];
    public IReadOnlyList<Category> Categories { get; init; } = [];
    public IReadOnlyList<Preset> Presets { get; init; } = [];
    public IReadOnlyList<Model> Models { get; init; } = [];
    public IReadOnlyList<Expression> Expressions { get; init; } = [];

    public bool IsConnected => Status == WardrobeStatus.Connected;

    public Item? FindItem(string file) => Lookup(ItemIndex, Items, i => i.File, file);

    public Category? FindCategory(string id) => Lookup(CategoryIndex, Categories, c => c.Id, id);

    /// <summary>By id, else by name (id wins on a clash), like the API.</summary>
    public Preset? FindPreset(string idOrName) =>
        Lookup(PresetIdIndex, Presets, p => p.Id, idOrName) ?? Lookup(PresetNameIndex, Presets, p => p.Name, idOrName);

    public Model? FindModel(string id) => Lookup(ModelIndex, Models, m => m.Id, id);

    /// <summary><paramref name="owner"/> empty or <c>head</c> = head expression.</summary>
    public Expression? FindExpression(string? owner, string file)
    {
        var o = string.IsNullOrEmpty(owner) ? Expression.HeadOwner : owner;
        return Lookup(ExpressionIndex, Expressions, x => ExpressionKey(x.Owner, x.File), ExpressionKey(o, file));
    }

    /// <summary>Worn count from the outfit (kept current by <c>outfit</c> events, unlike <see cref="Item.Worn"/>).</summary>
    public int WornCount(string file) => Count(WornIndex, Outfit.Items, i => i.File, i => i.Count, file);

    /// <summary>Worn items in a category, from the outfit.</summary>
    public int CategoryWornCount(string id) => Count(CategoryWornIndex, Outfit.Items, i => i.Category, _ => 1, id);

    // Lists are immutable and replaced on every update, so each list gets its index once,
    // on its first lookup (keys render about once a second). First match wins, like a scan.
    private static readonly ConditionalWeakTable<IReadOnlyList<Item>, Dictionary<string, Item>> ItemIndex = new();
    private static readonly ConditionalWeakTable<IReadOnlyList<Category>, Dictionary<string, Category>> CategoryIndex = new();
    private static readonly ConditionalWeakTable<IReadOnlyList<Preset>, Dictionary<string, Preset>> PresetIdIndex = new();
    private static readonly ConditionalWeakTable<IReadOnlyList<Preset>, Dictionary<string, Preset>> PresetNameIndex = new();
    private static readonly ConditionalWeakTable<IReadOnlyList<Model>, Dictionary<string, Model>> ModelIndex = new();
    private static readonly ConditionalWeakTable<IReadOnlyList<Expression>, Dictionary<string, Expression>> ExpressionIndex = new();
    private static readonly ConditionalWeakTable<IReadOnlyList<WornItem>, Dictionary<string, int>> WornIndex = new();
    private static readonly ConditionalWeakTable<IReadOnlyList<WornItem>, Dictionary<string, int>> CategoryWornIndex = new();

    private static string ExpressionKey(string owner, string file) => owner + "|" + file;

    private static T? Lookup<T>(ConditionalWeakTable<IReadOnlyList<T>, Dictionary<string, T>> table,
        IReadOnlyList<T> list, Func<T, string?> key, string? value) where T : class
    {
        if (value is null) return null;
        var index = table.GetValue(list, l =>
        {
            var d = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
            foreach (var x in l)
                if (key(x) is { } k) d.TryAdd(k, x);
            return d;
        });
        return index.TryGetValue(value, out var found) ? found : null;
    }

    private static int Count<T>(ConditionalWeakTable<IReadOnlyList<T>, Dictionary<string, int>> table,
        IReadOnlyList<T> list, Func<T, string?> key, Func<T, int> amount, string? value)
    {
        if (value is null) return 0;
        var index = table.GetValue(list, l =>
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var x in l)
                if (key(x) is { } k) d[k] = d.GetValueOrDefault(k) + amount(x);
            return d;
        });
        return index.GetValueOrDefault(value);
    }

    public bool? GetSetting(string key) => Settings.TryGetValue(key, out var v) ? v : null;

    internal static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The parts that differ between two snapshots.</summary>
    internal static ChangeKind Diff(WardrobeSnapshot a, WardrobeSnapshot b)
    {
        var k = ChangeKind.None;
        if (a.Status != b.Status || a.AppVersion != b.AppVersion) k |= ChangeKind.Status;
        if (a.Connection != b.Connection) k |= ChangeKind.Connection;
        if (a.Head != b.Head || a.WorkingHead != b.WorkingHead) k |= ChangeKind.Head;
        if (a.Outfit != b.Outfit || a.LastSwapMs != b.LastSwapMs) k |= ChangeKind.Outfit;
        if (a.Queue != b.Queue) k |= ChangeKind.Queue;
        if (a.Undo != b.Undo) k |= ChangeKind.Undo;
        if (!SettingsEqual(a.Settings, b.Settings)) k |= ChangeKind.Settings;
        if (!a.Items.SequenceEqual(b.Items)) k |= ChangeKind.Items;
        if (!a.Categories.SequenceEqual(b.Categories)) k |= ChangeKind.Categories;
        if (!a.Presets.SequenceEqual(b.Presets)) k |= ChangeKind.Presets;
        if (!a.Models.SequenceEqual(b.Models)) k |= ChangeKind.Models;
        if (!a.Expressions.SequenceEqual(b.Expressions)) k |= ChangeKind.Expressions;
        return k;
    }

    private static bool SettingsEqual(IReadOnlyDictionary<string, bool> a, IReadOnlyDictionary<string, bool> b) =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && v == p.Value);

    /// <summary>Applies a full <c>state</c> object (also the <c>state</c> event).</summary>
    internal WardrobeSnapshot WithState(JsonElement state)
    {
        if (state.ValueKind != JsonValueKind.Object) return this;
        return this with
        {
            Connection = Connection.Parse(JsonRead.Prop(state, "connection")),
            Head = ModelRef.Parse(JsonRead.Prop(state, "head")),
            WorkingHead = ModelRef.Parse(JsonRead.Prop(state, "workingHead")),
            Outfit = Outfit.Parse(JsonRead.Prop(state, "outfit")),
            Queue = Queue.Parse(JsonRead.Prop(state, "queue")),
            Undo = Undo.Parse(JsonRead.Prop(state, "undo")),
            Settings = ParseSettings(JsonRead.Prop(state, "settings")),
            LastSwapMs = JsonRead.Long(state, "lastSwapMs"),
        };
    }

    /// <summary>The <c>head</c> event: <c>{ head, workingHead }</c>.</summary>
    internal WardrobeSnapshot WithHead(JsonElement data) =>
        data.ValueKind != JsonValueKind.Object
            ? this
            : this with
            {
                Head = ModelRef.Parse(JsonRead.Prop(data, "head")),
                WorkingHead = ModelRef.Parse(JsonRead.Prop(data, "workingHead")),
            };

    /// <summary>Flat object of bools; non-bool values are skipped.</summary>
    internal static IReadOnlyDictionary<string, bool> ParseSettings(JsonElement e)
    {
        var d = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        if (e.ValueKind != JsonValueKind.Object) return d;
        foreach (var p in e.EnumerateObject())
        {
            if (p.Value.ValueKind == JsonValueKind.True) d[p.Name] = true;
            else if (p.Value.ValueKind == JsonValueKind.False) d[p.Name] = false;
        }
        return d;
    }
}

/// <summary>Lenient JSON reads: a missing or mistyped field gives the default.</summary>
internal static class JsonRead
{
    internal static JsonElement Prop(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;

    internal static string? Str(JsonElement e, string name)
    {
        var v = Prop(e, name);
        return v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    internal static bool Bool(JsonElement e, string name) => Prop(e, name).ValueKind == JsonValueKind.True;

    internal static int Int(JsonElement e, string name, int fallback)
    {
        var v = Prop(e, name);
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : fallback;
    }

    internal static long? Long(JsonElement e, string name)
    {
        var v = Prop(e, name);
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l) ? l : null;
    }

    internal static IReadOnlyList<string> Strings(JsonElement e, string name)
    {
        var v = Prop(e, name);
        if (v.ValueKind != JsonValueKind.Array) return [];
        return v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray();
    }

    internal static IReadOnlyList<T> List<T>(JsonElement array, Func<JsonElement, T?> parse) where T : class
    {
        if (array.ValueKind != JsonValueKind.Array) return [];
        var list = new List<T>();
        foreach (var x in array.EnumerateArray())
        {
            var parsed = parse(x);
            if (parsed is not null) list.Add(parsed);
        }
        return list;
    }
}
