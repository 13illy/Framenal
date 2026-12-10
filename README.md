<p align="center"><img src="logo-256.png" width="96" alt="Framenal logo"></p>

<h1 align="center">Framenal</h1>

Send commands to a Steam Frame's Linux terminal from Windows, over SSH.

**[Website](https://13illy.github.io/Framenal/)** · **[Download the latest version](https://github.com/13illy/Framenal/releases/latest)**

![The Framenal window: quick commands on the right, command output on the left](screenshot.png)

- **Setup wizard** on first launch: Developer Mode, connecting to the headset, SSH key and the `frame` shortcut, password-free login.
- **Quick commands** (battery, temperatures, disk, processes, logs, reboot…), editable in `commands.txt`.
- Commands that need a real terminal (`sudo`, `top`, installers that ask questions) open in their own window automatically.
- Notifies you when a long command finishes while you're in another window, and reconnects by itself when the headset wakes up.

> **Fair warning:** Framenal is horrendously vibe coded by 13illy. It doesn't take itself too seriously, and neither should you. It works, mostly. If it breaks, you get to keep both pieces.

Framenal is an independent tool. It isn't made by, endorsed by, or affiliated with Valve.

## Install

Download `FramenalSetup.exe` from the [latest release](https://github.com/13illy/Framenal/releases/latest) and run it.
It installs for your Windows account only (no admin rights) into `%LOCALAPPDATA%\Programs\Framenal`, adds a Start menu
shortcut, and appears in **Settings › Apps › Installed apps**, where you can uninstall it.

Windows may show a SmartScreen warning ("Windows protected your PC") because the installer isn't code-signed.
Choose **More info › Run anyway** if you downloaded it from this page.

Requirements: Windows 10 or 11 with the built-in **OpenSSH Client** (installed by default on current Windows; otherwise
Settings › System › Optional features › Add a feature › OpenSSH Client) and .NET Framework 4.x (built into Windows).

## What it changes on your PC

- Creates its own SSH key (`%USERPROFILE%\.ssh\framenal_ed25519`). Your other SSH keys are never used or sent to the headset.
- Adds a marked `Host frame` block to `%USERPROFILE%\.ssh\config`. The original file is backed up once to `config.bak-framenal`.
- On the headset, adds this PC's public key to `~/.ssh/authorized_keys` (you type the headset password once for that).

Uninstalling removes the app, its shortcuts and its settings, and keeps Framenal's SSH key and your SSH settings.

## About this repository

This repository holds the website and the installer downloads. Framenal's source code isn't public yet.

**Why not?** Fair question: a closed tool that touches your SSH keys should make you a bit suspicious. 13illy intends to
open source Framenal once they've checked it does everything it should and nothing it shouldn't. Until then, treat it
with healthy suspicion, and check back later.

## License

Copyright (c) 2026 13illy.

Framenal is licensed under the [PolyForm Noncommercial License 1.0.0](https://polyformproject.org/licenses/noncommercial/1.0.0) (full text in [LICENSE](LICENSE)).
You can use and share it for any **non-commercial** purpose. You **can't** use it commercially.
If you share it, pass on the license and this line:

`Required Notice: Copyright (c) 2026 13illy (Framenal)`
