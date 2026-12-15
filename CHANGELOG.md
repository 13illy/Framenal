# Changelog

Each release's notes come from its section here (release.ps1 copies them onto the GitHub Release,
and Framenal shows them in its update prompt). The version number lives in VERSION.

## Unreleased

- Android: the main screen is now the shell, with the key bar (Esc, Tab, Ctrl, Stop, Enter, wheel). Quick commands slide in from a Commands tab on the right and run in the shell. Clear, Run and the separate Shell screen are gone.
- Android: settings (the cog): show passwords, show secrets and show IP addresses (off hides them in the typing box), a history counter on the wheel, haptics for the wheel and keys.
- Android: the shell stays open while you're in another app, and reconnects by itself when the headset wakes up.
- Android: the phone keyboard no longer shows your password in its suggestions.
- Android: the screen no longer starts pushed up as if the keyboard were open.

- Android 0.1.1: the app now fits between the phone's status bar and navigation bar, and the typing box stays above the keyboard, on any phone and keyboard.

- Android preview: Framenal for phones. Setup wizard, pairing with the headset password once, quick commands in a swipe-in drawer, typed commands with Stop, and a real terminal with a key bar and an up/down scroll wheel. See android/README.md.

- Add and Edit list now work inside Framenal: Add asks for a name and the command (with options for its own window and "ask first"), and Edit list opens the whole list in a window of its own. No more Notepad and Reload.
- New Copy button next to Clear: copies the output you've selected, or all of it.
- Framenal speaks Spanish, French, German, Portuguese, Russian, Chinese (Simplified), Japanese, Korean and Arabic. It follows your system language; the Language link under the quick commands changes it. Arabic lays the window out right to left. These are machine translations, so corrections from native speakers are very welcome (see lang/README.md).
- More than one Steam Frame: every headset you connect to is remembered. The new ▾ next to HOST lists them; pick one to switch to it, add another, or forget one.
- Setup's search finds every Frame on your network (a second one answers as frame-2), and lets you pick which to set up.
- New Hide button: shows IP addresses and/or secrets (passwords, tokens, keys) in the output as blocks, handy for screen recording. Copy still gives the real text.
- Setup: a greyed-out NEXT (or any main button you can't press yet) is now a plain outline, so it reads as "not yet" instead of a dim amber button.
- Setup: the Developer Mode check box is amber, matching the rest of the wizard (Windows).
- Setup: lists in the wizard share one style, and long lines wrap in line with the text.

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
