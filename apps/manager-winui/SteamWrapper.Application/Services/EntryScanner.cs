using System.IO.Enumeration;
using System.Text.Json;

namespace SteamWrapper.Application.Services;

public sealed record EntryRules(Dictionary<string, int> Weights, string[] Exclude, string[] IgnoreDirectories,
    string[] ExtraDirectories, string? LocaleEmulator)
{
    public static EntryRules Default => new(new()
    {
        ["*chs*"] = 80, ["*cht*"] = 80, ["*汉化*"] = 90, ["*漢化*"] = 90,
        ["*cn"] = 65, ["*sc"] = 60, ["*tc"] = 60, ["*patch*"] = 55, ["*loader*"] = 50,
        ["*launcher*"] = 35
    }, ["unins*", "UnityCrashHandler*", "CrashReport*", "vcredist*", "dxsetup*", "setup*", "config*", "ue*prereq*", "LEProc"],
        [".git", "_CommonRedist", "redist", "node_modules"], [], null);

    public void Validate()
    {
        if (Weights is null || Exclude is null || IgnoreDirectories is null || ExtraDirectories is null ||
            Weights.Count > 128 || Weights.Values.Any(n => n is < 1 or > 100) ||
            Exclude.Length > 128 || IgnoreDirectories.Length > 128 || ExtraDirectories.Length > 32 ||
            Weights.Keys.Concat(Exclude).Concat(IgnoreDirectories).Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 128) ||
            ExtraDirectories.Any(s => !Path.IsPathFullyQualified(s)) ||
            (!string.IsNullOrEmpty(LocaleEmulator) && !Path.IsPathFullyQualified(LocaleEmulator)))
            throw new InvalidDataException("Invalid scan settings.");
    }
}

public sealed class EntryRuleStore(string root)
{
    public static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private string PathName => Path.Combine(root, "entry-rules.json");
    public EntryRules Load()
    {
        if (!File.Exists(PathName)) return EntryRules.Default;
        using var stream = new FileStream(PathName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > 128 * 1024) throw new InvalidDataException("Scan settings exceed 128 KiB.");
        var rules = JsonSerializer.Deserialize<EntryRules>(stream) ?? throw new InvalidDataException("Missing scan settings.");
        rules.Validate();
        return rules;
    }

    public void Save(EntryRules rules)
    {
        rules.Validate();
        Directory.CreateDirectory(root);
        var temp = PathName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, rules, Options);
                file.Flush(true);
            }
            File.Move(temp, PathName, true);
        }
        finally { File.Delete(temp); }
    }
}

public sealed record EntryCandidate(string Path, int Score, string[] Matches);
public static class EntryScanner
{
    public static IReadOnlyList<EntryCandidate> Scan(string folder, EntryRules rules, CancellationToken cancellation = default)
    {
        rules.Validate();
        var entries = new List<EntryCandidate>();
        var dirs = new Stack<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in rules.ExtraDirectories.Prepend(folder).Where(Path.IsPathFullyQualified))
            dirs.Push(Path.GetFullPath(root));
        int inspected = 0;
        while (dirs.TryPop(out var dir))
        {
            cancellation.ThrowIfCancellationRequested();
            if (!visited.Add(dir)) continue;
            try
            {
                if (!Directory.Exists(dir) || (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
                foreach (var file in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (++inspected > 100000) throw new InvalidDataException("Scan exceeded 100000 entries. Select a smaller folder.");
                    if ((file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if ((file.Attributes & FileAttributes.Directory) != 0)
                    {
                        if (!rules.IgnoreDirectories.Any(p => Match(p, file.Name))) dirs.Push(file.FullName);
                        continue;
                    }
                    var name = Path.GetFileNameWithoutExtension(file.Name);
                    if (!file.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) || rules.Exclude.Any(p => Match(p, name))) continue;
                    var hits = rules.Weights.Where(x => Match(x.Key, name)).OrderByDescending(x => x.Value).ToArray();
                    entries.Add(new(file.FullName, hits.Select(x => x.Value).DefaultIfEmpty(0).Max(), hits.Select(x => x.Key).ToArray()));
                }
            }
            catch (Exception error) when (error is UnauthorizedAccessException or IOException) { }
        }
        return entries.OrderByDescending(x => x.Score).ThenBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static string? FindEmulator(string gameDir, EntryRules rules, string appDir)
    {
        if (!string.IsNullOrWhiteSpace(rules.LocaleEmulator)) return File.Exists(rules.LocaleEmulator) ? rules.LocaleEmulator : null;
        var roots = new List<string> { gameDir, appDir };
        var sandbox = Environment.GetEnvironmentVariable("STEAMWRAPPER_E2E_ROOT");
        roots.AddRange(rules.ExtraDirectories);
        if (string.IsNullOrEmpty(sandbox))
        {
            roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            roots.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
        }
        return roots.Where(Path.IsPathFullyQualified).SelectMany(root => new[] { "", "Locale Emulator", "Locale.Emulator" }
            .Select(sub => Path.Combine(root, sub, "LEProc.exe"))).FirstOrDefault(File.Exists);
    }

    private static bool Match(string pattern, string value) => FileSystemName.MatchesSimpleExpression(pattern, value, true);
}
