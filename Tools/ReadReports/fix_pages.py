"""Corrects wrong page numbers on assays, using the PDF's own text. Run it before load_reads.py; safe to repeat.
   python fix_pages.py <reads folder> <pdf folder> [--write]      Without --write it only lists what it would change.
A page's assays are moved only when at least 70% of their from/to depths are printed on one page within 3 of the cited page and at most 30% on
the cited page itself, and only when the values are not better matched on the cited page (a lab certificate has no depths: the reader borrows them
from a summary table). Scans with no text layer, and assays without two decimal depths, can't be tested this way. The old page goes in the note."""
import collections, glob, json, os, re, sys, pymupdf
reads, pdfs = sys.argv[1:3]; write = '--write' in sys.argv; pymupdf.TOOLS.mupdf_display_errors(False); cache = {}
def text(t, p):
    if t not in cache: cache.clear(); cache[t] = [g.get_text() for g in pymupdf.open(f'{pdfs}/{t}.pdf')]
    return cache[t][p - 1] if 1 <= p <= len(cache[t]) else ''
dec = lambda v: bool(re.fullmatch(r'\d+\.\d+', str(v))); tested = moved = 0
for f in sorted(glob.glob(reads + '/*.json')):
    t = os.path.basename(f)[:-5].split('__')[0]
    if not os.path.exists(f'{pdfs}/{t}.pdf'): continue
    j = json.load(open(f, encoding='utf-8')); groups = collections.defaultdict(list); changed = False
    for a in j.get('assays') or []: groups[a.get('page')].append(a)
    for p, v in groups.items():
        k = [(str(a.get('from')), str(a.get('to'))) for a in v if dec(a.get('from')) and dec(a.get('to'))]
        if len(k) < 2 or not isinstance(p, int): continue
        tested += len(k); s = {q: sum(x in text(t, q) and y in text(t, q) for x, y in k) for q in range(p - 3, p + 4)}
        best = max(s, key=lambda q: (s[q], -abs(q - p)))
        if best == p or s[best] < .7 * len(k) or s[p] > .3 * len(k): continue
        w = lambda q: sum(str(a.get('value')) in text(t, q).split() for a in v if len(str(a.get('value'))) > 1)
        if w(p) > w(best): continue
        print(os.path.basename(f), f'page {p} -> {best}', len(v), 'assays'); moved += len(v); changed = True
        for a in v: a['page'] = best; a['note'] = ((a.get('note') or '') + f' [page corrected from {p}]').strip()
    if changed and write: json.dump(j, open(f, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
print(tested, 'values tested,', moved, 'moved' if write else 'would move')
