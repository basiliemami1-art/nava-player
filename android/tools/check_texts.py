"""Every text of the app must exist in English and in Persian, and neither may leak into the other.

    python3 android/tools/check_texts.py

Reads the Kotlin source (texts stand in pairs, as t("Persian", "English")) and the few texts Android itself shows
(res/values, res/values-fa). Fails if a half is empty, is in the wrong language or carries other values than its twin,
or if a Persian text stands alone, where it would show up in the English app too. Needs nothing but Python.
"""
import re
import sys
import xml.etree.ElementTree as Xml
from pathlib import Path

MAIN = Path(__file__).resolve().parent.parent / "app/src/main"
PERSIAN = re.compile(r"[\u0600-\u06ff]")
# where a pair stands among the arguments of a call: t("fa", "en"), Fa.count(n, "fa", "en"), skin("id", "fa", "en", "fa", "en", …)
CALLS = {"t": [0], "Say": [0], "Fa.count": [1], "Tab": [-2], "skin": [1, 3], "Skin": [1, 3]}
PAIR = re.compile(r"(?:(?<![\w.])|(?<=core\.))(t|Say|Fa\.count|Tab|skin|Skin)\(")
# Persian that is data, not interface: digits and dates, names of languages, words the parsers look for in file names and lists
DATA = {"core/Fa.kt", "core/Languages.kt", "media/MediaNameParser.kt"}
# single words of that kind, elsewhere
WORDS = {
    "media/Library.kt": ["زیرنویس"],  # a folder's name
    "subs/SubtitleSession.kt": ["پچژگیک"],  # letters that tell Persian from Arabic
    "subs/Translator.kt": [" Write standard Persian orthography"],  # asked of Gemini
    "ui/components/Art.kt": ["شبکه", "شبکهٔ"],  # left out of a channel's initials
    "ui/player/Subtitles.kt": ["هنوز به خانه نرسیده", "ما هنوز به خانه نرسیده"],  # the sample subtitle
}
TWINS = {}  # English text -> Persian text, for ui_test.py: only whole ones, without values in them
LANGUAGE = "فارسی"  # a language is always named in itself


def blank_comments(s):
    """The source with its comments blanked out (line numbers stay), and the places of its string literals."""
    out, texts, i, n = list(s), [], 0, len(s)

    def literal(i):  # returns the index after the literal; ${…} may hold literals of its own
        q = '"""' if s.startswith('"""', i) else '"'
        start, i = i, i + len(q)
        while i < n:
            if q == '"' and s[i] == "\\":
                i += 2
            elif s.startswith("${", i):
                i = code(i + 2, "}") + 1
            elif s.startswith(q, i):
                while q == '"""' and s.startswith('"', i + 3):
                    i += 1
                texts.append((start, i + len(q), len(q)))
                return i + len(q)
            else:
                i += 1
        raise SystemExit("a text without an end")

    def code(i, end=None):
        depth = 0
        while i < n:
            c = s[i]
            if c == '"':
                i = literal(i)
                continue
            if s.startswith("//", i) or s.startswith("/*", i):
                j = s.find("\n", i) if s[i + 1] == "/" else s.find("*/", i) + 2
                j = n if j < 2 else j
                for k in range(i, j):
                    out[k] = out[k] if out[k] == "\n" else " "
                i = j
                continue
            if c == "'":
                i += 4 if s[i + 1] == "\\" and s[i + 2] != "u" else 8 if s[i + 1] == "\\" else 3
                continue
            if c == "{":
                depth += 1
            elif c == "}":
                if end and not depth:
                    return i
                depth -= 1
            i += 1
        return i

    code(0)
    return "".join(out), texts


def arguments(s, i, inside):
    """The arguments of the call whose bracket opens just before i, as (from, to)."""
    args, start, depth = [], i, 0
    while True:
        if i in inside:
            i = inside[i]
            continue
        c = s[i]
        if c in "([{":
            depth += 1
        elif c in ")]}":
            if not depth:
                return args + [(start, i)]
            depth -= 1
        elif c == "," and not depth:
            args.append((start, i))
            start = i + 1
        i += 1


def plain(raw):
    """A literal without its values, and how many values it carries."""
    kept, count, i = "", 0, 0
    while i < len(raw):
        if raw.startswith("${", i):
            depth, i, count = 1, i + 2, count + 1
            while depth:
                depth += {"{": 1, "}": -1}.get(raw[i], 0)
                i += 1
        elif m := re.compile(r"\$[A-Za-z_]\w*").match(raw, i):
            i, count = m.end(), count + 1
        else:
            kept, i = kept + raw[i], i + 1
    return kept, count


def kotlin(path, problems):
    source = path.read_text(encoding="utf-8")
    name = path.relative_to(MAIN / "kotlin/nava/player").as_posix()
    s, texts = blank_comments(source)
    inside = {a: b for a, b, _ in texts}
    covered, pairs = [], 0

    def compare(at, l, r):
        nonlocal pairs
        pairs += 1
        lt, rt = ("".join(x for x, _ in side) for side in (l, r))
        if len(l) == len(r) == 1 and not l[0][1] and lt != rt:
            TWINS[rt.strip()] = lt.strip()
        if bool(lt.strip()) != bool(rt.strip()):
            problems.append(f"{where(at)}: one language is empty: {lt!r} / {rt!r}")
        elif PERSIAN.search(rt):
            problems.append(f"{where(at)}: Persian in the English text: {rt!r}")
        elif re.search(r"[A-Za-z]{3}", rt) and not PERSIAN.search(lt) and lt != rt:
            problems.append(f"{where(at)}: no Persian in the Persian text: {lt!r}")
        elif len(l) == len(r) == 1 and l[0][1] != r[0][1]:
            problems.append(f"{where(at)}: {l[0][1]} values in Persian, {r[0][1]} in English: {lt!r} / {rt!r}")

    where = lambda i: f"{name}:{source.count(chr(10), 0, i) + 1}"
    for m in PAIR.finditer(s):
        if s[max(0, m.start() - 4):m.start()].endswith("fun ") or s[max(0, m.start() - 6):m.start()].endswith("class "):
            continue
        args = arguments(s, m.end(), inside)
        for first in CALLS[m[1]]:
            fa, en = args[first:][:2] if len(args[first:]) >= 2 else (None, None)
            if not fa:
                continue
            half = lambda span: [(a, b, q) for a, b, q in texts if span[0] <= a and b <= span[1] and not any(x < a and b < y for x, y, _ in texts if span[0] <= x and y <= span[1])]
            left, right = half(fa), half(en)
            if not left and not right:
                continue  # t(x.fa, x.en): the pair stands elsewhere
            covered.append(fa)
            compare(m.start(), [plain(source[a + q:b - q]) for a, b, q in left], [plain(source[a + q:b - q]) for a, b, q in right])
    # "fa" to "en", or the other way round
    literal = {a: (b, q) for a, b, q in texts}
    for a, b, q in texts:
        c = re.compile(r"\s+to\s+").match(s, b)
        if c and c.end() in literal:
            d, r = literal[c.end()]
            one, two = plain(source[a + q:b - q]), plain(source[c.end() + r:d - r])
            if bool(PERSIAN.search(one[0])) != bool(PERSIAN.search(two[0])):
                covered += [(a, b), (c.end(), d)]
                compare(a, *(([one], [two]) if PERSIAN.search(one[0]) else ([two], [one])))
    if name not in DATA:
        for a, b, q in texts:
            text = plain(source[a + q:b - q])[0]
            if len(PERSIAN.findall(text)) > 1 and not any(x <= a and b <= y for x, y in covered) and text != LANGUAGE and not text.startswith(tuple(WORDS.get(name, ["\0"]))):
                problems.append(f"{where(a)}: a Persian text without its English twin: {text!r}")
    return pairs


def resources(problems):
    read = lambda d: {e.get("name"): "".join(e.itertext()) for e in Xml.parse(MAIN / f"res/{d}/strings.xml").getroot() if e.get("translatable") != "false"}
    en, fa = read("values"), read("values-fa")
    for key in sorted(en.keys() ^ fa.keys()):
        problems.append(f"res: {key} is missing in {'Persian' if key in en else 'English'}")
    for key in en.keys() & fa.keys():
        if PERSIAN.search(en[key]) or not PERSIAN.search(fa[key]):
            problems.append(f"res: {key} is in the wrong language")
    return len(en)


def read_all(found):
    return sum(kotlin(f, found) for f in sorted((MAIN / "kotlin").rglob("*.kt")))


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    found = []
    count = read_all(found)
    small = resources(found)
    print(*found, sep="\n")
    print(f"{count} pairs in the code, {small} in the resources, {len(found)} problems")
    sys.exit(1 if found or count < 500 else 0)
