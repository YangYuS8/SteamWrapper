using System.Text.Json;
using System.Windows.Automation;

namespace SteamWrapper.NativeUi.Tests;

internal static partial class Program
{
    private static void PlayToolsFlow(string repo, string publish)
    {
        var fixture = NativeUiFixture.Create(repo, publish);
        FixtureRoots.Add(fixture.Root);
        var before = File.ReadAllBytes(fixture.ProfilesPath);
        File.WriteAllText(Path.Combine(fixture.GameDirectory, "setup_chs.exe"), "excluded fixture");
        Case("Confirm ranked entry and preserve multiline rules", () => WithFixtureWindow(fixture, window =>
        {
            window.SelectName("Native fixture 中文");
            window.Invoke("DetectButton");
            var list = window.ById("EntryCandidates");
            var rows = list.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
            Assert(rows.Count == 1, "Expected one translation entry and no setup executable.");
            ((SelectionItemPattern)rows[0].GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            window.InvokeName("Use selected program");
            Equal("汉化 入口.exe", window.Value("Target"));
            window.Invoke("RulesButton");
            window.InvokeName("Save rules");
            using var saved = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(fixture.DataRoot, "entry-rules.json")));
            var rules = saved.RootElement;
            Equal("50", rules.GetProperty("Weights").GetProperty("*loader*").ToString());
            Assert(rules.GetProperty("Exclude").EnumerateArray().Any(p => p.GetString() == "ue*prereq*"),
                "Saving the rules dialog dropped later lines.");
            BytesEqual(before, File.ReadAllBytes(fixture.ProfilesPath), "Selecting a candidate wrote the profile before Save.");
        }));
    }
}
