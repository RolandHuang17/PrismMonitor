$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent $PSScriptRoot
$PublishDir = Join-Path $RepoRoot 'publish'
$ExePath = Join-Path $PublishDir 'PrismMonitor.App.exe'
$ShortcutPath = 'D:\learningtools\PrismMonitor.lnk'
$CrashLog = Join-Path $env:LOCALAPPDATA 'PrismMonitor\crash.log'

$DotnetExe = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (!(Test-Path $DotnetExe)) {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { $DotnetExe = $cmd.Source }
    else { throw 'Cannot find dotnet SDK.' }
}

Write-Host '[1/5] Stopping any running PrismMonitor instance...'
$running = Get-Process PrismMonitor.App -ErrorAction SilentlyContinue
if ($running) {
    if (Test-Path $ExePath) {
        try {
            & $ExePath --quit 2>$null
        } catch {}
    }

    $deadline = (Get-Date).AddSeconds(4)
    while ((Get-Process PrismMonitor.App -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 200
    }

    $stillRunning = Get-Process PrismMonitor.App -ErrorAction SilentlyContinue
    if ($stillRunning) {
        $stillRunning | Stop-Process -Force -ErrorAction Stop
        Start-Sleep -Milliseconds 400
    }
}

Write-Host '[2/5] Removing old published files...'
if (Test-Path $PublishDir) {
    Remove-Item $PublishDir -Recurse -Force
}
Get-ChildItem $RepoRoot -Directory -Filter 'publish_*' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
Get-ChildItem $RepoRoot -File -Filter 'apply-*.cmd' -ErrorAction SilentlyContinue | Remove-Item -Force
if (Test-Path $CrashLog) {
    Remove-Item $CrashLog -Force -ErrorAction SilentlyContinue
}

Write-Host '[3/5] Running unit tests...'
Push-Location $RepoRoot
try {
    & $DotnetExe test PrismMonitor.sln -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw "dotnet test failed with exit code $LASTEXITCODE" }

    Write-Host '[4/5] Publishing fresh self-contained win-x64 build...'
    & $DotnetExe publish 'src\PrismMonitor.App\PrismMonitor.App.csproj' -c Release -r win-x64 --self-contained true -o $PublishDir --no-restore
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }
} finally {
    Pop-Location
}

if (!(Test-Path $ExePath)) {
    throw "Published binary missing: $ExePath"
}

Write-Host '[4.5/5] Stripping extra symbols and cleaning redundant bin/ folders...'
Get-ChildItem $PublishDir -Recurse -Include *.pdb,*.xml,createdump.exe -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
Get-ChildItem (Join-Path $RepoRoot 'src'), (Join-Path $RepoRoot 'tests') -Recurse -Directory -Filter 'bin' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue

Write-Host '[5/5] Refreshing shortcut and launching new version...'
$sh = New-Object -ComObject WScript.Shell
$lnk = $sh.CreateShortcut($ShortcutPath)
$lnk.TargetPath = $ExePath
$lnk.WorkingDirectory = $PublishDir
$lnk.Description = 'PrismMonitor - 轻量化高颜值系统与代理分流监控'
$lnk.Save()

Start-Process explorer.exe -ArgumentList $ShortcutPath
Start-Sleep -Seconds 6

$newProc = Get-Process PrismMonitor.App -ErrorAction SilentlyContinue | Select-Object -First 1
if (!$newProc) {
    throw 'PrismMonitor.App failed to start after deploy!'
}

$vi = (Get-Item $ExePath).VersionInfo
[PSCustomObject]@{
    Pid = $newProc.Id
    FileVersion = $vi.FileVersion
    Responding = $newProc.Responding
    WorkingSetMB = [Math]::Round($newProc.WorkingSet64 / 1MB, 1)
    PrivateMB = [Math]::Round($newProc.PrivateMemorySize64 / 1MB, 1)
    CrashLogExists = (Test-Path $CrashLog)
} | Format-List
