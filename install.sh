#!/usr/bin/env bash
# Framenal for Linux: install, update or remove, for the current user only (no sudo needed).
#
#   Install or update:  curl -fsSL https://raw.githubusercontent.com/13illy/Framenal/main/install.sh | bash
#   Remove:             curl -fsSL https://raw.githubusercontent.com/13illy/Framenal/main/install.sh | bash -s -- --uninstall
#   A specific version: ... | bash -s -- --version 1.1.0
#   From a downloaded tarball (offline): bash install.sh --file framenal-linux-x86_64.tar.gz
#
# Puts Framenal in ~/.local/share/framenal, a "framenal" command in ~/.local/bin, and an entry in your
# app menu. Settings and quick commands live in ~/.config/framenal and are kept on update and removal.
set -euo pipefail

# Everything runs from main(), called on the last line, so a download cut off part-way runs nothing.
main() {

REPO="13illy/Framenal"
APP_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/framenal"
BIN_DIR="$HOME/.local/bin"
DESKTOP_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
ICON_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/icons/hicolor/256x256/apps"
MARKER=".installed-by-install-sh"

say()  { printf '\033[33m%s\033[0m\n' "$*"; }
ok()   { printf '\033[32m%s\033[0m\n' "$*"; }
die()  { printf '\033[31mError: %s\033[0m\n' "$*" >&2; exit 1; }

action=install
version=""
file=""
while [ $# -gt 0 ]; do
    case "$1" in
        --uninstall|--remove) action=uninstall ;;
        --version) shift; version="${1:-}"; [ -n "$version" ] || die "--version needs a version, like 1.1.0" ;;
        --file) shift; file="${1:-}"; [ -f "$file" ] || die "--file needs a downloaded framenal-linux-*.tar.gz" ;;
        -h|--help) sed -n '2,10p' "$0" 2>/dev/null | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) die "unknown option: $1 (try --help)" ;;
    esac
    shift
done

if [ "$(id -u)" = "0" ] && [ -z "${FRAMENAL_ALLOW_ROOT:-}" ]; then
    die "run this as your normal user, not with sudo: Framenal installs just for you."
fi

refresh_menus() {
    command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database -q "$DESKTOP_DIR" 2>/dev/null || true
    command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t "${ICON_DIR%/256x256/apps}" 2>/dev/null || true
}

if [ "$action" = uninstall ]; then
    say "Removing Framenal..."
    rm -rf "$APP_DIR" "$APP_DIR.old" "$APP_DIR.new"
    [ -L "$BIN_DIR/framenal" ] && rm -f "$BIN_DIR/framenal"
    rm -f "$DESKTOP_DIR/framenal.desktop" "$ICON_DIR/framenal.png"
    rm -rf "$HOME/.cache/framenal"
    refresh_menus
    ok "Framenal is removed. Your settings are still in ${XDG_CONFIG_HOME:-$HOME/.config}/framenal (delete that folder to remove them too)."
    exit 0
fi

case "$(uname -m)" in
    x86_64|amd64) arch=x86_64 ;;
    aarch64|arm64) arch=aarch64 ;;
    *) die "Framenal for Linux is built for x86_64 and aarch64; this computer is $(uname -m)." ;;
esac
asset="framenal-linux-$arch.tar.gz"

fetch() { # url, output file
    if command -v curl >/dev/null 2>&1; then curl -fL --progress-bar -o "$2" "$1"
    elif command -v wget >/dev/null 2>&1; then wget -q --show-progress -O "$2" "$1"
    else die "needs curl or wget to download Framenal."
    fi
}

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

if [ -n "$file" ]; then
    cp "$file" "$tmp/$asset"
    [ -f "$file.sha256" ] && cp "$file.sha256" "$tmp/$asset.sha256"
else
    if [ -n "$version" ]; then base="https://github.com/$REPO/releases/download/v${version#v}"
    else base="https://github.com/$REPO/releases/latest/download"; fi
    say "Downloading Framenal ${version:-(latest)} for $arch..."
    fetch "$base/$asset" "$tmp/$asset" || die "couldn't download $asset. Check your connection, or see https://github.com/$REPO/releases"
    fetch "$base/$asset.sha256" "$tmp/$asset.sha256" 2>/dev/null || die "couldn't download the checksum for $asset."
fi

if [ -f "$tmp/$asset.sha256" ]; then
    want="$(cut -d' ' -f1 < "$tmp/$asset.sha256")"
    if command -v sha256sum >/dev/null 2>&1; then got="$(sha256sum "$tmp/$asset" | cut -d' ' -f1)"
    else got="$(shasum -a 256 "$tmp/$asset" | cut -d' ' -f1)"; fi
    [ "$want" = "$got" ] || die "the download doesn't match its checksum. Try again."
    ok "Checksum OK"
elif [ -z "$file" ]; then
    die "no checksum to check the download against."
fi

mkdir -p "$tmp/x"
tar -xzf "$tmp/$asset" -C "$tmp/x"
[ -x "$tmp/x/framenal/framenal" ] || die "the download doesn't contain Framenal."
new_version="$("$tmp/x/framenal/framenal" --version 2>/dev/null | awk '{print $2}' || true)"

# Swap the folder in one go, so a running copy keeps working until it restarts.
mkdir -p "$(dirname "$APP_DIR")"
echo "Installed by Framenal's install.sh; lets Framenal update itself." > "$tmp/x/framenal/$MARKER"
rm -rf "$APP_DIR.new" "$APP_DIR.old"
mv "$tmp/x/framenal" "$APP_DIR.new"
[ -d "$APP_DIR" ] && mv "$APP_DIR" "$APP_DIR.old"
mv "$APP_DIR.new" "$APP_DIR"
rm -rf "$APP_DIR.old"

mkdir -p "$BIN_DIR" "$DESKTOP_DIR" "$ICON_DIR"
ln -sfn "$APP_DIR/framenal" "$BIN_DIR/framenal"
[ -f "$APP_DIR/framenal.png" ] && cp "$APP_DIR/framenal.png" "$ICON_DIR/framenal.png"
cat > "$DESKTOP_DIR/framenal.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=Framenal
GenericName=Steam Frame terminal
Comment=Send commands to a Steam Frame over SSH
Exec=$APP_DIR/framenal
Icon=framenal
Terminal=false
Categories=Utility;Development;
Keywords=steam;frame;ssh;terminal;headset;
StartupWMClass=framenal
EOF
chmod 644 "$DESKTOP_DIR/framenal.desktop"
refresh_menus

for dep in ssh ssh-keygen; do
    command -v "$dep" >/dev/null 2>&1 || say "Note: $dep isn't installed. Framenal needs the OpenSSH client (package openssh-client or openssh)."
done

ok "Framenal ${new_version:-} is installed."
echo "Open it from your app menu, or run: framenal"
case ":$PATH:" in
    *":$BIN_DIR:"*) ;;
    *) echo "($BIN_DIR isn't on your PATH, so the 'framenal' command needs the full path: $APP_DIR/framenal)" ;;
esac
}

main "$@"
