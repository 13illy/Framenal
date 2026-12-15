# Translations

One file per language, shared by the Windows, Linux and Android apps (`src/Lang.cs` reads them).

- Each line is `English<TAB>translation`. `\n` is a new line. Keep `{0}`, `{1}`: the app fills them in.
- A missing line, or an empty translation, shows the English, so a half-done file is fine.
- The app picks the language from the system and falls back to English. Language in Settings (PC) or
  the language button in Settings (Android) overrides it; PC saves it as `language=xx` in settings.txt.
- To keep a string in English (key labels like Tab), write it twice: `Tab<TAB>Tab`.
- Traditional Chinese systems (zh-TW, zh-HK, zh-Hant) get English, since only Simplified is here.
- Arabic (`ar`) turns the window right to left. Commands and their output stay left to right.

All nine files (es, fr, de, pt, ru, zh = Simplified Chinese, ja, ko, ar) are machine translations and
need a native speaker's review. Fixes are welcome as pull requests: just edit the line.

## Adding new text

Wrap the English in `L.T("...")` (or `L.F("... {0}", x)`), then fill in the other languages with a local
[Ollama](https://ollama.com) model:

    ollama pull translategemma:12b
    py tools\translate.py --check     # list what's missing
    py tools\translate.py             # translate it (python3 on Linux)

New lines go at the end of each file under a `# Added by tools/translate.py` comment, so a reviewer can
find them. `--model` picks another Ollama model, `--lang de,fr` only some languages. Only text that goes
through `L.T` / `L.F` is found, so commands and terminal output are never sent to the model.

Check what the model wrote: it tends to turn "headset" into audio headphones and "Frame" (the Steam Frame) into
"profile" or "model", to use formal "you" where the files use informal, and to offer several alternatives for a
one-word label. Fix those lines by hand.
