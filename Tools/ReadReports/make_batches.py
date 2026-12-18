"""Puts the PDFs (long ones in parts) a run has not read yet into batches of about 60 pages: one batch = one reader, one file each in <out>/../batches.
   python make_batches.py <pdf folder> <output folder> [pages per batch]"""
import glob, os, sys, warnings
warnings.filterwarnings('ignore'); import pymupdf
pdfs, out = sys.argv[1:3]; size = int(sys.argv[3]) if len(sys.argv) > 3 else 60
todo = []
for f in glob.glob(pdfs + '/*.pdf'):
    t = os.path.basename(f)[:-4]; n = len(pymupdf.open(f))
    if n <= size * 1.2: parts = [(n, f'{t}.pdf (all {n} pages)', t)]
    else: parts = [(min(a + size - 1, n) - a + 1, f'{t}.pdf pages {a}-{min(a + size - 1, n)} (file has {n})', f'{t}__p{a:03}-{min(a + size - 1, n):03}') for a in range(1, n + 1, size)]
    todo += [p for p in parts if not os.path.exists(f'{out}/{p[2]}.json')]
b = []
for n, f, _ in sorted(todo, reverse=True):
    x = next((x for x in b if x[0] + n <= size * 1.1), None)
    if x: x[0] += n; x[1].append(f)
    else: b.append([n, [f]])
d = os.path.join(os.path.dirname(os.path.abspath(out)), 'batches'); os.makedirs(d, exist_ok=True); os.makedirs(out, exist_ok=True)
for o in glob.glob(d + '/*.txt'): os.remove(o)
for i, (n, fs) in enumerate(b, 1):
    open(f'{d}/{i:02}.txt', 'w', encoding='utf-8').write(f'PDF folder: {os.path.abspath(pdfs)}\nOutput folder: {os.path.abspath(out)}\nModel label: {os.path.basename(out)}\nFiles:\n' + '\n'.join(fs) + '\n')
    print(f'{i:02}: {n} pages, {len(fs)} files')
print(len(todo), 'files or parts,', sum(t[0] for t in todo), 'pages to read')
