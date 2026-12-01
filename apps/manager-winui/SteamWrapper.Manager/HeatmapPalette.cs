namespace SteamWrapper.Manager;

internal readonly record struct DaySwatch(uint Fill, uint Edge, uint Text);

internal sealed class HeatmapPalette(uint selection, params DaySwatch[] levels)
{
    public uint Selection { get; } = selection;
    public IReadOnlyList<DaySwatch> Levels { get; } = Array.AsReadOnly(levels);
    public DaySwatch ForMinutes(double minutes) => Levels[minutes switch
    {
        <= 0 => 0,
        < 30 => 1,
        < 60 => 2,
        < 120 => 3,
        _ => 4
    }];

    // Fill, hairline and date text. Mid-tone greens need dark date text at this font size.
    public static readonly HeatmapPalette Light = new(0x1F2328,
        new(0xEBEDF0, 0xD9DDE2, 0x57606A),
        new(0x9BE9A8, 0x83CF90, 0x102417),
        new(0x40C463, 0x32AC52, 0x102417),
        new(0x30A14E, 0x258542, 0x091A10),
        new(0x216E39, 0x195C2F, 0xFFFFFF));

    public static readonly HeatmapPalette Dark = new(0xE6EDF3,
        new(0x2D333B, 0x373E47, 0xA0A9B3),
        new(0x0E4429, 0x205436, 0xE6EDF3),
        new(0x006D32, 0x168044, 0xFFFFFF),
        new(0x26A641, 0x41B45B, 0x0B1F12),
        new(0x39D353, 0x55DF6C, 0x0B1F12));
}
