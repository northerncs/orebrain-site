"""Mechanical check of the cards: every report present, every cited page was really given to the reader, every number in a card is on a cited page.
   python check_cards.py <trial folder>     (the folder holding in/ and out/)"""
import collections, glob, json, os, re, sys
sys.stdout.reconfigure(encoding='utf-8'); o = sys.argv[1]
man = {m['report']: m for m in json.load(open(o + '/in/_list.json', encoding='utf-8'))}; cards = {}; tp = o + '/in/_text.json'; T = json.load(open(tp, encoding='utf-8')) if os.path.exists(tp) else None
for f in sorted(glob.glob(o + '/out/batch*.json')):
    for c in json.load(open(f, encoding='utf-8')): cards[c['report']] = c
F = 'summary done_by where when looking_for work_done found recommended why_stopped'.split()
print(len(cards), 'cards; missing', set(man) - set(cards), 'extra', set(cards) - set(man)); print('quality', collections.Counter(c['quality'] for c in cards.values()))
badp = []; nocite = []; numbad = []; ns = collections.Counter(); nn = 0
for t, c in cards.items():
    m = man[t]; given = {(a, b) for a, b in m['read']}; img = {(a, b) for a, b, _ in m.get('img', [])}; text = {}
    if T: text = {p: re.sub(r'[\s,]', '', T.get(f'{p[0]}|{p[1]}', '')) for p in given}
    elif m['mode'] == 'text':
        for a, b, s in re.findall(r'===== (\S+) page (\d+) =====\n(.*?)(?=\n===== |\Z)', open(f'{o}/in/{t}.txt', encoding='utf-8').read(), re.S): text[(a, int(b))] = re.sub(r'[\s,]', '', s)
    for k in F:
        v = c.get(k) or {}; val = str(v.get('value', '')); pg = [(a, int(b)) for p in v.get('pages', []) for a, b in re.findall(r'(\S+\.pdf)\D*(\d+)', str(p))]
        if val.lower().startswith('not stated'): ns[k] += 1; continue
        if not pg: nocite.append((t, k))
        badp += [(t, k, p) for p in pg if p not in given]
        if text:
            for x in re.findall(r'\d[\d,]*\.?\d*', val):
                y = x.replace(',', '').rstrip('.')
                if len(y) < 2: continue
                nn += 1
                if not any(y in text.get(p, '') for p in pg): numbad.append((t, k, x, 'read from an image' if any(p in img for p in pg) else 'elsewhere in given pages' if any(y in s for s in text.values()) else 'NOT FOUND'))
print('not mineral', [t for t, c in cards.items() if c.get('topic', 'mineral') != 'mineral']); print('not stated', dict(ns)); print('no citation', nocite); print('page not given', badp); print('numbers', nn, 'not in the scanned text of the cited page', len(numbad), dict(collections.Counter(x[3] for x in numbad))); [print(' ', *x) for x in numbad]
