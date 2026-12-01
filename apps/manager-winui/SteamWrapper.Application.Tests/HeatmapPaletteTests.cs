using Microsoft.VisualStudio.TestTools.UnitTesting;
using SteamWrapper.Manager;

namespace SteamWrapper.Application.Tests;

[TestClass]
public class HeatmapPaletteTests
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void CalendarUsesTheSameFiveReadableLevelsAsTheLegend(bool dark)
    {
        var palette = dark ? HeatmapPalette.Dark : HeatmapPalette.Light;
        uint[] fills = dark
            ? [0x2D333B, 0x0E4429, 0x006D32, 0x26A641, 0x39D353]
            : [0xEBEDF0, 0x9BE9A8, 0x40C463, 0x30A14E, 0x216E39];
        double[] starts = [0, 0.01, 30, 60, 120];
        for (var level = 0; level < fills.Length; level++)
        {
            var swatch = palette.Levels[level];
            Assert.AreEqual(fills[level], swatch.Fill);
            Assert.AreEqual(swatch, palette.ForMinutes(starts[level]));
            if (level > 1) Assert.AreEqual(palette.Levels[level - 1], palette.ForMinutes(starts[level] - .01));
            Assert.IsTrue(Contrast(swatch.Fill, swatch.Text) >= 4.5, $"Date text on level {level}");
            Assert.AreNotEqual(swatch.Fill, swatch.Edge);
            if (level > 0)
                Assert.AreEqual(dark, Luminance(swatch.Fill) > Luminance(fills[level - 1]), $"Level {level} brightness");
        }
        Assert.AreEqual(palette.Levels[4], palette.ForMinutes(400));
        Assert.AreEqual(dark ? 0xE6EDF3u : 0x1F2328u, palette.Selection);
        Assert.IsTrue(Contrast(palette.Selection, dark ? 0x202020u : 0xFAFAFAu) >= 3);
    }

    private static double Contrast(uint a, uint b)
    {
        var first = Luminance(a);
        var second = Luminance(b);
        return (Math.Max(first, second) + .05) / (Math.Min(first, second) + .05);
    }

    private static double Luminance(uint rgb)
    {
        static double Linear(uint channel)
        {
            var value = (channel & 255) / 255.0;
            return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
        }
        return .2126 * Linear(rgb >> 16) + .7152 * Linear(rgb >> 8) + .0722 * Linear(rgb);
    }
}
