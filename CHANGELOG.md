# Changelog

Each release's notes come from its section here (release.ps1 copies them onto the GitHub Release,
and Framenal shows them in its update prompt). The version number lives in VERSION.

## 1.3.3

- Linux: Setup's "Copy key to headset" works. Like Windows in 1.3.2, the script it ran had Windows line endings, so it couldn't run.
- If the headset's SSH key changes (it was reset, or a second Frame took over its name), Framenal says so instead of "can't connect", and running Setup again trusts the new key.
- Windows: the key window also opens on PCs where Group Policy blocks PowerShell scripts, and it uses the same ssh as the rest of Framenal.
- Windows: Setup finds OpenSSH installed outside Windows' own folder (its own installer, winget).
- Setup recreates a missing .pub file for Framenal's key itself, instead of giving a command to type.
- When login fails, Setup shows ssh's actual reason (like a key file other users can read), not only "Permission denied".
- Setup and switching headsets no longer add a blank line to .ssh/config each time.

## 1.3.2

- Windows: Setup's "Copy key to headset" now really installs the key. Before, the key never reached the headset but the window still said "Done". Any step that fails is now reported.

## 1.3.1

- New Settings button (top right), like the Android app's settings: your headsets, privacy, updates and language in one place. Changes save straight away.
- Headsets in Settings: switch to one with Use, type a new name to rename it, Forget any of them (not only the current one), or add another. A name you give stays when it reconnects.
- Hide IP addresses, Hide secrets and "check for updates when Framenal opens" are square on/off switches in Settings. The Hide button next to Clear is gone: its two options live in Settings now.
- Language moved from the link under the quick commands into Settings.
- The Copy button is gone. Select output and press Ctrl+C (or right-click > Copy on Linux): it still copies the real text where IPs or secrets show as blocks.

## 1.3.0

- More than one Steam Frame: every headset you connect to is remembered. The new ▾ next to HOST lists them; pick one to switch to it, add another, or forget one.
- Setup's search finds every Frame on your network (a second one answers as frame-2), and lets you pick which to set up.
- Framenal speaks Spanish, French, German, Portuguese, Russian, Chinese (Simplified), Japanese, Korean and Arabic. It follows your system language; the Language link under the quick commands changes it. Arabic lays the window out right to left. These are machine translations, so corrections from native speakers are very welcome (see lang/README.md).
- Add and Edit list now work inside Framenal: Add asks for a name and the command (with options for its own window and "ask first"), and Edit list opens the whole list in a window of its own. No more Notepad and Reload.
- New Copy button next to Clear: copies the output you've selected, or all of it.
- New Hide button: shows IP addresses and/or secrets (passwords, tokens, keys) in the output as blocks, handy for screen recording. Copy still gives the real text.
- Setup looks tidier: a greyed-out NEXT is a plain outline instead of a dim amber button, the Developer Mode check box is amber (Windows), and lists share one style with long lines wrapping neatly.
- Linux: buttons work with a touchscreen (a tap used to need the pointer to hover first).

## 1.2.0

- Framenal is now open source under the MIT License. The source is now in this repository, next to the website and the releases.
- The README explains everything Framenal sends over the network (your headset and GitHub's update check, nothing else).
- Buttons work from the keyboard (Tab to reach them, Space or Enter to press) and screen readers announce them as buttons.
- Stop now says the command may still be running on the headset, instead of claiming it stopped.
- Windows: very long output no longer freezes the window; the oldest output is trimmed.
- Linux: updates now run install.sh, so the app menu entry and icon refresh too.
- Linux: fixed a crash the very first time Framenal opens on a computer with no font cache yet (seen on SteamOS).
- Internal cleanup: about 100 fewer lines, no change in behaviour.

## 1.1.1

- Updating no longer leaves the old icon on the taskbar and Start menu.
- Updates are only installed when the release has a checksum to check them against.
- Setup now makes Framenal its own SSH key (framenal_ed25519) instead of using your main one, and only that key is
  offered to the headset. If you set Framenal up before, it keeps working; running setup again switches to the new key.
- The Linux install command can't run half a script if the download is cut off.

## 1.1.0

- Framenal for Linux (x86_64 and aarch64), installed per user with one command:
  `curl -fsSL https://raw.githubusercontent.com/13illy/Framenal/main/install.sh | bash`
- Framenal now tells you when a new version is out, shows what's new, and can download and run the
  update for you. Click the version under the quick commands to check by hand.
- Each download is checked against the release's SHA-256 before it runs.
- New app icon.

## 1.0.0

- First public release.
