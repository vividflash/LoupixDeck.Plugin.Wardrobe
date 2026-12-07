using LoupixDeck.Plugin.Wardrobe.Api;
using LoupixDeck.Plugin.Wardrobe.Commands;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Wardrobe;

public sealed class WardrobePlugin : LoupixPlugin, IPluginSettingsPage, IMenuContributor
{
    /// <summary>Changes that alter the live picker.</summary>
    private const ChangeKind MenuKinds = ChangeKind.Items | ChangeKind.Categories | ChangeKind.Presets | ChangeKind.Models
                                         | ChangeKind.Expressions | ChangeKind.Status;

    private readonly object _gate = new();
    private IPluginHost? _host;
    private WardrobeService? _service;
    private IReadOnlyList<WardrobeCommandBase> _commands = [];
    private bool? _available;
    private long _appliedPort;
    private string? _appliedKey;

    public override PluginMetadata Metadata { get; } = new()
    {
        Id = "wardrobe",
        Name = "Wardrobe",
        Version = new Version(1, 0, 0),
        // The SDK the plugin is built against; matches plugin.json "sdkVersion".
        SdkVersion = new Version(1, 36, 0),
        Author = "vividflash",
        Description = "Controls Wardrobe (VTube Studio outfits) through its API access.",
        Icon = KeyDrawing.LoadResource("icon128.png"),
    };

    /// <summary>Service test seams (api.json path, pid check, retry delay). Tests set them so they never read the real api.json.</summary>
    internal static WardrobeServiceOptions? ServiceOptions { get; set; }

    internal WardrobeService? Service => _service;

    internal IReadOnlyList<WardrobeCommandBase> Commands => _commands;

    public override void Initialize(IPluginHost host)
    {
        _host = host;
        Localization.SetHost(host);
        var service = new WardrobeService(host, ServiceOptions);
        _service = service;
        _commands =
        [
            new StatusCommand(service, host),
            .. ItemVerb.All.Select(v => new ItemCommand(v, service, host)),
            .. SimpleCommands.Create(service, host),
            new CategoryRemoveAllCommand(service, host),
            new PresetApplyCommand(service, host),
            new PresetSlotCommand(service, host),
            new PresetSaveCommand(service, host),
            new ModelLoadCommand(service, host),
            .. ExpressionVerb.All.Select(v => new ExpressionCommand(v, service, host)),
            .. SettingVerb.All.Select(v => new SettingCommand(v, service, host)),
        ];
        _appliedPort = WardrobeDiscovery.ReadPort(host.Settings);
        _appliedKey = WardrobeDiscovery.ReadKey(host.Settings);
        service.Changed += OnChanged;
        ReportAvailability();
        service.Start();
    }

    public override void Shutdown()
    {
        if (_service is { } service)
        {
            service.Changed -= OnChanged;
            service.Dispose();
        }
        _service = null;
        _commands = [];
        Localization.SetHost(null);
        _host = null;
        lock (_gate) _available = null;
    }

    public override IEnumerable<IPluginCommand> GetCommands() => _commands;

    public override IReadOnlyList<CommandGroupDescriptor> GetCommandGroups() =>
    [
        new CommandGroupDescriptor
        {
            Group = WardrobeCommandBase.Group,
            Description = "Wardrobe outfits, presets, models and expressions",
            Section = CommandGroupSection.Plugins,
        },
    ];

    public Task<IReadOnlyList<MenuNode>> GetMenuNodes(ButtonTargets target)
    {
        if (_service is not { } service || (target & (ButtonTargets.TouchButton | ButtonTargets.SimpleButton)) == 0)
            return Task.FromResult<IReadOnlyList<MenuNode>>([]);
        return Task.FromResult(WardrobeMenu.Build(service.Snapshot));
    }

    /// <summary>Redraws only the keys whose look depends on what changed; refreshes the picker for list changes.</summary>
    internal void OnChanged(ChangeKind kinds)
    {
        var host = _host;
        if (host is null) return;
        if ((kinds & ChangeKind.Status) != 0) ReportAvailability();
        if ((kinds & MenuKinds) != 0) host.RequestMenuRefresh();
        foreach (var command in _commands)
        {
            if ((kinds & (command.DependsOn | ChangeKind.Status)) != 0) host.RequestButtonRefresh(command.Name);
        }
    }

    /// <summary>Tells the host whether Wardrobe is connected, only when that differs from the last report.</summary>
    private void ReportAvailability()
    {
        lock (_gate)
        {
            if (_host is not { } host || _service is not { } service) return;
            var available = service.Status == WardrobeStatus.Connected;
            if (_available == available) return;
            _available = available;
            host.SetAvailable(available);
        }
    }

    public IReadOnlyList<PluginSettingDescriptor> SettingsSchema =>
    [
        new PluginSettingDescriptor
        {
            Key = "__heading_status",
            Label = "Connection",
            Kind = PluginSettingKind.Heading,
            Description = StatusText(),
            DefaultValue = string.Empty,
        },
        new PluginSettingDescriptor
        {
            Key = WardrobeDiscovery.PortKey,
            Label = "Port",
            Kind = PluginSettingKind.Number,
            Description = "Port of Wardrobe's API access (default 47110). Only used when Wardrobe's api.json is missing.",
            DefaultValue = WardrobeDiscovery.DefaultPort,
        },
        new PluginSettingDescriptor
        {
            Key = WardrobeDiscovery.KeyKey,
            Label = "Key",
            Kind = PluginSettingKind.Password,
            Description = "Key from Wardrobe (Settings > Advanced > API access). Only used when Wardrobe's api.json is missing.",
            DefaultValue = string.Empty,
        },
    ];

    public IReadOnlyList<PluginSettingAction> SettingsActions =>
    [
        new PluginSettingAction
        {
            Label = "Reconnect",
            Invoke = () =>
            {
                var service = _service ?? throw new InvalidOperationException(Localization.Tr("Wardrobe plugin is not started."));
                service.Reconnect();
                return Task.FromResult(Localization.Tr("Reconnecting."));
            },
        },
    ];

    public void OnSettingsSaved()
    {
        if (_host is null || _service is not { } service) return;
        var port = WardrobeDiscovery.ReadPort(_host.Settings);
        var key = WardrobeDiscovery.ReadKey(_host.Settings);
        if (port == _appliedPort && key == _appliedKey) return;
        _appliedPort = port;
        _appliedKey = key;
        service.Reconnect();
    }

    internal string StatusText()
    {
        if (_service is not { } service) return Localization.Tr(NotRunningText);
        var s = service.Snapshot;
        switch (s.Status)
        {
            case WardrobeStatus.Connected:
                var version = s.AppVersion ?? "?";
                return s.Connection.Pill.Length > 0
                    ? string.Format(Localization.Tr("Connected to Wardrobe {0}, {1}"), version, s.Connection.Pill)
                    : string.Format(Localization.Tr("Connected to Wardrobe {0}"), version);
            case WardrobeStatus.NoKey:
                return Localization.Tr("No key: Wardrobe's api.json is missing and the key below is empty. Copy the key from Wardrobe (Settings > Advanced > API access).");
            case WardrobeStatus.Unauthorized:
                return Localization.Tr("Key refused: copy the key from Wardrobe again (Settings > Advanced > API access).");
            case WardrobeStatus.Incompatible:
                return Localization.Tr("This Wardrobe version is not supported by this plugin version.");
            default:
                return Localization.Tr(NotRunningText);
        }
    }

    private const string NotRunningText =
        "Wardrobe is not running or its API access is off (Settings > Advanced > API access).";
}
