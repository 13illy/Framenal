# Framenal for Android (preview)

Runs commands on a Steam Frame from an Android phone. Same idea as the PC apps, but SSH runs inside the app
(SSH.NET), because Android has no `ssh` program.

- Install: download the APK from the release onto the phone, open it, and allow installs from that app when Android asks.
- First launch runs a setup wizard: Developer Mode, find the headset on your Wi-Fi, then type the headset password once.
  Framenal adds its own key to the headset and logs in with that key from then on. The password isn't stored.
- The main screen is a real shell on the headset (XtermSharp for the xterm emulation), so sudo, top and prompts just work.
  Under it: a key bar (Esc, Tab, Ctrl, Stop = Ctrl+C, Enter, and an up/down wheel that brings back earlier commands at
  the prompt) and the typing box. Hold a key to see what it does; Stop explains itself the first time.
  Password prompts hide what you type (a password keyboard, no suggestions), and prompts like [Y/n] get buttons.
- Quick commands live in a drawer on the right (the Commands tab, or swipe in), with Add and Edit list. Tapping one
  types it at the prompt and runs it.
- While you're in another app the shell stays open, with a small "Shell open" notification (Android 13 and later asks once).
- The cog (top right) has settings: show passwords (off: password prompts show dots, and password=... in a line shows
  as █ blocks), show secrets and show IP addresses (both on; off: tokens and keys, or IP addresses, in a line show as █ blocks;
  Copy still copies them), a history counter on the wheel, and haptics for the
  wheel and the keys. They're kept in android-settings.txt.
- Every 10 seconds it checks the headset still answers: it says when the headset goes to sleep and reconnects when it's back.
- The headset can be on this phone's own Wi-Fi hotspot. There names like frame.local don't resolve and the saved address
  is from the old network, so when the headset doesn't answer, the app tries SSH on every address of the phone's own
  subnets (its Wi-Fi and its hotspot, at most a /24 each, in under 5 s). It knows a paired headset by the host key saved
  when it was paired, never by name or address, then moves everything saved to the new address. Setup's Search does the
  same sweep when the name search finds nothing, and lists every address answering SSH.
- On launch it checks GitHub for a newer Android release (tags `android-vX.Y.Z`) and shows an Update button. `updates=off` in settings.txt turns that off.
- Version: `android/VERSION` (separate from the PC apps). Bump it for every release: Android only installs a higher version over an older one.

## Build

Needs the .NET 10 SDK, `dotnet workload install android` and an Android SDK with platform 36 and build-tools.

    dotnet publish android -c Release -p:AndroidSdkDirectory=PATH_TO_ANDROID_SDK

The APK lands in `build/Framenal.Android/bin/Release/net10.0-android/publish/` (the `-Signed.apk` one). Without
more options it's signed with your machine's debug key, which is fine for testing. Releases must be signed with
the Framenal release key (kept private, never in this repo), or phones can't update in place. Sign the unsigned APK
(`io.github.x13illy.framenal.apk`) yourself; the MSBuild signing options left it debug-signed:

    zipalign -f -p 4 io.github.x13illy.framenal.apk aligned.apk
    apksigner sign --ks KEYSTORE --ks-key-alias framenal --ks-pass file:STOREPASSFILE --key-pass file:KEYPASSFILE --out framenal-android.apk aligned.apk
    apksigner verify --print-certs framenal-android.apk   # SHA-256 must start 1bc30e16

### Simulator build

    dotnet publish android -c Release -p:FramenalSim=true -p:AndroidSdkDirectory=PATH_TO_ANDROID_SDK

"Framenal SIM" (`io.github.x13illy.framenal.sim`, in `build/Framenal.Android.Sim/`) installs beside the real app and
never touches the network or its pairing. It has five fake Frames (see `Sim.cs`): frame and frame-2 (the search finds
both), frame-3 (Developer Mode off), frame-office (by name only) and frame-hotspot (on the phone's hotspot: only the
subnet sweep finds it). Any password pairs except `wrong`. In its shell, `help` lists test commands: sudo, count (for
Stop), colors, flood, drop (the headset vanishes for 15 s) and hop (the headset moves to the hotspot at a new IP, and
the next check finds it there).

## Check

    dotnet run --project android/tests                      # key format, host-key and simulator checks
    dotnet run --project android/tests -- HOST PASSWORD     # also pairs with a real SSH server as steamos and runs commands
