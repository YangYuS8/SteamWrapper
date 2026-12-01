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

public sealed record PlayPeriod(ILookup<DateOnly, DaySlice> Days, TimeSpan Total, int Count, int ActiveDays, int LongestStreak);

public static class PlayHistory
{
    public static IReadOnlyList<PlaySession> Read(string directory) => new PlayHistoryReader(directory).Read();

    public static PlayPeriod Summarize(IEnumerable<PlaySession> sessions, string? appId, DateOnly first, DateOnly end, TimeZoneInfo zone)
    {
        var startTime = Midnight(first, zone);
        var endTime = Midnight(end, zone);
        var slices = new List<DaySlice>();
        int count = 0;
        foreach (var session in sessions)
        {
            if (appId is not null && session.AppId != appId) continue;
            var start = DateTimeOffset.FromUnixTimeMilliseconds(session.Start);
            var last = DateTimeOffset.FromUnixTimeMilliseconds(session.Last);
            if (start >= endTime || last < startTime || (last == startTime && start < last)) continue;
            count++;
            if (start == last)
                slices.Add(new(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, zone).DateTime), TimeSpan.Zero, session));
            else
                slices.AddRange(Split(session, zone, start < startTime ? startTime : start, last > endTime ? endTime : last));
        }
        var days = slices.ToLookup(s => s.Day);
        int streak = 0, longest = 0, active = 0;
        DateOnly? previous = null;
        foreach (var day in days.Where(g => g.Any(s => s.Duration > TimeSpan.Zero)).Select(g => g.Key).Order())
        {
            active++;
            streak = previous?.AddDays(1) == day ? streak + 1 : 1;
            longest = Math.Max(longest, streak);
            previous = day;
        }
        return new(days, TimeSpan.FromTicks(slices.Sum(s => s.Duration.Ticks)), count, active, longest);
    }

    public static IEnumerable<DaySlice> Split(PlaySession session, TimeZoneInfo zone) => Split(session, zone,
        DateTimeOffset.FromUnixTimeMilliseconds(session.Start), DateTimeOffset.FromUnixTimeMilliseconds(session.Last));

    private static IEnumerable<DaySlice> Split(PlaySession session, TimeZoneInfo zone, DateTimeOffset cursor, DateTimeOffset end)
    {
        while (cursor < end)
        {
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(cursor, zone).DateTime);
            if (day == DateOnly.MaxValue) { yield return new(day, end - cursor, session); yield break; }
            var next = Midnight(day.AddDays(1), zone);
            var stop = next < end ? next : end;
            yield return new(day, stop - cursor, session);
            cursor = stop;
        }
    }

    private static DateTimeOffset Midnight(DateOnly day, TimeZoneInfo zone)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(midnight)) midnight = midnight.AddMinutes(1);
        var offset = zone.IsAmbiguousTime(midnight) ? zone.GetAmbiguousTimeOffsets(midnight).Max() : zone.GetUtcOffset(midnight);
        return new DateTimeOffset(midnight, offset);
    }
}
