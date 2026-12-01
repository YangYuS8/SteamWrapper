using Microsoft.VisualStudio.TestTools.UnitTesting;
using SteamWrapper.Application.Services;

namespace SteamWrapper.Application.Tests;

[TestClass]
public class PlayToolsTests
{
    [TestMethod]
    public void ScanHonorsWeightsExclusionsAndUserFolders()
    {
        using var f = new ServiceFixture();
        f.Write("日本語 游戏/bin/game_chs.exe", "");
        f.Write("日本語 游戏/game.exe", "");
        f.Write("日本語 游戏/tools/game_chs.exe", "");
        f.Write("日本語 游戏/setup_chs.exe", "");
        var rules = EntryRules.Default with { Weights = new() { ["*chs*"] = 72 }, IgnoreDirectories = ["tools"] };
        var store = new EntryRuleStore(f.Directory("data"));
        store.Save(rules);
        var entries = EntryScanner.Scan(f.Directory("日本語 游戏"), store.Load());
        Assert.HasCount(2, entries);
        Assert.AreEqual(72, entries[0].Score);
        Assert.AreEqual("*chs*", entries[0].Matches.Single());
    }

    [TestMethod]
    public async Task LegacySteamLibraryReadsBomAndEscapedUnicodePaths()
    {
        using var f = new ServiceFixture();
        var steam = f.Directory("Steam");
        var library = f.Directory("游戏 Library 日本語");
        f.Directory("游戏 Library 日本語/steamapps/common/星空");
        f.Write("Steam/steamapps/libraryfolders.vdf", "\uFEFF\"LibraryFolders\" { \"1\" \"" + library.Replace("\\", "\\\\") + "\" }");
        f.Write("游戏 Library 日本語/steamapps/appmanifest_480.acf", "\uFEFF\"AppState\" { \"appid\" \"480\" \"name\" \"夜空\" \"installdir\" \"星空\" }");
        var result = await new SteamScanner(k => k == "STEAMWRAPPER_E2E_ROOT" ? f.Root : null).ScanAsync(steam);
        Assert.AreEqual("夜空", result.Games.Single().Name);
    }

    [TestMethod]
    public void InterruptedSessionStopsAtLastDurableHeartbeat()
    {
        using var f = new ServiceFixture();
        var folder = f.Directory("portable");
        f.Write("portable/game.json", """{"appId":"42","name":"A","profile":"42","target":"a.exe","start":10000,"last":15000,"finished":false,"processes":[123],"active":[123]}""");
        f.Write("portable/unfinished.tmp", "{");
        f.Write("portable/unreadable.json", "{");
        var record = PlayHistory.Read(folder).Single();
        Assert.IsFalse(record.IsLive(DateTimeOffset.FromUnixTimeMilliseconds(40000)));
        Assert.AreEqual(TimeSpan.FromSeconds(5), PlayHistory.Split(record,TimeZoneInfo.Utc).Single().Duration);
    }

    [TestMethod]
    public void CalendarFiltersTheGameAndCountsACrossMonthSessionOnlyOnce()
    {
        static PlaySession Session(string id, int day, int hour, int minutes)
        {
            var start = new DateTimeOffset(2026, 1, day, hour, 0, 0, TimeSpan.Zero);
            return new(id, id, id, "game.exe", start.ToUnixTimeMilliseconds(), start.AddMinutes(minutes).ToUnixTimeMilliseconds(), true, [], []);
        }
        PlaySession[] sessions = [Session("42", 31, 23, 1500), Session("42", 29, 12, 90), Session("43", 31, 23, 80)];
        var result = PlayHistory.Summarize(sessions, "42", new(2026, 2, 1), new(2026, 3, 1), TimeZoneInfo.Utc);
        Assert.AreEqual(TimeSpan.FromHours(24), result.Total);
        Assert.AreEqual(1, result.Count);
        Assert.AreEqual(1, result.LongestStreak);
        Assert.AreEqual(1, result.Days.Count);
        var year = PlayHistory.Summarize(sessions, null, new(2026, 1, 1), new(2027, 1, 1), TimeZoneInfo.Utc);
        Assert.AreEqual(3, year.Count);
        Assert.AreEqual(3, year.Days.Count);
        Assert.AreEqual(2, year.LongestStreak);
        Assert.AreEqual(TimeSpan.FromMinutes(1670), year.Total);
    }

    [TestMethod]
    public void MidnightAndRepeatedHourUseElapsedInstants()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var start = DateTimeOffset.Parse("2025-11-01T23:30:00-04:00");
        var end = DateTimeOffset.Parse("2025-11-02T02:30:00-05:00");
        var session = new PlaySession("42", "A", "42", "game.exe", start.ToUnixTimeMilliseconds(),
            end.ToUnixTimeMilliseconds(), true, [], []);
        var days = PlayHistory.Split(session, zone).ToArray();
        Assert.AreEqual(TimeSpan.FromMinutes(30), days[0].Duration);
        Assert.AreEqual(TimeSpan.FromHours(3.5), days[1].Duration);
    }
}
