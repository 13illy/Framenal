# Framenal

Send commands to a Steam Frame's Linux terminal from Windows, over SSH.

**[Website](https://13illy.github.io/Framenal/)** · **[Download the latest version](https://github.com/13illy/Framenal/releases/latest)**

- **Setup wizard** on first launch: Developer Mode, finding the headset, SSH key and the `frame` shortcut, password-free login.
- **Quick commands** (battery, temperatures, disk, processes, logs, reboot…), editable in `commands.txt`.
- Commands that need a real terminal (`sudo`, `top`, installers that ask questions) open in their own window automatically. Ctrl+Enter forces a window, Ctrl+Shift+Enter forces the output pane.
- Notifies you when a long command finishes while you're in another window, and reconnects by itself when the headset wakes up.

> **Fair warning:** Framenal is horrendously vibe coded by 13illy. It doesn't take itself too seriously, and neither should you. It works, mostly. If it breaks, you get to keep both pieces.

Framenal is an independent tool. It isn't made by, endorsed by, or affiliated with Valve.

## Install

Download `FramenalSetup.exe` from the [latest release](https://github.com/13illy/Framenal/releases/latest) and run it. It installs for your Windows account only (no admin rights) into
`%LOCALAPPDATA%\Programs\Framenal`, adds a Start menu shortcut, and appears in
**Settings › Apps › Installed apps**, where you can uninstall it.

Windows may show a SmartScreen warning ("Windows protected your PC") because the installer isn't code-signed.
Choose **More info › Run anyway** if you trust where you got it.

Requirements: Windows 10 or 11 with the built-in **OpenSSH Client** (installed by default on current Windows; otherwise
Settings › System › Optional features › Add a feature › OpenSSH Client) and .NET Framework 4.x (built into Windows).

## Updates

Framenal checks for a newer release each time it opens. When one is out it shows what's new and offers
**Update now**, which downloads the new installer, checks it against the release's SHA-256, and runs it.
Updating keeps your settings and quick commands. **Later** asks again next time; **Skip this version**
stays quiet until the version after. The version number under the quick commands checks by hand.
To turn the automatic check off, add a line `updates=off` to `settings.txt` in the install folder.

## What it changes on your PC

- Creates an SSH key (`%USERPROFILE%\.ssh\id_ed25519`) if you don't already have one.
- Adds a marked `Host frame` block to `%USERPROFILE%\.ssh\config`. The original file is backed up once to `config.bak-framenal`.
- On the headset, adds this PC's public key to `~/.ssh/authorized_keys` (you type the headset password once for that).
- The `frame` shortcut accepts the headset's host key the first time it connects (`StrictHostKeyChecking accept-new`).
  If you reset the headset, remove its old line from `%USERPROFILE%\.ssh\known_hosts`.

Uninstalling removes the app, its shortcuts and its settings, and keeps your SSH key and SSH settings.

## Build

```powershell
.\build.ps1
```

Uses the C# compiler that ships with Windows (`csc.exe` from .NET Framework 4, C# 5). Output:

- `build\Framenal.exe` – the app
- `dist\FramenalSetup.exe` – the installer to share
- `dist\Framenal-<version>.zip` – the installer with this README and the license

## Versions and releases

The version lives in one place: the `VERSION` file. `build.ps1` bakes it into the app and the installer.
To release:

1. Set the new number in `VERSION` and rename `## Unreleased` in `CHANGELOG.md` to it.
2. Commit, then run `.\release.ps1`. It builds, tags the commit `v<version>`, and makes a **draft**
   GitHub Release on the public repo with the installer, the zip and the changelog notes.
3. Check the draft on GitHub and publish it (or run `.\release.ps1 -Publish` to skip the draft).

Installed copies only see published releases, and they compare the release tag with their own version.

## Source layout

| Path | What it is |
|---|---|
| `src\Framenal.cs` | Main window, running commands over SSH |
| `src\SetupWizard.cs` | First-run setup wizard |
| `src\Smarts.cs` | Terminal detection, notifications, auto-reconnect |
| `src\Ui.cs` | Colours, fonts and buttons shared with the installer |
| `src\Updater.cs` | Update check and download (no UI, shared with the Linux build) |
| `src\UpdatePrompt.cs` | The update prompt and the version link |
| `src\make-icon.cs` | Draws the icon (`Framenal.ico`, `logo.png`) |
| `src\setup-key.ps1` | Copies the SSH key to the headset (asks for the password once) |
| `installer\Installer.cs` | Installer and uninstaller |
| `headset\install-tailscale-frame.sh` | Optional: installs Tailscale on the headset for remote access |
| `docs\` | The project website (GitHub Pages) |

## License

Copyright (c) 2026 13illy.

Framenal is licensed under the [PolyForm Noncommercial License 1.0.0](https://polyformproject.org/licenses/noncommercial/1.0.0) (full text in [LICENSE](LICENSE)).
In short:

- You can use, modify and share it for any **non-commercial** purpose: personal use, hobby projects, study, research, and use by charities, schools and similar organizations.
- You **can't** use it, or anything made from it, commercially (for example selling it or using it in a paid product or service).
- If you share it or something based on it, keep the credit: pass on the license (or its link) and this line:

  `Required Notice: Copyright (c) 2026 13illy (Framenal)`

The summary above is for convenience; the [LICENSE](LICENSE) text is what applies.
