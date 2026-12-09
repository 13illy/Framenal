# Builds Framenal and its installer with the C# compiler that ships with Windows (no downloads needed).
#   build\Framenal.exe        the app
#   dist\FramenalSetup.exe    the installer to share (contains the app)
$ErrorActionPreference = "Stop"
$root  = Split-Path -Parent $MyInvocation.MyCommand.Path
$src   = Join-Path $root "src"
$build = Join-Path $root "build"
$dist  = Join-Path $root "dist"
$csc   = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
New-Item -ItemType Directory -Force -Path $build, $dist | Out-Null

function Compile([string[]]$cscArgs) {
    & $csc /nologo /optimize+ @cscArgs | Where-Object { $_ -notmatch '^(Microsoft|for C#|Copyright|This compiler)|^\s*$' }
    if ($LASTEXITCODE -ne 0) { throw "compile failed" }
}

Write-Host "1/3 icon"
Compile @("/target:exe", "/out:$build\make-icon.exe", "/r:System.Drawing.dll", "$src\make-icon.cs")
& "$build\make-icon.exe" $build
if ($LASTEXITCODE -ne 0) { throw "icon generation failed" }

Write-Host "2/3 app"
Compile @("/target:winexe", "/out:$build\Framenal.exe", "/win32icon:$build\Framenal.ico",
          "/resource:$build\Framenal.ico,Framenal.ico", "/resource:$build\logo.png,logo.png",
          "/r:System.Windows.Forms.dll", "/r:System.Drawing.dll",
          "$src\Ui.cs", "$src\Framenal.cs", "$src\SetupWizard.cs", "$src\Smarts.cs")
Copy-Item "$src\setup-key.ps1" "$build\setup-key.ps1" -Force

Write-Host "3/3 installer"
Compile @("/target:winexe", "/out:$dist\FramenalSetup.exe", "/win32icon:$build\Framenal.ico",
          "/resource:$build\Framenal.exe,Framenal.exe", "/resource:$src\setup-key.ps1,setup-key.ps1",
          "/resource:$build\Framenal.ico,Framenal.ico", "/resource:$build\logo.png,logo.png",
          "/r:System.Windows.Forms.dll", "/r:System.Drawing.dll",
          "$src\Ui.cs", "$root\installer\Installer.cs")

$size = [math]::Round((Get-Item "$dist\FramenalSetup.exe").Length / 1KB)
Write-Host "Done: dist\FramenalSetup.exe ($size KB)"
