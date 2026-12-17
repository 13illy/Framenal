#!/usr/bin/env python3
"""Fill in missing UI translations with a local Ollama model.

    py tools\\translate.py              # translate everything that's missing, in all languages
    py tools\\translate.py --check      # only list what's missing (exit code 1 if anything is)
    py tools\\translate.py --lang de,fr --model qwen3-vl:8b-instruct

How it finds the English text: every string literal given to L.T, L.F, L.Mono or L.MonoF in src/, linux/ and
android/, plus literals given to helpers that pass a parameter on to L.T (Heading("..."), Button("...")),
plus array literals translated by index (L.T(StepNames[i])), plus any English already in a lang file.
Only UI text goes through L.T, so commands and terminal output are never sent to the model.

New lines are added at the end of lang/<code>.txt under a "# Added by tools/translate.py" comment so a
native speaker can find and review them. Needs only Python 3 and Ollama (https://ollama.com).
"""
import argparse
import datetime
import json
import os
import re
import sys
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LANG_DIR = os.path.join(ROOT, "lang")
SOURCE_DIRS = ["src", "linux", "android"]

# Code in lang/<code>.txt -> (language name, BCP 47 tag) for the prompt.
LANGUAGES = {
    "es": ("Spanish", "es"), "fr": ("French", "fr"), "de": ("German", "de"), "pt": ("Portuguese", "pt"),
    "ru": ("Russian", "ru"), "zh": ("Chinese", "zh-Hans"), "ja": ("Japanese", "ja"), "ko": ("Korean", "ko"),
    "ar": ("Arabic", "ar"),
}

# The prompt TranslateGemma was trained on (see ollama.com/library/translategemma). The two blank lines matter.
PROMPT = ("You are a professional English (en) to {name} ({tag}) translator. Your goal is to accurately convey "
          "the meaning and nuances of the original English text while adhering to {name} grammar, vocabulary, "
          "and cultural sensitivities.\n"
          "Produce only the {name} translation, without any additional explanations or commentary. "
          "Please translate the following English text into {name}:\n\n\n{text}")
# Other models get a little context about where the text appears.
CONTEXT = ("This text is from the user interface of Framenal, a Windows, Linux and Android app that runs commands "
           "on a Steam Frame VR headset over SSH. Keep {placeholders}line breaks, product names (Framenal, Steam "
           "Frame, SteamOS, SSH, Tailscale, Wi-Fi) and anything that looks like a command or file name unchanged. "
           "Use the short, informal style of app buttons and labels.\n\n")

STRING = r'@?"(?:[^"\\]|\\.)*"'


def unescape(lit):
    """A C# string literal -> the text as written in a lang file (real \\n stays as the two characters \\n)."""
    if lit.startswith("@"):
        return lit[2:-1].replace('""', '"').replace("\n", "\\n")
    body = lit[1:-1]
    out, i = [], 0
    while i < len(body):
        c = body[i]
        if c == "\\" and i + 1 < len(body):
            n = body[i + 1]
            if n == "u" and re.fullmatch(r"[0-9a-fA-F]{4}", body[i + 2:i + 6]):
                out.append(chr(int(body[i + 2:i + 6], 16)))
                i += 6
                continue
            out.append({"n": "\\n", '"': '"', "\\": "\\", "t": "\t", "'": "'"}.get(n, "\\" + n))
            i += 2
        else:
            out.append(c)
            i += 1
    return "".join(out)


def key(text):
    """L.T looks up the text without its leading and trailing new lines."""
    while text.startswith("\\n"):
        text = text[2:]
    while text.endswith("\\n"):
        text = text[:-2]
    return text


def call_args(src, start):
    """Given the index just after "(", return the list of top-level argument strings."""
    depth, i, args, cur = 1, start, [], start
    while i < len(src) and depth:
        m = re.compile(STRING + r"|'(?:[^'\\]|\\.)'").match(src, i)
        if m:
            i = m.end()
            continue
        c = src[i]
        if c in "([{":
            depth += 1
        elif c in ")]}":
            depth -= 1
            if depth == 0:
                args.append(src[cur:i])
        elif c == "," and depth == 1:
            args.append(src[cur:i])
            cur = i + 1
        i += 1
    return args


def literals(code):
    """String literals in a piece of code, with "a" + "b" joined into one."""
    return ["".join(unescape(x) for x in re.findall(STRING, m.group(0)))
            for m in re.finditer(STRING + r"(?:\s*\+\s*" + STRING + ")*", code)]


def strip_comments(src):
    out = re.sub(r"//[^\n]*", lambda m: m.group(0) if m.group(0).count('"') % 2 else "", src)
    return re.sub(r"/\*.*?\*/", "", out, flags=re.S)


def source_strings():
    files = {}
    for d in SOURCE_DIRS:
        for dirpath, _, names in os.walk(os.path.join(ROOT, d)):
            if os.sep + "obj" in dirpath or os.sep + "bin" in dirpath:
                continue
            for n in names:
                if n.endswith(".cs"):
                    with open(os.path.join(dirpath, n), encoding="utf-8-sig") as f:
                        files[n] = strip_comments(f.read())
    found = set()
    helpers = {}   # method name -> index of the parameter it translates
    arrays = set()
    for src in files.values():
        for m in re.finditer(r"\bL\.(?:T|F|Mono|MonoF)\(", src):
            args = call_args(src, m.end())
            if not args:
                continue
            arg = args[0].strip()
            found.update(literals(arg))
            ident = re.fullmatch(r"[A-Za-z_]\w*", arg)
            index = re.fullmatch(r"([A-Za-z_]\w*)\[[^\]]*\]", arg)
            if index:
                arrays.add(index.group(1))
            elif ident:
                # Which method has this as a string parameter? The nearest declaration above the call.
                decls = list(re.finditer(r"\b([A-Za-z_]\w*)\s*\(([^()]*\bstring\s+" + arg + r"\b[^()]*)\)\s*(?:\{|=>|:)",
                                         src[:m.start()]))
                if decls:
                    d = decls[-1]
                    params = [p.strip() for p in d.group(2).split(",")]
                    pos = [i for i, p in enumerate(params) if re.search(r"\b" + arg + r"$", p.split("=")[0].strip())]
                    if pos and d.group(1) not in ("if", "while", "for", "foreach", "switch", "catch", "using"):
                        helpers.setdefault(d.group(1), set()).add(pos[0])
    for src in files.values():
        for name, positions in helpers.items():
            # Also called through its class from another file, like MainView.Item("...").
            for m in re.finditer(r"(?<![\w.])(?:new\s+)?(?:[A-Z]\w*\.)?" + name + r"\s*\(", src):
                args = call_args(src, m.end())
                for p in positions:
                    if p < len(args):
                        a = args[p].strip()
                        if re.fullmatch(r'(?:[^"]*\?\s*)?' + STRING + r'(?:\s*:\s*' + STRING + r')?', a) or re.fullmatch(STRING, a):
                            found.update(literals(a))
        for name in arrays:
            for m in re.finditer(r"\b" + name + r"\s*=\s*(?:new\s*(?:string)?\s*\[\s*\]\s*)?\{([^}]*)\}", src):
                found.update(literals(m.group(1)))
    return {key(s) for s in found if re.search(r"[A-Za-z]", s)}


def read_lang(code):
    path = os.path.join(LANG_DIR, code + ".txt")
    done = {}
    if os.path.exists(path):
        with open(path, encoding="utf-8-sig") as f:
            for line in f:
                line = line.rstrip("\r\n")
                if line.startswith("#") or "\t" not in line:
                    continue
                en, to = line.split("\t", 1)
                if en:
                    done[en] = to.strip()
    return path, done


def placeholders(text):
    return sorted(re.findall(r"\{\d+(?::[^}]*)?\}", text))


def ask(model, url, code, text):
    name, tag = LANGUAGES[code]
    real = text.replace("\\n", "\n")
    prompt = PROMPT.format(name=name, tag=tag, text=real)
    if "translategemma" not in model:
        ph = "placeholders like {0} and " if placeholders(text) else ""
        prompt = CONTEXT.format(placeholders=ph) + prompt
    body = json.dumps({"model": model, "prompt": prompt, "stream": False, "think": False,
                       "options": {"temperature": 0}}).encode()
    req = urllib.request.Request(url.rstrip("/") + "/api/generate", body, {"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=300) as r:
        out = json.loads(r.read().decode("utf-8"))["response"]
    out = re.sub(r"<think>.*?</think>", "", out, flags=re.S).strip().strip('"').strip()
    if not re.search(r"[.!?:…]$", real.strip()):
        out = re.sub(r"[.。۔]$", "", out)  # labels have no full stop; the model likes to add one
    return out.replace("\r", "").replace("\t", " ").replace("\n", "\\n")


def good(en, to):
    if not to or placeholders(en) != placeholders(to):
        return False
    if "\\n" in to and "\\n" not in en:
        return False  # the model offered several alternatives
    return key(en).count("\\n") == to.count("\\n") or "\\n" not in en


def main():
    ap = argparse.ArgumentParser(description="Fill in missing UI translations with a local Ollama model.")
    ap.add_argument("--model", default="translategemma:12b", help="Ollama model (default: translategemma:12b)")
    ap.add_argument("--lang", default=",".join(LANGUAGES), help="comma-separated codes (default: all)")
    ap.add_argument("--url", default=os.environ.get("OLLAMA_HOST", "http://localhost:11434"))
    ap.add_argument("--check", action="store_true", help="only list what's missing; exit 1 if anything is")
    a = ap.parse_args()
    if not a.url.startswith("http"):
        a.url = "http://" + a.url

    codes = [c.strip() for c in a.lang.split(",") if c.strip()]
    for c in codes:
        if c not in LANGUAGES:
            sys.exit("Unknown language %r. Known: %s" % (c, ", ".join(LANGUAGES)))
    langs = {c: read_lang(c) for c in LANGUAGES}
    english = source_strings()
    for _, done in langs.values():
        english.update(done)

    missing = {c: sorted(e for e in english if not langs[c][1].get(e)) for c in codes}
    total = sum(len(v) for v in missing.values())
    for c in codes:
        if missing[c]:
            print("%s: %d missing" % (c, len(missing[c])))
            if a.check:
                for e in missing[c]:
                    print("    " + e)
    if total == 0:
        print("Nothing to translate: all %d strings are in every language." % len(english))
        return 0
    if a.check:
        return 1

    stamp = "# Added by tools/translate.py with %s on %s. Needs a review by a native speaker." % (
        a.model, datetime.date.today().isoformat())
    failed = 0
    for c in codes:
        if not missing[c]:
            continue
        path = langs[c][0]
        lines = []
        for i, en in enumerate(missing[c], 1):
            to = None
            for _ in range(2):
                try:
                    to = ask(a.model, a.url, c, en)
                except Exception as e:
                    sys.exit("Couldn't reach Ollama at %s (%s). Is it running? Is the model pulled?\n"
                             "    ollama pull %s" % (a.url, e, a.model))
                if good(en, to):
                    break
                to = None
            if to is None:
                failed += 1
                print("  %s %d/%d  skipped (placeholders or line breaks didn't survive): %s" % (c, i, len(missing[c]), en))
                continue
            print("  %s %d/%d  %s  ->  %s" % (c, i, len(missing[c]), en, to))
            lines.append(en + "\t" + to)
        if lines:
            with open(path, "rb") as f:
                old = f.read()
            nl = b"\r\n" if b"\r\n" in old else b"\n"
            text = (nl if old and not old.endswith(nl) else b"") + (nl if old else b"")
            text += nl.join(s.encode("utf-8") for s in [stamp] + lines) + nl
            with open(path, "ab") as f:
                f.write(text)
    print("Done. %d translated, %d skipped. Rebuild the app to see them." % (total - failed, failed))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
