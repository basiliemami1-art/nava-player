"""
List Persian text that is not inside a translation call (the English UI would still show it).

  python leftover.py <src-root>

C#: a Persian literal must be the first argument of L.T(...). XAML: Persian must sit inside {l:T '…', '…'}.
Lines with `// i18n-ok` (data, regexes, prompts handled elsewhere) are skipped.
"""
import os, re, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from i18n import lex_cs, PERSIAN

root = sys.argv[1]
count = 0
for dp, dn, fn in os.walk(root):
    parts = os.path.normpath(dp).split(os.sep)
    if 'bin' in parts or 'obj' in parts: continue
    for f in sorted(fn):
        p = os.path.join(dp, f)
        rel = os.path.relpath(p, root).replace('\\', '/')
        if f.endswith('.cs'):
            src = open(p, encoding='utf-8-sig').read()
            for (s, e, prefix, text, holes) in lex_cs(src):
                if src[:s].rstrip().endswith('L.T('): continue
                ls = src.rfind('\n', 0, s) + 1; le = src.find('\n', s)
                line = src[ls:le if le >= 0 else len(src)]
                if 'i18n-ok' in line: continue
                count += 1
                print(f'{rel}:{src.count(chr(10), 0, s) + 1}: {src[s:e][:110]}')
        elif f.endswith('.xaml'):
            src = open(p, encoding='utf-8-sig').read()
            clean = re.sub(r"\{l:T '(?:[^'\\]|\\.)*'", '', src)
            clean = re.sub(r'<!--.*?-->', '', clean, flags=re.S)
            for i, line in enumerate(clean.split('\n'), 1):
                if PERSIAN.search(line) and 'i18n-ok' not in line:
                    count += 1
                    print(f'{rel}:{i}: {line.strip()[:110]}')
print(count, 'left')
