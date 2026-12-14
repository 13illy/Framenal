# Framenal for Android (preview)

Runs commands on a Steam Frame from an Android phone. Same idea as the PC apps, but SSH runs inside the app
(SSH.NET), because Android has no `ssh` program.

- Install: download the APK from the release onto the phone, open it, and allow installs from that app when Android asks.
- First launch runs a setup wizard: Developer Mode, find the headset on your Wi-Fi, then type the headset password once.
  Framenal adds its own key to the headset and logs in with that key from then on. The password isn't stored.
- Quick commands live in a drawer on the right (swipe in, or tap Commands), with Add and Edit list.
- Shell opens a real terminal (XtermSharp for the xterm emulation). Commands that need one (sudo, top, `>` quick commands) open there by themselves.
  It has a key bar (Esc, Tab, Ctrl, Ctrl+C, Enter) and an up/down scroll wheel: at the prompt it brings back earlier commands.
  Password prompts hide what you type, and prompts like [Y/n] get buttons.
- On launch it checks GitHub for a newer Android release (tags `android-vX.Y.Z`) and shows an Update button. `updates=off` in settings.txt turns that off.
- A command that takes 10 seconds or more tells you with a notification when it finishes while you're in another app
  (Android 13 and later asks once if that's OK). While it runs, a small "Running on the headset" notification keeps it going.
- Every 10 seconds it checks the headset still answers: it says when the headset goes to sleep and reconnects when it's back.
- Hold the command box for Recent: the last 10 commands you typed.
- Version: `android/VERSION` (separate from the PC apps). Bump it for every release: Android only installs a higher version over an older one.

## Build

Needs the .NET 10 SDK, `dotnet workload install android` and an Android SDK with platform 36 and build-tools.

    dotnet publish android -c Release -p:AndroidSdkDirectory=PATH_TO_ANDROID_SDK

The APK lands in `build/Framenal.Android/bin/Release/net10.0-android/publish/` (the `-Signed.apk` one). Without
more options it's signed with your machine's debug key, which is fine for testing. Releases must be signed with
the Framenal release key (kept private, never in this repo), or phones can't update in place: add
`-p:AndroidKeyStore=true -p:AndroidSigningKeyStore=KEYSTORE -p:AndroidSigningKeyAlias=framenal -p:AndroidSigningStorePass=file:STOREPASSFILE -p:AndroidSigningKeyPass=file:KEYPASSFILE` (two separate files, even with the same password)..

## Check

    dotnet run --project android/tests                      # key format and host-key checks
    dotnet run --project android/tests -- HOST PASSWORD     # also pairs with a real SSH server as steamos and runs commands
