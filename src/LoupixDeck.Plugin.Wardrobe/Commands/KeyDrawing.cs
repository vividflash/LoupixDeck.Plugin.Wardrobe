using System.Collections.Concurrent;
using LoupixDeck.PluginSdk;

namespace LoupixDeck.Plugin.Wardrobe.Commands;

/// <summary>How a key looks: green, amber, black, or dimmed on black (not connected / unknown).</summary>
internal enum KeyLook
{
    Off,
    Lit,
    Amber,
    Dim,
}

/// <summary>The drawing shared by every key: tiles, API icon with caption, count badge, busy dot, status pill.</summary>
internal static class KeyDrawing
{
    internal static readonly PluginColor LitColor = new(82, 144, 112);
    internal static readonly PluginColor AmberColor = new(176, 122, 40);
    internal static readonly PluginColor OffColor = new(0, 0, 0);
    internal static readonly PluginColor OfflineColor = new(60, 80, 110);
    internal static readonly PluginColor RedColor = new(150, 50, 50);
    internal static readonly PluginColor DimText = new(160, 160, 160);
    internal static readonly PluginColor BusyColor = new(230, 190, 60);
    internal const byte DimOpacity = 100;

    internal const string Connected = "connected";
    internal const string Disconnected = "disconnected";
    internal const string Locked = "locked";
    internal const string Loading = "loading";
    internal const string Star = "star";
    internal const string Outfit = "outfit";

    private const int CaptionHeight = 20;
    private const int BusyDotSize = 8;

    private static readonly ConcurrentDictionary<string, byte[]?> Embedded = new(StringComparer.OrdinalIgnoreCase);

    internal static PluginColor Background(KeyLook look) => look switch
    {
        KeyLook.Lit => LitColor,
        KeyLook.Amber => AmberColor,
        _ => OffColor,
    };

    /// <summary>An icon shipped in the plugin (<c>Icons/&lt;name&gt;.png</c>); null when missing.</summary>
    internal static byte[]? EmbeddedIcon(string name) => Embedded.GetOrAdd(name, static n => LoadResource("Icons/" + n + ".png"));

    internal static byte[]? LoadResource(string logicalName)
    {
        using var stream = typeof(KeyDrawing).Assembly.GetManifestResourceStream(logicalName);
        if (stream is null) return null;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>A caption-only key: the text centred, bold when lit, dim when dimmed.</summary>
    internal static void Text(IRenderCanvas canvas, string caption, KeyLook look, bool busy = false, string? second = null)
    {
        canvas.Clear(Background(look));
        var color = look == KeyLook.Dim ? DimText : PluginColor.White;
        var bold = look is KeyLook.Lit or KeyLook.Amber;
        if (second is null)
        {
            canvas.DrawText(caption, 2, 2, canvas.Width - 4, canvas.Height - 4, color, 14f,
                TextHAlign.Center, TextVAlign.Middle, bold: bold);
        }
        else
        {
            var half = canvas.Height / 2;
            canvas.DrawText(caption, 2, 4, canvas.Width - 4, half - 4, color, 12f, TextHAlign.Center, TextVAlign.Bottom, bold: bold);
            canvas.DrawText(second, 2, half, canvas.Width - 4, half - 4, color, 13f, TextHAlign.Center, TextVAlign.Top, bold: true);
        }
        if (busy) BusyDot(canvas);
    }

    /// <summary>
    /// Icon at 5/8 of the key with the caption below (caption alone when there is no icon). Count badge (<c>x2</c>)
    /// or star top right, a mark (<c>+</c>, <c>-</c>, <c>off</c>) and the busy dot top left, <c>?</c> for unknown.
    /// </summary>
    internal static void Icon(IRenderCanvas canvas, byte[]? png, string caption, KeyLook look, int count = 0,
        bool busy = false, string? mark = null, bool star = false, bool question = false)
    {
        canvas.Clear(Background(look));
        var dim = look == KeyLook.Dim;
        var color = dim ? DimText : PluginColor.White;
        var bold = look is KeyLook.Lit or KeyLook.Amber;
        if (png is not null)
        {
            var size = canvas.Width * 5 / 8;
            var x = (canvas.Width - size) / 2;
            var y = Math.Max(0, (canvas.Height - size - CaptionHeight) / 2);
            if (dim) canvas.DrawImage(png, x, y, size, size, DimOpacity);
            else canvas.DrawImage(png, x, y, size, size);
            canvas.DrawText(caption, 2, y + size, canvas.Width - 4, CaptionHeight, color, 11f,
                TextHAlign.Center, TextVAlign.Middle, bold: bold);
        }
        else
        {
            canvas.DrawText(caption, 2, 2, canvas.Width - 4, canvas.Height - 4, color, 13f,
                TextHAlign.Center, TextVAlign.Middle, bold: bold);
        }

        if (question)
            canvas.DrawText("?", canvas.Width - 20, 2, 18, 18, DimText, 14f, TextHAlign.Center, TextVAlign.Middle);
        else if (star && EmbeddedIcon(Star) is { } starPng)
            canvas.DrawImage(starPng, canvas.Width - 20, 2, 18, 18);
        else if (count > 1)
            canvas.DrawText("x" + count, canvas.Width - 30, 2, 28, 18, color, 13f, TextHAlign.Right, TextVAlign.Middle, bold: true);

        if (mark is not null)
            canvas.DrawText(mark, 14, 2, 30, 18, color, 14f, TextHAlign.Left, TextVAlign.Middle, bold: true);
        if (busy) BusyDot(canvas);
    }

    /// <summary>The status key: pill text and an icon on the state's colour.</summary>
    internal static void Status(IRenderCanvas canvas, string text, string icon, PluginColor background)
    {
        canvas.Clear(background);
        var png = EmbeddedIcon(icon);
        if (png is null)
        {
            canvas.DrawText(text, 2, 2, canvas.Width - 4, canvas.Height - 4, PluginColor.White, 13f,
                TextHAlign.Center, TextVAlign.Middle, bold: true);
            return;
        }
        var size = canvas.Width / 2;
        var x = (canvas.Width - size) / 2;
        var y = Math.Max(0, (canvas.Height - size - CaptionHeight) / 2);
        canvas.DrawImage(png, x, y, size, size);
        canvas.DrawText(text, 2, y + size, canvas.Width - 4, CaptionHeight + 4, PluginColor.White, 11f,
            TextHAlign.Center, TextVAlign.Middle, bold: true);
    }

    /// <summary>Small dot top left: Wardrobe's outfit queue is busy.</summary>
    internal static void BusyDot(IRenderCanvas canvas) =>
        canvas.FillRoundedRectangle(4, 4, BusyDotSize, BusyDotSize, BusyDotSize / 2, BusyColor);
}
