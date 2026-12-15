# Translations

One file per language, shared by the Windows, Linux and Android apps (`src/Lang.cs` reads them).

- Each line is `English<TAB>translation`. `\n` is a new line. Keep `{0}`, `{1}`: the app fills them in.
- A missing line, or an empty translation, shows the English, so a half-done file is fine.
- The app picks the language from the system and falls back to English. The Language link (PC) or
  the language button in Settings (Android) overrides it; PC saves it as `language=xx` in settings.txt.
- Arabic (`ar`) turns the window right to left. Commands and their output stay left to right.

All nine files (es, fr, de, pt, ru, zh = Simplified Chinese, ja, ko, ar) are machine translations and
need a native speaker's review. Fixes are welcome as pull requests: just edit the line.
