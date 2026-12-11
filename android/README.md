# Framenal for Android (test build)

Runs commands on a Steam Frame from an Android phone. Same idea as the PC apps, but SSH runs inside the app
(SSH.NET), because Android has no `ssh` program.

- First connect: type the headset's IP address, tap Connect, then type the headset password once.
  Framenal adds its own key to the headset and logs in with that key from then on. The password isn't stored.
- Quick commands live in a drawer on the right (swipe in, or tap Commands), with Edit list.
- Shell opens a real terminal (XtermSharp for the xterm emulation). Commands that need one (sudo, top, `>` quick commands) open there by themselves.
- No update check, notifications or reconnect watcher yet.

## Build

Needs the .NET 10 SDK, `dotnet workload install android` and an Android SDK with platform 36 and build-tools.

    dotnet publish android -c Release -p:AndroidSdkDirectory=PATH_TO_ANDROID_SDK

The APK lands in `build/Framenal.Android/bin/Release/net10.0-android/publish/` (the `-Signed.apk` one, signed
with the debug key, so it installs by sideloading only).

## Check

    dotnet run --project android/tests                      # key format and host-key checks
    dotnet run --project android/tests -- HOST PASSWORD     # also pairs with a real SSH server as steamos and runs commands
