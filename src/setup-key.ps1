# Copies this PC's SSH key to the Steam Frame so Framenal can run commands without a password.
# Asks for the headset password once (set on the headset under Settings > Developer > Set User Password).
param([string]$HostName = "frame", [string]$Ssh = "ssh")  # Framenal passes the ssh it uses, so both read the same settings

$Host.UI.RawUI.WindowTitle = "Framenal - copy key to headset"

function Finish($message, $color) {
    Write-Host "`n$message" -ForegroundColor $color
    Write-Host ""
    Read-Host "Press Enter to close this window"
    exit
}

# The host must be a plain name or address, never something ssh could read as an option.
if ($HostName -notmatch '^[A-Za-z0-9_.@:%\[\]][A-Za-z0-9_.@:%\[\]-]*$') {
    Finish "'$HostName' isn't a valid headset name." Red
}

$keyFile = "$env:USERPROFILE\.ssh\framenal_ed25519.pub"
if (-not (Test-Path $keyFile)) {
    Finish "Framenal's SSH key ($keyFile) is missing. Run Setup again: the step before this one makes it." Red
}

# Send only the key type and key data, not the comment (a comment could contain quotes).
$parts = (Get-Content $keyFile -Raw).Trim() -split '\s+'
if ($parts.Count -lt 2 -or $parts[0] -notmatch '^ssh-[a-z0-9-]+$' -or $parts[1] -notmatch '^[A-Za-z0-9+/=]+$') {
    Finish "The SSH key in $keyFile doesn't look right." Red
}
$key = "$($parts[0]) $($parts[1]) framenal"

$remote = @"
set -e
mkdir -p ~/.ssh
touch ~/.ssh/authorized_keys
grep -qF '$($parts[1])' ~/.ssh/authorized_keys || echo '$key' >> ~/.ssh/authorized_keys
chmod go-w ~
chmod 700 ~/.ssh
chmod 600 ~/.ssh/authorized_keys
echo 'Key installed.'
"@ -replace "`r", ""  # this file may be saved with Windows line endings; bash would read \r as part of each name

Write-Host ""
Write-Host "Connecting to the headset ($HostName)." -ForegroundColor Yellow
Write-Host "Type the headset password when asked and press Enter. It won't show as you type."
Write-Host ""
& $Ssh -o StrictHostKeyChecking=accept-new -- $HostName $remote
if ($LASTEXITCODE -eq 0) {
    Finish "Done. This PC can now log in to the headset without a password." Green
} else {
    Finish "That didn't work (exit code $LASTEXITCODE). Check the password and try again." Red
}
