using System.Text.Json;

namespace SteamWrapper.Application.Services;

public sealed record PlaySession(string AppId, string Name, string Profile, string Target, long Start, long Last,
    bool Finished, uint[] Processes, uint[] Active)
{
    public Dictionary<uint, string>? ProcessNames { get; init; }
    public string DescribeProcess(uint pid) => ProcessNames?.TryGetValue(pid, out var name) == true ? $"{name} ({pid})" : $"PID {pid}";
    public bool IsLive(DateTimeOffset now) => !Finished && Last <= now.ToUnixTimeMilliseconds() + 1000 &&
        now.ToUnixTimeMilliseconds() - Last < 16000;
}

public sealed record DaySlice(DateOnly Day, TimeSpan Duration, PlaySession Session);

public sealed class PlayHistoryReader(string directory)
{
    private Dictionary<string, (DateTime Stamp, long Length, PlaySession Session)> snapshots = new(StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public IReadOnlyList<PlaySession> Read()
    {
        var result = new List<PlaySession>();
        if (!Directory.Exists(directory)) return result;
        var next = new Dictionary<string, (DateTime Stamp, long Length, PlaySession Session)>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.json"))
        {
            try
            {
                if ((file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                var stamp = file.LastWriteTimeUtc;
                var length = file.Length;
                if (snapshots.TryGetValue(file.Name, out var cached) && cached.Stamp == stamp && cached.Length == length)
                {
                    next[file.Name] = cached;
                    result.Add(cached.Session);
                    continue;
                }
                using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > 256 * 1024) continue;
                var s = JsonSerializer.Deserialize<PlaySession>(stream, Options);
                if (s is { Name: not null, AppId: not null, Active: not null, Processes: not null, Target: not null } &&
                    s.Start >= 0 && s.Start <= s.Last && s.Last <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
                {
                    result.Add(s);
                    next[file.Name] = (stamp, length, s);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        }
        snapshots = next;
        return result.OrderByDescending(s => s.Start).ToArray();
    }

}

public static class PlayHistory
{
    public static IReadOnlyList<PlaySession> Read(string directory) => new PlayHistoryReader(directory).Read();

    public static IEnumerable<DaySlice> Split(PlaySession session, TimeZoneInfo zone)
    {
        var cursor = DateTimeOffset.FromUnixTimeMilliseconds(session.Start);
        var end = DateTimeOffset.FromUnixTimeMilliseconds(session.Last);
        while (cursor < end)
        {
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(cursor, zone).DateTime);
            if (day == DateOnly.MaxValue) { yield return new(day, end - cursor, session); yield break; }
            var midnight = day.AddDays(1).ToDateTime(TimeOnly.MinValue);
            while (zone.IsInvalidTime(midnight)) midnight = midnight.AddMinutes(1);
            var offset = zone.IsAmbiguousTime(midnight) ? zone.GetAmbiguousTimeOffsets(midnight).Max() : zone.GetUtcOffset(midnight);
            var next = new DateTimeOffset(midnight, offset);
            var stop = next < end ? next : end;
            yield return new(day, stop - cursor, session);
            cursor = stop;
        }
    }
}
