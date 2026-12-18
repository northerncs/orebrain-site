"""Makes one small copy of a big PDF per part. Pages outside the part are blank, so page numbers stay the same as in the original.
   python split_big.py <file.pdf> <new folder> [first last]      (default: every 60 pages)   Copies go in <new folder>/pAAA-BBB/<id>.pdf"""
import os, sys, pymupdf
f, out = sys.argv[1:3]; d = pymupdf.open(f); n = len(d)
parts = [(int(sys.argv[3]), int(sys.argv[4]))] if len(sys.argv) > 4 else [(a, min(a + 59, n)) for a in range(1, n + 1, 60)]
for a, b in parts:
    o = pymupdf.open()
    for _ in range(a - 1): o.new_page(width=100, height=100)
    o.insert_pdf(d, from_page=a - 1, to_page=b - 1)
    for _ in range(n - b): o.new_page(width=100, height=100)
    p = f'{out}/p{a:03}-{b:03}'; os.makedirs(p, exist_ok=True); p += '/' + os.path.basename(f); o.save(p, garbage=3); print(p, len(o), 'pages', round(os.path.getsize(p) / 1e6), 'MB')
