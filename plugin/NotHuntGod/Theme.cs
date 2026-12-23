using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace NotHuntGod;

/// <summary>Dusk Hunting Desk palette shared by the main window and settings.</summary>
public static class Theme
{
    public static readonly Vector4 Window = Hex("#11171E");
    public static readonly Vector4 Panel = Hex("#151C24");
    public static readonly Vector4 PanelDeep = Hex("#0B1118");
    public static readonly Vector4 PanelHover = Hex("#212C38");
    public static readonly Vector4 Line = Hex("#2A3542");
    public static readonly Vector4 Text = Hex("#EDF1F5");
    public static readonly Vector4 Muted = Hex("#96A4B4");
    public static readonly Vector4 Dim = Hex("#6C7A8B");
    public static readonly Vector4 Gold = Hex("#E5BF7F");
    public static readonly Vector4 GoldSoft = Hex("#E8D3AD");
    public static readonly Vector4 Cream = Hex("#FFF4DF");
    public static readonly Vector4 Mint = Hex("#74D7B4");
    public static readonly Vector4 Sky = Hex("#83BDF8");
    public static readonly Vector4 Violet = Hex("#C5A5FF");
    public static readonly Vector4 Amber = Hex("#EFC36D");
    public static readonly Vector4 Blocked = Hex("#D49992");
    public static readonly Vector4 Inactive = Hex("#7F8CA0");
    public static readonly Vector4 Danger = Hex("#FF8178");

    public static Vector4 Hex(string hex)
    {
        if (hex.StartsWith('#')) hex = hex[1..];
        if (hex.Length == 6) hex += "FF";
        var value = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new Vector4(
            ((value >> 24) & 0xFF) / 255f,
            ((value >> 16) & 0xFF) / 255f,
            ((value >> 8) & 0xFF) / 255f,
            (value & 0xFF) / 255f);
    }

    public static Vector4 WithAlpha(Vector4 color, float alpha) => new(color.X, color.Y, color.Z, color.W * alpha);

    public static uint U32(Vector4 color, float alpha = 1f) => ImGui.GetColorU32(WithAlpha(color, alpha));

    public static Vector4 ReachColor(ReachKind kind) => kind switch
    {
        ReachKind.Same => Mint,
        ReachKind.Dc => Sky,
        ReachKind.Xdc => Violet,
        ReachKind.Wait => Amber,
        ReachKind.Blocked => Blocked,
        _ => Inactive,
    };

    public static Vector4 GroupColor(ReachGroup group) => group switch
    {
        ReachGroup.Ready => Mint,
        ReachGroup.Wait => Amber,
        ReachGroup.Blocked => Blocked,
        _ => Inactive,
    };

    public static string GroupKey(ReachGroup group) => group switch
    {
        ReachGroup.Ready => "ready",
        ReachGroup.Wait => "wait",
        ReachGroup.Blocked => "blocked",
        _ => "inactive",
    };

    public static string GroupTitle(ReachGroup group) => group switch
    {
        ReachGroup.Ready => "现在可以出发",
        ReachGroup.Wait => "先确认一下",
        ReachGroup.Blocked => "当前去不了",
        _ => "本轮暂无情报",
    };
}
