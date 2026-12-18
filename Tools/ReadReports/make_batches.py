"""Lists the PDFs a run has not read yet, in batches of about 55 pages: one batch = one reader.
   python make_batches.py <pdf folder> <output folder> [pages per batch]"""
import glob, os, sys, warnings
warnings.filterwarnings('ignore'); import pymupdf
pdfs, out = sys.argv[1:3]; size = int(sys.argv[3]) if len(sys.argv) > 3 else 55
todo = [(len(pymupdf.open(f)), os.path.basename(f)) for f in glob.glob(pdfs + '/*.pdf') if not os.path.exists(os.path.join(out, os.path.basename(f)[:-4] + '.json'))]
b = []
for n, f in sorted(todo, reverse=True):
    x = next((x for x in b if x[0] + n <= size), None)
    if x: x[0] += n; x[1].append(f'{f} ({n})')
    else: b.append([n, [f'{f} ({n})']])
for i, (n, fs) in enumerate(b, 1): print(f'batch {i}: {n} pages: ' + ', '.join(fs))
print(f'{len(todo)} files, {sum(t[0] for t in todo)} pages to read')
