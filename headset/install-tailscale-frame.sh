#!/usr/bin/env bash
# Installs Tailscale on a Steam Frame (SteamOS on arm64). Adapted from tailscale-dev/deck-tailscale:
#   - downloads the arm64 build (deck-tailscale downloads amd64, for the Steam Deck)
#   - checks the download's SHA-256 against pkgs.tailscale.com
#   - puts the programs in /var/opt/tailscale, which SteamOS updates keep (deck-tailscale uses /opt)
#   - keeps its /etc settings through SteamOS updates (systemd units are kept by SteamOS already)
# Run it with sudo. Running it again updates Tailscale to the latest stable version.
set -euo pipefail

[ "$(id -u)" = 0 ] || { echo "Run it with sudo: sudo bash $0"; exit 1; }
arch="$(uname -m)"
[ "$arch" = aarch64 ] || { echo "This is for arm64 (aarch64); this machine is $arch."; exit 1; }

BIN=/var/opt/tailscale
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cd "$work"

echo -n "Finding the latest Tailscale... "
tarball="$(curl -fsS 'https://pkgs.tailscale.com/stable/?mode=json' | jq -r .Tarballs.arm64)"
case "$tarball" in
  tailscale_*_arm64.tgz) echo "$tarball" ;;
  *) echo "unexpected answer: $tarball"; exit 1 ;;
esac

curl -fsSL -o tailscale.tgz "https://pkgs.tailscale.com/stable/$tarball"
want="$(curl -fsS "https://pkgs.tailscale.com/stable/$tarball.sha256" | awk '{print $1}')"
got="$(sha256sum tailscale.tgz | awk '{print $1}')"
if [ -z "$want" ] || [ "$want" != "$got" ]; then echo "Checksum doesn't match, stopping."; exit 1; fi
echo "Checksum OK."

tar xzf tailscale.tgz
src="${tarball%.tgz}"
test -d "$src"

echo "Installing to $BIN..."
systemctl stop tailscaled 2>/dev/null || true
mkdir -p "$BIN"
install -m 755 "$src/tailscale" "$BIN/tailscale"
install -m 755 "$src/tailscaled" "$BIN/tailscaled"
install -m 644 "$src/systemd/tailscaled.service" /etc/systemd/system/tailscaled.service
[ -f /etc/default/tailscaled ] || install -m 644 "$src/systemd/tailscaled.defaults" /etc/default/tailscaled

mkdir -p /etc/systemd/system/tailscaled.service.d
cat > /etc/systemd/system/tailscaled.service.d/override.conf <<EOF
[Service]
ExecStartPre=
ExecStartPre=$BIN/tailscaled --cleanup
ExecStart=
ExecStart=$BIN/tailscaled --state=/var/lib/tailscale/tailscaled.state --socket=/run/tailscale/tailscaled.sock --port=\${PORT} \$FLAGS
ExecStopPost=
ExecStopPost=$BIN/tailscaled --cleanup
EOF

echo "PATH=\"\$PATH:$BIN\"" > /etc/profile.d/tailscale.sh
cat > /etc/atomic-update.conf.d/tailscale.conf <<EOF
# Keeps Tailscale's settings through SteamOS updates. Its programs are in $BIN, which updates keep.
/etc/default/tailscaled
/etc/profile.d/tailscale.sh
EOF

systemctl daemon-reload
systemctl enable --now tailscaled
sleep 2
echo "tailscaled: $(systemctl is-active tailscaled)"

echo
echo "=== Sign in ==="
echo "Open the link below in a browser on your PC and sign in to your Tailscale account."
echo "(Use the same account you'll sign in with on the PC.)"
echo
"$BIN/tailscale" up --operator="${SUDO_USER:-steamos}"
echo
echo "Tailscale is connected. This headset's tailnet address: $("$BIN/tailscale" ip -4)"
