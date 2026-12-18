"""Compares two readers' JSON for the same files: counts, and how well the assays agree (same page, interval, element -> same value).
   python compare.py <folder A> <folder B>"""
import json, glob, os, re, sys
def num(v):
    s=str(v if v is not None else '').strip().lower().replace(',','')
    if s in('tr','trace','tr.'): return 'tr'
    m=re.search(r'\d*\.?\d+',s); return (('<' if '<' in s else '')+str(float(m[0]))) if m else s
def el(e): e=(e or '').lower(); return 'au' if 'gold' in e or e=='au' else e[:12]
def rows(j):
    d={}
    for a in j.get('assays') or []: d.setdefault((a.get('page'),num(a.get('from')),num(a.get('to')),el(a.get('element')),re.sub(r'\W','',str(a.get('hole_or_sample') or ''))[-5:] if a.get('from') is None else ''),[]).append(num(a.get('value')))
    return d
A,B=sys.argv[1:3]; T=[0]*7
print('file            holes A/B  assays A/B  matched  same value')
for f in sorted(glob.glob(A+'/*.json')):
    t=os.path.basename(f); a=json.load(open(f,encoding='utf-8')); b=json.load(open(os.path.join(B,t),encoding='utf-8'))
    ra,rb=rows(a),rows(b); k=set(ra)&set(rb); same=sum(sorted(ra[x])==sorted(rb[x]) for x in k)
    r=[len(a['holes']),len(b['holes']),len(a['assays']),len(b['assays']),len(k),same]
    print(f'{t[:-5]:15} {r[0]:3}/{r[1]:<3}   {r[2]:4}/{r[3]:<4}  {r[4]:4}  {r[5]:4}')
    for i,x in enumerate(r): T[i]+=x
    if '-v' in sys.argv:
        for x in sorted(k,key=str):
            if sorted(ra[x])!=sorted(rb[x]): print('    differ',x,ra[x],rb[x])
print('total',T[:6])
