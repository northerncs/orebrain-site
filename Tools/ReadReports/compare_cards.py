"""Two runs of the cards side by side.   python compare_cards.py <old trial> <new trial> <field>"""
import glob, json, sys
sys.stdout.reconfigure(encoding='utf-8'); a, b, k = sys.argv[1:4]
R = lambda o: {c['report']: c for f in sorted(glob.glob(o + '/out/batch*.json')) for c in json.load(open(f, encoding='utf-8'))}; A, B = R(a), R(b)
for t in B:
    x, y = A[t][k]['value'], B[t][k]['value']
    if not (x.lower().startswith('not stated') and y.lower().startswith('not stated')): print(f"{t}\n  OLD {x} {A[t][k]['pages']}\n  NEW {y} {B[t][k]['pages']}")
