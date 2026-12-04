"""
Localisation helper for Nava Player's English interface.

  python i18n.py extract <src-root> <out.jsonl>      every Persian UI-candidate literal, with its position
  python i18n.py show <out.jsonl> <file-substring>   a compact worksheet for one file (id, line, text, code)
  python i18n.py apply <out.jsonl> <translations.tsv> rewrite the sources:
        C#   "فارسی"            ->  L.T("فارسی", "English")
        XAML Attr="فارسی"       ->  Attr="{l:T 'فارسی', 'English'}"
        XAML <Run>فارسی</Run>   ->  <Run Text="{l:T 'فارسی', 'English'}" />  (inner text)

translations.tsv: one line per id:  <id>\t<english>   ("-" = leave the Persian, e.g. data or prompts).
For C#, <english> is the literal's inner source text (same escaping as the original, holes included).
"""
import json, os, re, sys

PERSIAN = re.compile(r'[؀-ۿ]')


def lex_cs(src):
    """Top-level string literals (start, end, prefix, text-without-holes, holes) of a C# file."""
    out = []
    i, n = 0, len(src)

    def read_string(i, top):
        # src[i] is at the prefix ($/@) or the opening quote; returns (end, record or None, inner literals)
        j = i
        prefix = ''
        while src[j] in '$@':
            prefix += src[j]; j += 1
        assert src[j] == '"'
        dollars = prefix.count('$')
        verbatim = '@' in prefix
        # raw string literal
        if src.startswith('"""', j):
            q = j
            while q < n and src[q] == '"': q += 1
            run = q - j
            k = src.find('"' * run, q)
            end = k + run
            text = src[q:k]
            return end, (i, end, prefix, text, []), []
        k = j + 1
        text = []
        holes = []
        inner = []
        while k < n:
            c = src[k]
            if verbatim:
                if c == '"':
                    if k + 1 < n and src[k + 1] == '"': text.append('""'); k += 2; continue
                    k += 1; break
            else:
                if c == '\\': text.append(src[k:k + 2]); k += 2; continue
                if c == '"': k += 1; break
                if c == '\n': raise ValueError('newline in string at %d' % k)
            if dollars and c == '{':
                if k + 1 < n and src[k + 1] == '{': text.append('{{'); k += 2; continue
                # a hole: an expression up to the matching brace
                depth = 1; h = k + 1
                while h < n and depth:
                    ch = src[h]
                    if ch in '$@"' and (ch == '"' or (h + 1 < n and src[h + 1] in '"$@')):
                        if ch == '"' or src[h:h + 2] in ('$"', '@"', '$@', '@$') or src.startswith('$$"', h):
                            e, rec, inn = read_string(h, False)
                            if rec: inner.append(rec)
                            inner.extend(inn)
                            h = e; continue
                    if ch == "'":
                        h = skip_char(h); continue
                    if ch == '{': depth += 1
                    elif ch == '}': depth -= 1
                    h += 1
                holes.append(src[k:h])
                text.append('{…}')
                k = h
                continue
            text.append(c); k += 1
        return k, (i, k, prefix, ''.join(text), holes), inner

    def skip_char(h):
        # src[h] == "'"
        k = h + 1
        while k < n:
            if src[k] == '\\': k += 2; continue
            if src[k] == "'": return k + 1
            k += 1
        return k

    while i < n:
        c = src[i]
        if src.startswith('//', i):
            e = src.find('\n', i); i = n if e < 0 else e; continue
        if src.startswith('/*', i):
            e = src.find('*/', i + 2); i = n if e < 0 else e + 2; continue
        if c == "'":
            i = skip_char(i); continue
        if c == '"' or (c in '$@' and i + 1 < n and (src[i + 1] == '"' or (src[i + 1] in '$@' and i + 2 < n and src[i + 2] in '"$'))):
            if c in '$@' and i > 0 and (src[i - 1].isalnum() or src[i - 1] == '_'):
                i += 1; continue
            end, rec, inner = read_string(i, True)
            if PERSIAN.search(rec[3]):
                out.append(rec)
            else:
                out.extend(r for r in inner if PERSIAN.search(r[3]))
            i = end
            continue
        i += 1
    return out


ATTR = re.compile(r'(?<![\w.:-])([A-Za-z_][\w.:]*)="([^"]*)"')
INNER = re.compile(r'>([^<>]*[؀-ۿ][^<>]*)<')


def lex_xaml(src):
    out = []
    for m in ATTR.finditer(src):
        v = m.group(2)
        if PERSIAN.search(v) and not v.lstrip().startswith('{'):
            out.append(('attr', m.start(2), m.end(2), m.group(1), v))
    # element text (outside comments)
    for m in INNER.finditer(src):
        before = src[:m.start()]
        if before.rfind('<!--') > before.rfind('-->'):
            continue
        out.append(('inner', m.start(1), m.end(1), '', m.group(1)))
    return out


def line_of(src, pos):
    return src.count('\n', 0, pos) + 1


def extract(root, outp):
    recs = []
    for dp, dn, fn in os.walk(root):
        parts = os.path.normpath(dp).split(os.sep)
        if 'bin' in parts or 'obj' in parts: continue
        for f in sorted(fn):
            p = os.path.join(dp, f)
            rel = os.path.relpath(p, root).replace('\\', '/')
            if f.endswith('.cs'):
                src = open(p, encoding='utf-8-sig').read()
                for (s, e, prefix, text, holes) in lex_cs(src):
                    ls = src.rfind('\n', 0, s) + 1; le = src.find('\n', s)
                    recs.append(dict(file=rel, kind='cs', start=s, end=e, line=line_of(src, s), lit=src[s:e],
                                     code=src[ls:le if le >= 0 else len(src)].strip()))
            elif f.endswith('.xaml'):
                src = open(p, encoding='utf-8-sig').read()
                for (kind, s, e, attr, v) in lex_xaml(src):
                    recs.append(dict(file=rel, kind='xaml-' + kind, attr=attr, start=s, end=e, line=line_of(src, s), lit=v))
    recs.sort(key=lambda r: (r['file'], r['start']))
    with open(outp, 'w', encoding='utf-8') as o:
        for i, r in enumerate(recs, 1):
            r['id'] = i
            o.write(json.dumps(r, ensure_ascii=False) + '\n')
    print(len(recs), 'literals')


def load(p):
    return [json.loads(l) for l in open(p, encoding='utf-8')]


def show(p, sub):
    for r in load(p):
        if sub not in r['file']: continue
        if r['kind'] == 'cs':
            code = r['code']
            if len(code) > 150: code = code[:150] + '…'
            print(f"{r['id']}\tL{r['line']}\t{r['lit']}\t// {code if code.strip() != r['lit'].strip() else ''}")
        else:
            print(f"{r['id']}\tL{r['line']}\t{r.get('attr') or 'text'}=\t{r['lit']}")


def xq(s):
    # inside {l:T '…', '…'}: escape backslash, quote and braces for the markup-extension parser
    return s.replace('\\', '\\\\').replace("'", "\\'").replace('{', '\\{').replace('}', '\\}')


def curl_quotes(body, interp):
    """English prose uses typographic quotes; a bare " would end a C# string (holes are left alone)."""
    out = []; depth = 0; openq = True; i = 0
    while i < len(body):
        c = body[i]
        if c == '\\': out.append(body[i:i + 2]); i += 2; continue
        if interp and c == '{':
            if body.startswith('{{', i) and depth == 0: out.append('{{'); i += 2; continue
            depth += 1
        elif interp and c == '}' and depth: depth -= 1
        elif c == '"' and depth == 0:
            out.append('“' if openq else '”'); openq = not openq; i += 1; continue
        out.append(c); i += 1
    return ''.join(out)


def apply(p, tsv):
    tr = {}
    for line in open(tsv, encoding='utf-8'):
        line = line.rstrip('\n')
        if not line.strip() or line.startswith('#'): continue
        k, _, v = line.partition('\t')
        tr[int(k)] = v
    by_file = {}
    for r in load(p):
        if r['id'] in tr and tr[r['id']] != '-':
            by_file.setdefault(r['file'], []).append(r)
    root = os.path.dirname(os.path.abspath(p)) if False else None
    base = os.environ.get('I18N_ROOT', '.')
    for f, rs in by_file.items():
        path = os.path.join(base, f)
        src = open(path, encoding='utf-8-sig').read()
        bom = open(path, 'rb').read(3) == b'\xef\xbb\xbf'
        for r in sorted(rs, key=lambda r: -r['start']):
            en = tr[r['id']]
            # editors trim trailing blanks in the TSV: mirror the Persian literal's trailing whitespace
            fa_text = r['lit'][r['lit'].index('"') + 1:-1] if r['kind'] == 'cs' else r['lit']
            tail = re.search(r'[  ]+$', fa_text)
            if tail and not en.endswith(tail.group(0)):
                en = en.rstrip(' ') + tail.group(0)
            if r['kind'] == 'cs':
                lit = src[r['start']:r['end']]
                assert lit == r['lit'], (f, r['id'], lit, r['lit'])
                prefix = lit[:lit.index('"')]
                if lit[len(prefix):].startswith('"""'):
                    raise SystemExit(f'raw literal {r["id"]} in {f}: do it by hand')
                if '@' not in prefix:
                    en = curl_quotes(en, '$' in prefix)
                new = f'L.T({lit}, {prefix}"{en}")'
            elif r['kind'] == 'xaml-attr':
                v = src[r['start']:r['end']]
                assert v == r['lit'], (f, r['id'])
                # the English is plain text: escape it for the XML attribute, then for the markup extension
                en_xml = re.sub(r'&(?!(amp|lt|gt|quot|apos|#x?[0-9A-Fa-f]+);)', '&amp;', en).replace('"', '&quot;').replace('<', '&lt;').replace('>', '&gt;')
                new = "{l:T '" + xq(v) + "', '" + xq(en_xml) + "'}"
            else:
                v = src[r['start']:r['end']]
                assert v == r['lit'], (f, r['id'])
                raise SystemExit(f'inner text {r["id"]} in {f} line {r["line"]}: do it by hand')
            src = src[:r['start']] + new + src[r['end']:]
        if f.endswith('.xaml') and 'xmlns:l=' not in src:
            src = re.sub(r'(xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml")',
                         r'\1\n        xmlns:l="clr-namespace:NavaPlayer.Services"', src, count=1)
        open(path, 'w', encoding='utf-8-sig' if bom else 'utf-8').write(src)
        print(f, len(rs))


if __name__ == '__main__':
    cmd = sys.argv[1]
    if cmd == 'extract': extract(sys.argv[2], sys.argv[3])
    elif cmd == 'show': show(sys.argv[2], sys.argv[3])
    elif cmd == 'apply': apply(sys.argv[2], sys.argv[3])
