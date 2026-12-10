# Builds Framenal for Linux on this Windows PC (no Linux machine needed) and packs it for release:
#   dist\framenal-linux-x86_64.tar.gz   (+ .sha256)
#   dist\framenal-linux-aarch64.tar.gz  (+ .sha256)
#   dist\install.sh                     the per-user installer (a copy of install.sh, which curl | bash fetches from main)
# Needs the .NET SDK 10 or newer (winget install Microsoft.DotNet.SDK.10). The version comes from VERSION.
# The Windows build (build.ps1) doesn't need any of this.
$ErrorActionPreference = "Stop"
$root  = Split-Path -Parent $MyInvocation.MyCommand.Path
$linux = Join-Path $root "linux"
$dist  = Join-Path $root "dist"
$pub   = Join-Path $root "build\linux\publish"
New-Item -ItemType Directory -Force -Path $dist, $pub | Out-Null

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw "The .NET SDK isn't installed: winget install Microsoft.DotNet.SDK.10" }
$version = (Get-Content (Join-Path $root "VERSION") -Raw).Trim()
# Don't send build statistics from this PC (Avalonia's build tasks and the .NET SDK both do by default).
$env:AVALONIA_TELEMETRY_OPTOUT = "1"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
Write-Host "Framenal $version for Linux"

# Unix line endings, whatever git did on checkout. It also goes in each tarball, so updates from the app run it.
$sh = (Get-Content "$root\install.sh" -Raw) -replace "`r`n", "`n"
[IO.File]::WriteAllText((Join-Path $dist "install.sh"), $sh, (New-Object Text.UTF8Encoding $false))

$targets = @(@{ Rid = "linux-x64"; Arch = "x86_64" }, @{ Rid = "linux-arm64"; Arch = "aarch64" })
foreach ($t in $targets) {
    Write-Host "publish $($t.Rid)"
    $out = Join-Path $pub $t.Rid
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    dotnet publish "$linux\Framenal.Linux.csproj" -c Release -r $t.Rid -o $out --nologo -v quiet -p:TreatWarningsAsErrors=false | Where-Object { $_ -match 'error' }
    if ($LASTEXITCODE -ne 0) { throw "publish $($t.Rid) failed" }

    Write-Host "pack $($t.Arch)"
    $tar = Join-Path $dist "framenal-linux-$($t.Arch).tar.gz"
    dotnet run --file "$linux\tools\pack.cs" -- $out $tar "$linux\assets\framenal.png" "$root\LICENSE" "$dist\install.sh"
    if ($LASTEXITCODE -ne 0) { throw "pack $($t.Arch) failed" }
}
Write-Host "Done: dist\framenal-linux-x86_64.tar.gz, dist\framenal-linux-aarch64.tar.gz, dist\install.sh"
