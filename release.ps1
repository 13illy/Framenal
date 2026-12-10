# Builds Framenal and makes a GitHub Release for it on the public repo (13illy/Framenal).
#
#   1. Put the new version in VERSION (like 1.1.0) and add a "## 1.1.0" section to CHANGELOG.md.
#   2. Commit, then run:  .\release.ps1            (makes a DRAFT release to check over)
#                    or:  .\release.ps1 -Publish   (publishes straight away)
#
# Installed copies of Framenal only see a release once it's published (drafts are invisible to the
# update check), so a draft is the place to attach the Linux tarballs before going live.
# Needs the GitHub CLI (gh), signed in with access to the public repo.
param([switch]$Publish)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$publicRepo = "13illy/Framenal"
Set-Location $root

$version = (Get-Content "VERSION" -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "VERSION must look like 1.2.0 (got '$version')" }
$tag = "v$version"

# Release notes: the CHANGELOG.md section for this version.
$changelog = Get-Content "CHANGELOG.md" -Raw
$m = [regex]::Match($changelog, "(?ms)^##\s+\[?$([regex]::Escape($version))\]?[^\r\n]*\r?\n(.*?)(?=^##\s|\z)")
if (-not $m.Success -or -not $m.Groups[1].Value.Trim()) { throw "CHANGELOG.md has no notes under '## $version'." }
$notes = $m.Groups[1].Value.Trim()

if (git status --porcelain) { throw "Commit or stash your changes first, so the release matches a commit." }
gh release view $tag -R $publicRepo *> $null
if ($LASTEXITCODE -eq 0) { throw "$publicRepo already has a release $tag. Bump VERSION first." }

& "$root\build.ps1"
if ($LASTEXITCODE) { throw "build failed" }
$setup = Join-Path $root "dist\FramenalSetup.exe"
$zip = Join-Path $root "dist\Framenal-$version.zip"

# Linux builds (need the .NET SDK; skipped with a warning without it).
$linuxAssets = @()
if (Get-Command dotnet -ErrorAction SilentlyContinue) {
    & "$root\build-linux.ps1"
    foreach ($arch in "x86_64", "aarch64") {
        $linuxAssets += Join-Path $root "dist\framenal-linux-$arch.tar.gz"
        $linuxAssets += Join-Path $root "dist\framenal-linux-$arch.tar.gz.sha256"
    }
    $linuxAssets += Join-Path $root "dist\install.sh"
} else {
    Write-Warning "The .NET SDK isn't installed, so this release has no Linux builds."
}

# Tag the source so each release maps back to the code it came from.
if (-not (git tag -l $tag)) { git tag -a $tag -m "Framenal $version" }
git push origin $tag

$notesFile = Join-Path ([IO.Path]::GetTempPath()) "framenal-notes-$version.md"
Set-Content -Path $notesFile -Value $notes -Encoding UTF8
$ghArgs = @("release", "create", $tag, $setup, $zip) + $linuxAssets + @("-R", $publicRepo, "--title", "Framenal $version", "--notes-file", $notesFile)
if (-not $Publish) { $ghArgs += "--draft" }
gh @ghArgs
if ($LASTEXITCODE) { throw "gh release create failed" }
Remove-Item $notesFile -ErrorAction SilentlyContinue

if ($Publish) { Write-Host "Published $tag. Installed copies will offer it next time they open." }
else { Write-Host "Draft $tag created. Check it on GitHub, attach any Linux builds, then publish it there (or: gh release edit $tag -R $publicRepo --draft=false)." }
