using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using SteamWrapper.Application.Localization;
using SteamWrapper.Application.Services;

namespace SteamWrapper.Manager;

public sealed partial class MainWindow
{
    private EntryRuleStore Rules => new(paths.Root);
    private HistoryWindow? historyWindow;
    private TrayIcon? tray;
    private void PlayError(Exception error) => ShowStatus(Messages.Text("PlayToolError", error), InfoBarSeverity.Error);
    private string HistoryDirectory => Environment.GetEnvironmentVariable("STEAMWRAPPER_E2E_ROOT") is null &&
        Environment.GetEnvironmentVariable("STEAMWRAPPER_HISTORY_DIR") is string path &&
        Path.IsPathFullyQualified(path) ? path : Path.Combine(paths.Root, "sessions");
    private ContentDialog ToolDialog(string title, string accept, object content) => new()
    {
        XamlRoot = Root.XamlRoot, Title = localizer[title], PrimaryButtonText = localizer[accept],
        CloseButtonText = localizer["Cancel"], Content = content
    };

    private async void Detect_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        try
        {
            var rules = Rules.Load();
            var root = ReadText(GameDirectoryInput);
            var candidates = await Task.Run(() => EntryScanner.Scan(root, rules));
            var emulator = EntryScanner.FindEmulator(root, rules, AppContext.BaseDirectory);
            var list = new ListView { MaxHeight = 320, SelectionMode = ListViewSelectionMode.Single };
            AutomationProperties.SetAutomationId(list, "EntryCandidates");
            foreach (var c in candidates)
            {
                var row = new StackPanel { Spacing = 3, Padding = new Thickness(0, 5, 0, 5) };
                row.Children.Add(new TextBlock { Text = $"{c.Score}   {Path.GetFileName(c.Path)}", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                row.Children.Add(new TextBlock { Text = Path.IsPathFullyQualified(root) ? Path.GetRelativePath(root, c.Path) : c.Path, TextWrapping = TextWrapping.Wrap, Opacity = .75 });
                row.Children.Add(new TextBlock { Text = c.Matches.Length > 0 ? string.Join(" · ", c.Matches) : localizer["NoRuleMatch"], FontSize = 12 });
                list.Items.Add(new ListViewItem { Content = row, Tag = c });
            }
            var useLe = new CheckBox { Content = localizer["UseLE"], IsEnabled = emulator is not null };
            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(new TextBlock { Text = localizer[candidates.Count == 0 ? "NoEntries" : "EntryHint"], TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(list);
            panel.Children.Add(useLe);
            var dialog = ToolDialog("DetectEntries", "UseEntry", panel);
            dialog.IsPrimaryButtonEnabled = false;
            list.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = list.SelectedItem is not null;
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || list.SelectedItem is not ListViewItem { Tag: EntryCandidate selected }) return;
            if (!Path.IsPathFullyQualified(root) || !IsBelow(selected.Path, root))
                GameDirectoryInput.Text = Path.GetDirectoryName(selected.Path)!;
            if (useLe.IsChecked == true)
            {
                TargetInput.Text = emulator!;
                var previous = arguments.Select(ReadText).ToArray();
                foreach (var input in arguments) textValues.Remove(input);
                arguments.Clear();
                ArgumentRows.Children.Clear();
                AddArgument(selected.Path);
                foreach (var value in previous) AddArgument(value);
            }
            else TargetInput.Text = Path.GetRelativePath(GameDirectoryInput.Text, selected.Path);
            MarkDirty();
        }
        catch (Exception error) { PlayError(error); }
        finally { SetBusy(false); }
    }

    private static bool IsBelow(string path, string root)
    {
        var relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private async void Rules_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var rules = Rules.Load();
            var panel = new StackPanel { Spacing = 12, MinWidth = 370 };
            TextBox Field(string key, IEnumerable<string> values)
            {
                var box = new TextBox { Header = localizer[key], AcceptsReturn = true, Text = string.Join("\r", values),
                    TextWrapping = TextWrapping.Wrap, MaxHeight = 100 };
                panel.Children.Add(box);
                return box;
            }
            var weights = Field("RuleWeights", rules.Weights.Select(p => $"{p.Value} {p.Key}"));
            var excludes = Field("RuleExcludes", rules.Exclude);
            var ignored = Field("RuleIgnore", rules.IgnoreDirectories);
            var folders = Field("RuleFolders", rules.ExtraDirectories);
            var emulator = Field("RuleEmulator", [rules.LocaleEmulator ?? ""]);
            emulator.AcceptsReturn = false;
            var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
            panel.Children.Add(message);
            var dialog = ToolDialog("ScanRules", "SaveOnlyRules", new ScrollViewer { Content = panel, MaxHeight = 470 });
            dialog.PrimaryButtonClick += (_, args) =>
            {
                try
                {
                    static string[] Lines(TextBox box) => box.Text.Split(['\n','\r'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    var table = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    foreach (var line in Lines(weights))
                    {
                        var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        if (parts.Length != 2 || !int.TryParse(parts[0], out var score)) throw new FormatException(localizer["RuleWeights"]);
                        table.Add(parts[1], score);
                    }
                    Rules.Save(new(table, Lines(excludes), Lines(ignored), Lines(folders), emulator.Text.Trim()));
                }
                catch (Exception error) { args.Cancel = true; message.Text = error.Message; }
            };
            await dialog.ShowAsync();
        }
        catch (Exception error) { PlayError(error); }
    }

    private async void TestGame_Click(object sender, RoutedEventArgs e)
    {
        if (busy || dirty || editing is null || isNew || editing.Platform is not (null or "windows")) { ShowStatus(Messages.Text("TestSaved"), InfoBarSeverity.Informational); return; }
        var profile = editing;
        SetBusy(true);
        try
        {
            var status = await runner.InspectAsync();
            if (!status.IsReady) { ShowStatus(status.Text, InfoBarSeverity.Warning); return; }
            var start = new ProcessStartInfo(paths.RunnerPath) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("--appid");
            start.ArgumentList.Add(profile.AppId ?? profile.Key);
            using var launched = Process.Start(start);
            ShowStatus(Messages.Text("TestStarted"), InfoBarSeverity.Informational);
        }
        catch (Exception error) { PlayError(error); }
        finally { SetBusy(false); }
    }

    private void History_Click(object sender, RoutedEventArgs e) => OpenHistory();
    private void OpenHistory()
    {
        try
        {
            if (historyWindow is null)
            {
                historyWindow = new HistoryWindow(HistoryDirectory, localizer);
                historyWindow.Closed += (_, _) => historyWindow = null;
            }
            historyWindow.Activate();
        }
        catch (Exception error) { PlayError(error); }
    }

    private void Tray_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            tray ??= new TrayIcon(this, localizer, RestoreWindow, OpenHistory, () =>
            {
                Directory.CreateDirectory(paths.LogsDirectory);
                using var folder = Process.Start(new ProcessStartInfo(paths.LogsDirectory) { UseShellExecute = true });
            }, () => { RestoreWindow(); Close(); }, HistoryDirectory);
            AppWindow.Hide();
        }
        catch (Exception error) { PlayError(error); }
    }

    private void RestoreWindow() { AppWindow.Show(); Activate(); }
}
