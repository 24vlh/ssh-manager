#!/usr/bin/env python3
"""Compares the sentences in the source with those in Romanian, and the help in both languages. app/build.sh stops when one is missing, when nobody uses one, when both don't have the same gaps,
when a sentence in the source never asks for the language, or when the help names a button that is called otherwise or keys that do nothing.

words.py            check
words.py --missing  the sentences without Romanian, as JSON with an empty text, ready to be filled in
"""
import json, pathlib, re, sys

HERE = pathlib.Path(__file__).resolve().parent
FILE = HERE / "SshManager/Words/ro.json"
PIECE = re.compile(r'"""(.*?)"""|@"((?:[^"]|"")*)"|"((?:[^"\\]|\\.)*)"|\'(?:[^\'\\]|\\.)+\'|//[^\n]*|/\*.*?\*/', re.S)
ESCAPES = {"n": "\n", "t": "\t", '"': '"', "\\": "\\", "0": "\0", "r": "\r"}


def words(match):
    """The content of a literal, or None for a comment or a letter."""
    raw, verbatim, usual = match.groups()
    if raw is not None:
        lines = raw.split("\n")
        if len(lines) == 1: return raw
        margin = len(lines[-1])
        return "\n".join(line[margin:] for line in lines[1:-1])
    if verbatim is not None: return verbatim.replace('""', '"')
    if usual is None: return None
    return re.sub(r"\\(u[0-9A-Fa-f]{4}|.)", lambda one: chr(int(one[1][1:], 16)) if len(one[1]) == 5 else ESCAPES[one[1]], usual)


def arguments(text, at):
    """The arguments of a call as lists of what stands in them: texts, and "?" for anything else. at is the place behind the bracket."""
    found, depth = [[]], 0
    while True:
        literal = PIECE.match(text, at)
        if literal:
            if literal[0][0] in "\"@" and (said := words(literal)) is not None: found[-1].append((text[at - 1] == "$" or text[at - 2:at] == "$@", said, depth))
            at = literal.end(); continue
        sign = text[at]
        if sign in "([{": depth += 1
        elif sign in ")]}":
            if depth == 0: return found
            depth -= 1
        elif sign == "," and depth == 0: found.append([])
        elif not sign.isspace(): found[-1].append(sign)
        at += 1


def used():
    """Every sentence with its places, and whether it counts something."""
    sentences, strange = {}, []
    for path in sorted([*HERE.glob("Desk/*.cs"), *HERE.glob("SshManager/*.cs"), *HERE.glob("Program/*.cs")]):
        if path.name == "Texts.cs": continue
        text = path.read_text(encoding="utf-8")
        # A call in a comment is none.
        bare = PIECE.sub(lambda one: re.sub(r"[^\n]", " ", one[0]) if one[0][:2] in ("//", "/*") else one[0], text)
        for call in re.finditer(r"(?<![\w.])(T|Count)\(", bare):
            place = f"{path.relative_to(HERE)}:{bare.count(chr(10), 0, call.start()) + 1}"
            parts = arguments(bare, call.end())
            for index in range(2 if call[1] == "Count" else 1):
                part = parts[index]
                texts = [one for one in part if isinstance(one, tuple)]
                if not texts or any(one[0] for one in texts): strange.append(f"{place}: the sentence is not written out"); continue
                # "a" + "b" is one sentence, and "x ? a : b" are two.
                groups, joined = [], False
                for one in part:
                    if isinstance(one, tuple):
                        if joined: groups[-1] += one[1]
                        else: groups.append(one[1])
                        joined = False
                    else: joined = one == "+"
                for sentence in groups:
                    if call[1] == "Count" and index == 0: continue
                    entry = sentences.setdefault(sentence, [call[1] == "Count", []])
                    if entry[0] != (call[1] == "Count"): strange.append(f"{place}: “{sentence}” counts something in one place and not in another")
                    entry[1].append(place)
    return sentences, strange


# These have several words and nobody reads them in the window: a command, the name of a file, a word for the search and what only the author can meet.
NO_SENTENCE = {"A trial of SSH Manager", "The Romanian words are missing.", "old settings", "same drive", "in backup ", "key files", "SSH Manager", "JSY SSH Manager", "SSH Manager starter.exe"}
COMMAND = re.compile(r"^(git|ssh|sudo|printf|wsl|exec|cd|test|if|for|umask|stat|export|unset|command|rm|mkdir|set) |[{};=<>$\\\n]|^-")


def silent(sentences):
    """Texts of several words that stand in the source of the window and never went through T or Count."""
    found = []
    for path in sorted([*HERE.glob("Desk/*.cs"), *HERE.glob("SshManager/*.cs"), *HERE.glob("Program/*.cs")]):
        text = path.read_text(encoding="utf-8")
        for literal in PIECE.finditer(text):
            said = words(literal) if literal[0][0] in "\"@" else None
            if said is None or said in sentences or said in NO_SENTENCE or COMMAND.search(said) or not re.search(r"[A-Za-z']{2,}[.,:]? [A-Za-z']{2,}", said): continue
            # The form for one of a counted sentence, and a part of a longer one.
            before = text[max(0, literal.start() - 60):literal.start()]
            if re.search(r'Count\($|"\s*\+\s*$|\bCount\([^;]*\? $', before): continue
            found.append(f"{path.relative_to(HERE)}:{text.count(chr(10), 0, literal.start()) + 1}: “{said}” never asks for the language")
    return found


def guide(romanian):
    """The help has the same subjects in both languages, built alike, and calls a button as the window calls it."""
    wrong, plain = [], {}
    for one, said in romanian.items():
        if isinstance(said, str): plain[one.split("|")[0].replace("_", "").rstrip("…")] = said.replace("_", "").rstrip("…")
    folder = HERE / "SshManager/Help"
    english, other = ({path.name: path.read_text(encoding="utf-8") for path in (folder / code).glob("*.md")} for code in ("en", "ro"))
    wrong += [f"Help: {name} is there in one language only" for name in english.keys() ^ other.keys()]
    asked = set(re.findall(r'HelpSubject = "([a-z]+)"', "".join(path.read_text(encoding="utf-8") for path in HERE.glob("SshManager/*.cs"))))
    wrong += [f"Help: nobody wrote {name}.md, and a page asks for it" for name in asked if name + ".md" not in english]
    keys = set(re.findall(r'"(Ctrl\+[^"]+)"', "".join(path.read_text(encoding="utf-8") for path in HERE.glob("SshManager/*.cs"))))
    wrong += [f"Help: {name} names {key}, and the window has no such keys" for name, text in {**other, **english}.items() for key in re.findall(r"`(Ctrl\+[^`]+)`", text) if key not in keys]
    for name in sorted(english.keys() & other.keys()):
        texts = english[name], other[name]
        for what, sign in {"headings": r"(?m)^#+ ", "points": r"(?m)^- ", "steps": r"(?m)^\d+\. ", "bold words": r"\*\*[^*]+\*\*", "commands": r"`[^`]+`"}.items():
            if len(re.findall(sign, texts[0])) != len(re.findall(sign, texts[1])): wrong.append(f"Help: {name} has another number of {what} in Romanian")
        links = [re.findall(r"\]\(([^)]+)\)", text) for text in texts]
        if links[0] != links[1] or any(link + ".md" not in english for link in links[0]): wrong.append(f"Help: the links of {name} lead somewhere else in Romanian, or nowhere")
        if re.findall(r"`[^`]+`", texts[0]) != re.findall(r"`[^`]+`", texts[1]): wrong.append(f"Help: {name} has other commands in Romanian")
        if re.search("[şţŞŢ]", texts[1]): wrong.append(f"Help: {name} has a letter with a cedilla in place of a comma")
        for one, said in zip(*(re.findall(r"\*\*([^*]+)\*\*", text) for text in texts)):
            name_of, called = one.rstrip(".…"), said.rstrip(".…")
            if name_of in plain and plain[name_of] != called: wrong.append(f"Help: {name} says “{called}”, and the window says “{plain[name_of]}”")
            elif name_of not in plain and one.endswith("…"): wrong.append(f"Help: {name} names “{one}”, and the window has no such button")
    return wrong


def gaps(text): return sorted(set(re.findall(r"\{(\d+)[^}]*\}", text)))


def main():
    sentences, wrong = used()
    romanian = json.loads(FILE.read_text(encoding="utf-8")) if FILE.exists() else {}
    missing = [one for one in sentences if one not in romanian]
    if "--missing" in sys.argv:
        print(json.dumps({one: ["", "", ""] if sentences[one][0] else "" for one in missing}, ensure_ascii=False, indent=1)); return 0
    wrong += [f"{sentences[one][1][0]}: “{one}” has no Romanian" for one in missing]
    wrong += [f"Nobody uses “{one}”" for one in romanian if one not in sentences]
    for one, said in romanian.items():
        if one not in sentences: continue
        counts, forms = sentences[one][0], said if isinstance(said, list) else [said]
        if counts != isinstance(said, list) or (counts and len(forms) != 3): wrong.append(f"“{one}” needs {'three forms: one, few, many' if counts else 'one text'}")
        for form in forms:
            # "One key" needs no number.
            short = counts and form is forms[0]
            if (set(gaps(form)) | {"0"} != set(gaps(one)) | {"0"}) if short else gaps(form) != gaps(one): wrong.append(f"“{one}” and “{form}” don't have the same gaps")
            if not form.strip(): wrong.append(f"“{one}” has an empty Romanian")
            if re.search("[şţŞŢ]", form): wrong.append(f"“{form}” has a letter with a cedilla in place of a comma")
            if one.split("|")[0].endswith("…") != form.endswith("…"): wrong.append(f"“{one}” and “{form}”: only one of them goes on with …")
    wrong += silent(sentences) + guide(romanian)
    for line in wrong: print(line)
    print(f"{len(sentences)} sentences, {len(wrong)} with a fault")
    return 1 if wrong else 0


if __name__ == "__main__": sys.exit(main())
