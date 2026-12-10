# Changelog

Each release's notes come from its section here (release.ps1 copies them onto the GitHub Release,
and Framenal shows them in its update prompt). The version number lives in VERSION.

## Unreleased

- Updating no longer leaves the old icon on the taskbar and Start menu.

## 1.1.0

- Framenal for Linux (x86_64 and aarch64), installed per user with one command:
  `curl -fsSL https://raw.githubusercontent.com/13illy/Framenal/main/install.sh | bash`
- Framenal now tells you when a new version is out, shows what's new, and can download and run the
  update for you. Click the version under the quick commands to check by hand.
- Each download is checked against the release's SHA-256 before it runs.
- New app icon.

## 1.0.0

- First public release.
