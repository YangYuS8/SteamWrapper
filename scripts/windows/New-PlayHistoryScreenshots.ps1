# Run in an interactive Windows session after Invoke-WinUI.ps1 -Action Publish.
[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../../docs/screenshots'),
    [string]$PublishDirectory = (Join-Path $PSScriptRoot '../../target/winui/publish')
)
$ErrorActionPreference = 'Stop'
$publish = (Resolve-Path -LiteralPath $PublishDirectory).Path
$root = Join-Path ([IO.Path]::GetTempPath()) ('SteamWrapper-History-' + [guid]::NewGuid().ToString('N'))
$local = Join-Path $root 'Local'
$data = Join-Path $local 'SteamWrapper'
$steam = Join-Path $root 'Steam'
$sessions = Join-Path $data 'sessions'
$game = Join-Path $steam 'steamapps/common/星空来信'
$null = New-Item -ItemType Directory -Path $game, $sessions, "$data/bin", "$root/Roaming", $OutputDirectory -Force

$today = [datetime]::Today
$featuredMonth = $today.AddDays(1 - $today.Day).AddMonths(-1)
$featuredDay = $featuredMonth.AddDays(7)
while ($featuredDay.DayOfWeek -ne 'Saturday') { $featuredDay = $featuredDay.AddDays(1) }
$random = [Random]::new(9714)
function Write-Session([datetime]$start, [int]$minutes) {
    $pidNumber = $random.Next(4000, 30000)
    $stamp = ([DateTimeOffset]$start).ToUnixTimeMilliseconds()
    $row = @{
        appId = '480'; profile = '480'; name = '星空来信'; target = 'hoshizora_chs.exe'
        start = $stamp; last = $stamp + 60000L * $minutes; finished = $true
        processes = @($pidNumber); active = @(); processNames = @{ "$pidNumber" = 'hoshizora_chs.exe' }
    }
    [IO.File]::WriteAllText("$sessions/demo-$stamp.json", ($row | ConvertTo-Json -Compress))
}
# A completed chapter occupies one uninterrupted week. Outside that week,
# players return more often on weekends and sometimes split a day into two sittings.
for ($day = [datetime]::new($featuredMonth.Year, 1, 1); $day -lt $today; $day = $day.AddDays(1)) {
    $weekend = $day.DayOfWeek -in 'Saturday', 'Sunday'
    $featured = $day.Year -eq $featuredMonth.Year -and $day.Month -eq $featuredMonth.Month
    $chapter = $featured -and $day.Day -in (8..14)
    if ($featured -and $day.Day -in 7,15) { continue }
    $chance = if ($weekend) { .57 } else { .23 }
    if (!$chapter -and $random.NextDouble() -ge $chance) { continue }
    if ($day -eq $featuredDay -or ($weekend -and $random.NextDouble() -lt .4)) {
        Write-Session $day.AddHours(10).AddMinutes($random.Next(0, 105)) $random.Next(30, 86)
    }
    $minutes = $random.Next(12, 157)
    if ($day -eq $featuredDay) { $minutes = 123 }
    if ($chapter -and $day.DayOfWeek -eq 'Wednesday') { $minutes = 19 }
    Write-Session $day.AddHours(18).AddMinutes($random.Next(0, 150)) $minutes
}

Set-Content -LiteralPath "$data/ui-settings.json" -Value '{"language":"zh-CN"}' -Encoding utf8NoBOM
Set-Content -LiteralPath "$steam/steamapps/appmanifest_480.acf" -Encoding utf8NoBOM -Value '"AppState" { "appid" "480" "name" "星空来信" "installdir" "星空来信" }'
Copy-Item "$publish/Runner/*" "$data/bin"
$shell = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
$waitCommand = 'for ($i = 0; $i -lt 180 -and !(Test-Path -LiteralPath ''finished''); $i++) { Start-Sleep -Seconds 1 }'
# Use a TOML basic string so temporary paths containing apostrophes also work.
$dirToml = ConvertTo-Json $game -Compress
$shellToml = ConvertTo-Json $shell -Compress
@"
version = 2
[profiles."481"]
name = "夏日回声"
game_dir = $dirToml
target = $shellToml
working_dir = $dirToml
args = ["-NoProfile", "-Command", $(ConvertTo-Json $waitCommand -Compress)]
wait_mode = "job"
"@ | Set-Content -LiteralPath "$data/profiles.toml" -Encoding utf8NoBOM
function Start-Fixture([string]$file, [string[]]$arguments) {
    $start = [Diagnostics.ProcessStartInfo]::new($file)
    $start.UseShellExecute = $false
    $start.Environment['LOCALAPPDATA'] = $local
    $start.Environment['APPDATA'] = "$root/Roaming"
    $start.Environment['STEAM_DIR'] = $steam
    $start.Environment['STEAMWRAPPER_E2E_ROOT'] = $root
    $start.Environment['STEAMWRAPPER_HISTORY_DIR'] = $sessions
    foreach ($arg in $arguments) { $start.ArgumentList.Add($arg) }
    [Diagnostics.Process]::Start($start)
}

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class CalendarCapture {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32")] public static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32")] public static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
}
'@
[void][CalendarCapture]::SetThreadDpiAwarenessContext(-4)
$uia = [Windows.Automation.AutomationElement]
function Wait-Element([scriptblock]$query) {
    $limit = [datetime]::UtcNow.AddSeconds(18)
    do {
        $found = & $query
        if ($found) { return $found }
        Start-Sleep -Milliseconds 150
    } while ([datetime]::UtcNow -lt $limit)
    throw "Timed out locating $query in the isolated Manager."
}
function Find-Element($parent, $property, $value) {
    $parent.FindFirst([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.PropertyCondition]::new($property, $value))
}
function Invoke-Button($element) { $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Select-Option($combo, $label) {
    $combo.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $item = Wait-Element { Find-Element $history $uia::NameProperty $label }
    $item.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
}
function Select-FeaturedDay {
    $prefix = $featuredDay.ToString('yyyy-MM-dd')
    $buttons = [Windows.Automation.PropertyCondition]::new($uia::ControlTypeProperty, [Windows.Automation.ControlType]::Button)
    $cell = Wait-Element { $history.FindAll([Windows.Automation.TreeScope]::Descendants, $buttons) |
        Where-Object { $_.Current.Name.StartsWith($prefix) } | Select-Object -First 1 }
    Invoke-Button $cell
    $null = Wait-Element { Find-Element $history $uia::NameProperty $prefix }
}
function Capture([string]$name, [int]$width, [int]$height) {
    $hwnd = [IntPtr]$history.Current.NativeWindowHandle
    $dpi = [CalendarCapture]::GetDpiForWindow($hwnd)
    if (![CalendarCapture]::SetWindowPos($hwnd, 0, 0, 0, [int]($width*$dpi/96), [int]($height*$dpi/96), 6)) { throw 'Resize failed.' }
    Start-Sleep -Milliseconds 550
    $rect = [CalendarCapture+Rect]::new()
    if (![CalendarCapture]::GetWindowRect($hwnd, [ref]$rect)) { throw 'Cannot measure the history window.' }
    $image = [Drawing.Bitmap]::new($rect.Right - $rect.Left, $rect.Bottom - $rect.Top)
    try {
        $graphics = [Drawing.Graphics]::FromImage($image)
        try {
            $dc = $graphics.GetHdc()
            try { if (![CalendarCapture]::PrintWindow($hwnd, $dc, 2)) { throw 'PrintWindow failed.' } }
            finally { $graphics.ReleaseHdc($dc) }
        } finally { $graphics.Dispose() }
        $image.Save((Join-Path $OutputDirectory "$name.png"), [Drawing.Imaging.ImageFormat]::Png)
        Write-Output "$name $($image.Width)x$($image.Height) DPI=$dpi"
    } finally { $image.Dispose() }
}

$runner = Start-Fixture "$data/bin/SteamWrapperRunner.exe" @('--appid','481','--','original.exe')
try {
    $manager = Start-Fixture "$publish/SteamWrapper.Manager.exe" @()
    $main = Wait-Element {
        $manager.Refresh()
        if ($manager.MainWindowHandle -ne [IntPtr]::Zero) { $uia::FromHandle($manager.MainWindowHandle) }
    }
    Invoke-Button (Wait-Element { Find-Element $main $uia::AutomationIdProperty 'HistoryButton' })
    $history = Wait-Element {
        $windows = $uia::RootElement.FindAll([Windows.Automation.TreeScope]::Children, [Windows.Automation.PropertyCondition]::new($uia::ProcessIdProperty, $manager.Id))
        $windows | Where-Object { $_.Current.Name -eq '游玩记录' } | Select-Object -First 1
    }
    $text = [Windows.Automation.PropertyCondition]::new($uia::ControlTypeProperty, [Windows.Automation.ControlType]::Text)
    $null = Wait-Element { $history.FindAll([Windows.Automation.TreeScope]::Descendants, $text) |
        Where-Object { $_.Current.Name -like '*正在游玩*夏日回声*' -and $_.Current.Name -notlike '*00:00:00*' } | Select-Object -First 1 }
    if ($featuredDay.Year -ne $today.Year) { Invoke-Button (Find-Element $history $uia::NameProperty '上一周期') }
    Select-FeaturedDay
    Capture 'play-history' 940 720
    if ($featuredDay.Year -ne $today.Year) { Invoke-Button (Find-Element $history $uia::NameProperty '下一周期') }
    $combos = $history.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.PropertyCondition]::new($uia::ControlTypeProperty, [Windows.Automation.ControlType]::ComboBox))
    Select-Option $combos[1] '月视图'
    Select-Option $combos[0] '星空来信  ·  480'
    Invoke-Button (Wait-Element { Find-Element $history $uia::NameProperty '上一周期' })
    Select-FeaturedDay
    Capture 'play-month' 760 830
} finally {
    [IO.File]::WriteAllText("$game/finished", '')
    if ($history) { $history.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
    if ($manager -and !$manager.HasExited) { [void]$manager.CloseMainWindow() }
    if (!$runner.WaitForExit(12000)) { throw "The isolated Runner is still active in $root." }
    if ($runner.ExitCode -ne 0) { throw "The isolated Runner returned $($runner.ExitCode). See $data/logs." }
}
