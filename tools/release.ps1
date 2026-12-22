# Publishes a new Optimizer release so running copies can auto-update.
#   powershell -ExecutionPolicy Bypass -File .\tools\release.ps1 -Version 1.4.0 [-Notes "What's new"]
# Steps: bump src\AssemblyInfo.cs -> build Optimizer.exe -> write Optimizer.exe.sha256 ->
#        git commit + tag v<version> + push -> gh release create with both assets.
# Needs: gh CLI logged in (gh auth status), git, and a push to origin main.
# -Exe <path> publishes an already-built Optimizer.exe (e.g. when the one in the repo folder is
# locked by a running instance: build.ps1 -OutFile <path> first).
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Notes = "",
    [string]$Exe = "",
    [switch]$NoPush,
    [switch]$NoBuild
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.4.0 (got '$Version')" }
$tag = "v$Version"
$repo = "g33k-dev-yt/Optimizer"

# 1. bump the assembly version
$info = Join-Path $root "src\AssemblyInfo.cs"
$t = [IO.File]::ReadAllText($info)
$t = [Regex]::Replace($t, 'AssemblyVersion\("[^"]+"\)', 'AssemblyVersion("' + $Version + '.0")')
$t = [Regex]::Replace($t, 'AssemblyFileVersion\("[^"]+"\)', 'AssemblyFileVersion("' + $Version + '.0")')
$t = [Regex]::Replace($t, 'AssemblyInformationalVersion\("[^"]+"\)', 'AssemblyInformationalVersion("' + $Version + '")')
[IO.File]::WriteAllText($info, $t, (New-Object Text.UTF8Encoding $false))
Write-Host "AssemblyInfo -> $Version"

# 2. build (optimizer-build.rsp is shared, so this script never runs concurrently with another build)
if ($Exe -ne "") {
    $exe = (Resolve-Path $Exe).Path
} else {
    if (-not $NoBuild) {
        & (Join-Path $root "build.ps1")
        if ($LASTEXITCODE -ne 0 -and $null -ne $LASTEXITCODE) { throw "build failed" }
    }
    $exe = Join-Path $root "Optimizer.exe"
}
if (-not (Test-Path $exe)) { throw "Missing $exe" }
$vi = (Get-Item $exe).VersionInfo
if ($vi.FileVersion -notlike "$Version.*") { throw "$exe reports $($vi.FileVersion), expected $Version" }
Write-Host "Using $exe ($($vi.FileVersion), $([math]::Round((Get-Item $exe).Length / 1KB)) KB)"

# 3. checksum asset (format: "<sha256>  Optimizer.exe")
$sha = Join-Path $root "Optimizer.exe.sha256"
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower()
[IO.File]::WriteAllText($sha, "$hash  Optimizer.exe`n", [Text.Encoding]::ASCII)
Write-Host "sha256 $hash"

# keep the copy in the repo folder current when possible (it may be locked by a running Optimizer)
$repoExe = Join-Path $root "Optimizer.exe"
if ((Get-Item $exe).FullName -ne $repoExe) {
    try { Copy-Item $exe $repoExe -Force -ErrorAction Stop; Write-Host "Updated $repoExe" }
    catch { Write-Host "note: $repoExe is in use by a running Optimizer - left unchanged" }
}

if ($NoPush) { Write-Host "-NoPush: skipping git/gh"; exit 0 }

# 4. commit, tag, push
# git and gh write progress/warnings to stderr, which Windows PowerShell turns into terminating errors
# when $ErrorActionPreference is Stop - so from here on check $LASTEXITCODE explicitly instead.
$ErrorActionPreference = "Continue"
if (-not (git config --get user.name)) { git config user.name "g33k-dev-yt" }
if (-not (git config --get user.email)) { git config user.email "g33k-dev-yt@users.noreply.github.com" }
if (git status --porcelain | Select-Object -First 1) {
    git add -A
    git commit -q -m "Optimizer $Version"
    if ($LASTEXITCODE -ne 0) { throw "git commit failed" }
}
if (-not (git tag -l $tag)) {
    git tag -a $tag -m "Optimizer $Version"
    if ($LASTEXITCODE -ne 0) { throw "git tag failed" }
}
git push origin main 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) { throw "git push main failed" }
git push origin $tag 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) { throw "git push tag failed" }

# 5. GitHub release with the two assets the updater looks for
if (-not $Notes) { $Notes = "Optimizer $Version.`n`nBuilt from source at tag $tag. Running copies update automatically." }
$notesFile = Join-Path $env:TEMP "optimizer-release-notes.txt"
[IO.File]::WriteAllText($notesFile, $Notes.Replace("\n", "`n"), (New-Object Text.UTF8Encoding $false))
& gh release create $tag $exe $sha --repo $repo --title "Optimizer $Version" --notes-file $notesFile
if ($LASTEXITCODE -ne 0) { throw "gh release create failed" }
Remove-Item $notesFile -ErrorAction SilentlyContinue
Write-Host "Published $tag -> https://github.com/$repo/releases/tag/$tag"
