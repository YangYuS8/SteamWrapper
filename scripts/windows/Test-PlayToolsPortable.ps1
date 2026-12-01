[CmdletBinding()]
param([Parameter(Mandatory)][string]$PackageDirectory)
$ErrorActionPreference='Stop'
if (-not $IsWindows -or -not [Environment]::UserInteractive) {
    throw 'Portable UI smoke testing requires an interactive Windows desktop.'
}
. (Join-Path $PSScriptRoot 'WinUIRelease.ps1')
$releaseRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../target/winui/releases'))
$packagePath = Assert-WinUIReleasePath (Resolve-Path -LiteralPath $PackageDirectory).Path $releaseRoot
$null = Test-WinUIReleasePackageDirectory -PackageDirectory $packagePath
$root=Join-Path $env:TEMP ("SteamWrapper-portable-"+[Guid]::NewGuid().ToString("N"))
$zipPath = (Get-ChildItem -LiteralPath $packagePath -Filter '*.zip' -File).FullName
[IO.Compression.ZipFile]::ExtractToDirectory($zipPath,$root)
$package=(Get-ChildItem $root -Directory).FullName
$gui=Join-Path $package 'SteamWrapper.Manager.exe'
$facade=Join-Path $package 'SteamWrapper.exe'
$runner=Join-Path $package 'Runner/SteamWrapperRunner.exe'
$local=Join-Path $root 'Local'
$data=Join-Path $local 'SteamWrapper'
$game=Join-Path $root '日本語 中文 Game'
$steam=Join-Path $root 'Steam'
New-Item -ItemType Directory -Path "$steam/steamapps",$game,$data,"$root/Roaming" -Force | Out-Null
function Start-Isolated([string]$exe,[string[]]$words) {
    $p=[Diagnostics.ProcessStartInfo]::new($exe)
    $p.UseShellExecute=$false
    $p.RedirectStandardOutput=$true
    $p.RedirectStandardError=$true
    $p.Environment['LOCALAPPDATA']=$local
    $p.Environment['APPDATA']="$root/Roaming"
    $p.Environment['STEAM_DIR']=$steam
    $p.Environment['STEAMWRAPPER_E2E_ROOT']=$root
    $p.Environment['SW_MARKER']='portable'
    foreach ($word in $words) {$p.ArgumentList.Add($word)}
    [Diagnostics.Process]::Start($p)
}
function Assert-Exit($p,$wanted) {
    if (-not $p.WaitForExit(30000)) {throw "Process timeout $($p.Id)"}
    if ($p.ExitCode -ne $wanted) {throw "Expected $wanted, received $($p.ExitCode): $($p.StandardError.ReadToEnd())"}
}
foreach ($exe in @($runner,$facade)) {
   $p=Start-Isolated $exe @('--help');Assert-Exit $p 0
   if ($p.StandardOutput.ReadToEnd() -notmatch '--appid') {throw 'Missing CLI help'}
}
@"
version = 2
[profiles."480"]
name = "portable smoke"
game_dir = '$game'
target = 'C:\Windows\System32\cmd.exe'
args = ['/d','/c','echo %SW_MARKER%> ran.txt & exit 23']
wait_mode = 'job'
"@ | Set-Content "$data/profiles.toml" -Encoding utf8NoBOM
$p=Start-Isolated $facade @('--appid','480','--','日本語 中文.exe');Assert-Exit $p 23
if ((Get-Content "$game/ran.txt" -Raw).Trim() -ne 'portable') {throw 'Wrong working directory or environment'}
if (-not (Get-ChildItem "$data/sessions" -Filter '*.json')) {throw 'Missing history'}
$v1=Join-Path $game 'SteamWrapper.exe'
Copy-Item $facade $v1
$p=Start-Isolated $v1 @();Assert-Exit $p 0
[IO.File]::WriteAllText("$game/wrapper.config.json",'{"LauncherExe":"C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe","WaitForChildProcessTree":true}')
[IO.File]::WriteAllText("$game/旧入口.ps1", '[IO.File]::WriteAllText((Join-Path $pwd "legacy-result"), ($env:SW_MARKER+"|"+$args[0])); exit 288')
$p=Start-Isolated $v1 @('-NoProfile','-File','旧入口.ps1','日本語 two words');Assert-Exit $p 288
if ([IO.File]::ReadAllText("$game/legacy-result") -cne 'portable|日本語 two words') {throw 'Legacy arguments changed'}
foreach ($mode in @('double-click','--gui')) {
  $words=if ($mode -eq '--gui') {@('--gui')} else {@()}
  $p=Start-Isolated $facade $words; Assert-Exit $p 0
  $deadline=[DateTime]::UtcNow.AddSeconds(30)
  do {
    Start-Sleep -Milliseconds 200
    $manager=Get-Process 'SteamWrapper.Manager' -ErrorAction SilentlyContinue | Where-Object {$_.Path -eq $gui -and [long]$_.MainWindowHandle -ne 0}
  } while (-not $manager -and [DateTime]::UtcNow -lt $deadline)
  if (-not $manager) {throw "Missing $mode GUI"}
  foreach ($name in @('coreclr.dll','Microsoft.UI.Xaml.dll')) {
    $module=$manager.Modules | Where-Object ModuleName -eq $name
    if (-not $module -or -not $module.FileName.StartsWith($package+'\',[StringComparison]::OrdinalIgnoreCase)) {throw "Unexpected dependency $name"}
  }
  Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
  $ready = $false
  do {
    $manager.Refresh()
    if ($manager.HasExited) {throw "Manager exited during initialization: $($manager.ExitCode)"}
    $hwnd = $manager.MainWindowHandle
    if ([long]$hwnd -eq 0) {Start-Sleep -Milliseconds 250;continue}
    $element = [Windows.Automation.AutomationElement]::FromHandle($hwnd)
    $add = $element.FindFirst([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,'AddGame'))
    $ready = $add -and $add.Current.IsEnabled
    if (-not $ready) {Start-Sleep -Milliseconds 250}
  } while (-not $ready -and [DateTime]::UtcNow -lt $deadline)
  if (-not $ready) {throw 'Manager did not become ready'}
  if (-not $manager.CloseMainWindow() -or -not $manager.WaitForExit(20000)) {throw 'Fixture Manager did not close normally'}
}
"PASS ZIP extraction, 2 help modes, v2/Job exit 23, v1 Unicode argument/environment exit 288, no-argument and --gui windows, both bundled runtime modules. Fixture $root"
