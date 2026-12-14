param(
    [switch]$SelfContained
)

$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent $PSScriptRoot
$PublishDir = Join-Path $RepoRoot 'publish'
$ExePath = Join-Path $PublishDir 'PrismMonitor.App.exe'
$ShortcutPath = 'D:\learningtools\PrismMonitor.lnk'
$CrashLog = Join-Path $env:LOCALAPPDATA 'PrismMonitor\crash.log'
$NuGetSource = Join-Path $env:USERPROFILE '.nuget\packages'

$DotnetExe = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (!(Test-Path $DotnetExe)) {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { $DotnetExe = $cmd.Source }
    else { throw 'Cannot find dotnet SDK.' }
}

if (!$SelfContained) {
    $sysDesk = Join-Path ${env:ProgramFiles} 'dotnet\shared\Microsoft.WindowsDesktop.App'
    $usrRoot = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
    $usrDesk = Join-Path $usrRoot 'shared\Microsoft.WindowsDesktop.App'

    $hasSys8 = (Test-Path $sysDesk) -and @(Get-ChildItem $sysDesk -Directory -Filter '8.*' -ErrorAction SilentlyContinue).Count -gt 0
    $hasUsr8 = (Test-Path $usrDesk) -and @(Get-ChildItem $usrDesk -Directory -Filter '8.*' -ErrorAction SilentlyContinue).Count -gt 0

    if (!$hasSys8 -and $hasUsr8) {
        $curUserRoot = [Environment]::GetEnvironmentVariable('DOTNET_ROOT', 'User')
        if ($curUserRoot -ne $usrRoot) {
            [Environment]::SetEnvironmentVariable('DOTNET_ROOT', $usrRoot, 'User')
            Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class NativeEnvBroadcast {
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, UIntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);
}
'@
            $r = [UIntPtr]::Zero
            [void][NativeEnvBroadcast]::SendMessageTimeout([IntPtr]0xffff, 0x001A, [UIntPtr]::Zero, 'Environment', 2, 2000, [ref]$r)
        }
        $env:DOTNET_ROOT = $usrRoot
    } elseif (!$hasSys8 -and !$hasUsr8) {
        Write-Warning 'No .NET 8 Desktop Runtime found; falling back to -SelfContained.'
        $SelfContained = $true
    }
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

Write-Host '[3/5] Restoring & running unit tests...'
Push-Location $RepoRoot
try {
    & $DotnetExe restore 'PrismMonitor.sln' -r win-x64 --source $NuGetSource | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed with exit code $LASTEXITCODE" }

    & $DotnetExe test PrismMonitor.sln -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw "dotnet test failed with exit code $LASTEXITCODE" }

    if ($SelfContained) {
        Write-Host '[4/5] Publishing portable self-contained win-x64 build...'
        & $DotnetExe publish 'src\PrismMonitor.App\PrismMonitor.App.csproj' -c Release -r win-x64 --self-contained true -o $PublishDir --no-restore
    } else {
        Write-Host '[4/5] Publishing ultra-light framework-dependent (< 1 MB) single-file win-x64 build...'
        & $DotnetExe publish 'src\PrismMonitor.App\PrismMonitor.App.csproj' -c Release -r win-x64 --self-contained false -p:IncludeNativeLibrariesForSelfExtract=false -p:IncludeAllContentForSelfExtract=false -o $PublishDir --no-restore
    }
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
$exeMB = [Math]::Round((Get-Item $ExePath).Length / 1MB, 2)
[PSCustomObject]@{
    Pid = $newProc.Id
    FileVersion = $vi.FileVersion
    ExeSizeMB = $exeMB
    Responding = $newProc.Responding
    WorkingSetMB = [Math]::Round($newProc.WorkingSet64 / 1MB, 1)
    PrivateMB = [Math]::Round($newProc.PrivateMemorySize64 / 1MB, 1)
    CrashLogExists = (Test-Path $CrashLog)
} | Format-List
