"""Adds ontario-manifest-06.csv (the rest download, run beside the drilling one) to ontario-manifest.csv, then renames it *-merged.csv.
   python -I merge_manifest_06.py <Knowledge Base\\data folder>     Run only when neither download is running. Rows already present are skipped."""
import csv, os, sys
kb = sys.argv[1]
main, extra = os.path.join(kb, 'ontario-manifest.csv'), os.path.join(kb, 'ontario-manifest-06.csv')
if not os.path.exists(extra): sys.exit('nothing to merge')
have = {tuple(r) for r in csv.reader(open(main, encoding='utf-8'))}
rows = list(csv.reader(open(extra, encoding='utf-8')))
head, rows = rows[0], [r for r in rows[1:] if tuple(r) not in have]
assert head == next(csv.reader(open(main, encoding='utf-8'))), 'manifest columns differ'
with open(main, 'a', newline='', encoding='utf-8') as f: csv.writer(f).writerows(rows)
os.replace(extra, extra.replace('.csv', '-merged.csv'))
print(f'merged {len(rows)} rows')
