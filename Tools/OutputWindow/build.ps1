# Builds the OBS output window outside the repository.
# Usage: build.ps1 [-Unity <Unity.exe>] [-Install <host project>]
param(
    [string]$Unity = "",
    [string]$Install = ""
)
$ErrorActionPreference = "Stop"
if (!$Unity) {
    # The usual folder of Unity Hub, or the one chosen in its settings.
    $folders = @("$env:ProgramFiles\Unity\Hub\Editor", "D:\Unity\Hub\Editor")
    $chosen = "$env:APPDATA\UnityHub\secondaryInstallPath.json"
    if (Test-Path $chosen) { $folder = Get-Content $chosen -Raw | ConvertFrom-Json; if ($folder) { $folders = @($folder) + $folders } }
    $Unity = $folders | ForEach-Object { "$_\2022.3.62f3\Editor\Unity.exe" } | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (!$Unity) { throw "Unity 2022.3.62f3 not found. Pass its path with -Unity." }
}
if (!(Test-Path -LiteralPath $Unity -PathType Leaf)) { throw "Unity not found: $Unity" }
if ($Install) {
    # Only a Unity project, named without wildcards.
    if (!(Test-Path -LiteralPath "$Install\ProjectSettings\ProjectVersion.txt") -or !(Test-Path -LiteralPath "$Install\Assets")) {
        throw "Not a Unity project: $Install"
    }
    $Install = (Resolve-Path -LiteralPath $Install).Path
}
# Puts a finished folder in place of an old one. The old one stays until the new one is complete.
# Move-Item would move a folder in use file by file and leave it in two halves.
function Switch-Folder($new, $target) {
    $old = "$target.old"
    if (Test-Path -LiteralPath $old) {
        if (!(Test-Path -LiteralPath $target)) { [IO.Directory]::Move($old, $target) }
        else { Remove-Item -LiteralPath $old -Recurse -Force }
    }
    if (Test-Path -LiteralPath $target) {
        if ((Get-Item -LiteralPath $target -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "A link, not a folder: $target" }
        [IO.Directory]::Move($target, $old)
    }
    try { [IO.Directory]::Move($new, $target) }
    catch { if (Test-Path -LiteralPath $old) { [IO.Directory]::Move($old, $target) }; throw }
    if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Recurse -Force }
}
$repo = (Resolve-Path "$PSScriptRoot\..\..").Path
$work = Join-Path (Split-Path $repo) "Builds\OutputWindow"
$project = "$work\Project"
New-Item -ItemType Directory -Force "$project\ProjectSettings" | Out-Null
foreach ($folder in "Assets", "Packages") { Copy-Item "$PSScriptRoot\$folder" $project -Recurse -Force }
Copy-Item "$repo\Packages\Studio\Runtime\Unity\OutputView.cs" "$project\Assets" -Force
Set-Content "$project\ProjectSettings\ProjectVersion.txt" "m_EditorVersion: 2022.3.62f3" -Encoding ascii
# Built into an empty folder, because files of an earlier build would be handed out as well.
$fresh = "$work\Player.new"
if (Test-Path -LiteralPath $fresh) { Remove-Item -LiteralPath $fresh -Recurse -Force }
$env:STUDIO_EXE = "$fresh\KonekebaOutput.exe"
$run = Start-Process $Unity -PassThru -ArgumentList "-batchmode -force-d3d11 -quit -projectPath `"$project`" -executeMethod OutputBuild.Run -logFile `"$work\build.log`""
$null = $run.Handle
$run.WaitForExit()
if ($run.ExitCode -ne 0) { throw "Build failed. See $work\build.log" }
if (!(Test-Path -LiteralPath $env:STUDIO_EXE) -or !(Test-Path -LiteralPath "$fresh\KonekebaOutput_Data")) { throw "Incomplete build. See $work\build.log" }
Switch-Folder $fresh "$work\Player"
if ($Install) {
    $target = "$Install\UserSettings\StudioOutput"
    if (Test-Path -LiteralPath "$target.new") { Remove-Item -LiteralPath "$target.new" -Recurse -Force }
    New-Item -ItemType Directory -Force "$Install\UserSettings" | Out-Null
    Copy-Item -LiteralPath "$work\Player" "$target.new" -Recurse -Force
    Switch-Folder "$target.new" $target
}
"Built $work\Player\KonekebaOutput.exe"
