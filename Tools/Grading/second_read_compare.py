"""Second read (check3): match each stored gold reading on the checked pages with the blind second read.
A match = the same value as printed (after decimal-comma fix) AND (the same from-to depths within 0.06, or a shared sample/hole token of 3+ characters).
python -I second_read_compare.py [round]   round 1: manifest.json + out/ -> matches.json; round 2: manifest2.json + out2/ -> matches2.json"""
import json,glob,re,os,pyodbc,collections,sys
D='D:/OreBrain-reports/check3/'; R=sys.argv[1] if len(sys.argv)>1 else '1'; X='' if R=='1' else R
man={os.path.basename(m['png']):m for m in json.load(open(D+f'manifest{X}.json')) if m['png']}
reads={}
for f in glob.glob(D+f'out{X}/batch*.json'):
    for x in json.load(open(f,encoding='utf-8')): reads[os.path.basename(x['image'])]=x.get('results') or []
def num(v):
    v=str(v or '').strip().lower().replace(' ','')
    v=re.sub(r'^(\d+),(\d{1,3})$',r'\1.\2',v)
    if re.match(r'^(<|nil|tr|trace|n\.?d)',v): return ('lt',re.sub(r'[^\d.]','',v))
    m=re.search(r'\d*\.?\d+',v.replace(',','')); return ('n',float(m.group())) if m else None
def toks(*s): return {t for x in s for t in re.findall(r'[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*',str(x or '').upper()) if len(t)>=3 and not t.isalpha()}
def depth(v):
    try: return float(str(v).replace(',','.'))
    except: return None
db=pyodbc.connect('DRIVER={ODBC Driver 17 for SQL Server};SERVER=.;DATABASE=orebrain_dev;Trusted_Connection=yes')
have={(c['report'],c['page'],c['name'],c['was']) for c in json.load(open('C:/Users/robinsong/Documents/Visual Studio Claude/orebrain.ca/Site/Data/Seed/checked-values.json',encoding='utf-8'))}
new=[];stat=collections.Counter();pages_ok=collections.Counter()
for img,m in man.items():
    if img not in reads: stat['page not read']+=1; continue
    second=reads[img]
    rows=db.execute("select f.Name,f.Data from Facts f join SourceDocs d on d.Id=f.SourceDocId where f.Kind='assay' and d.TechId=? and f.PageNo=? and f.Run not like '%script%'",m['doc'],m['page']).fetchall()
    seen=set()
    for name,data in rows:
        dj=json.loads(data)
        if str(dj.get('element','')).lower() not in ('au','gold'): continue
        raw=str(dj.get('value','')); nm=name if name is not None else (dj.get('hole_or_sample') or '')
        key=(m['doc'],m['page'],nm,raw)
        if key in seen: continue
        seen.add(key); stat['stored readings']+=1
        if key in have: stat['already checked']+=1; continue
        v=num(raw)
        if v is None: stat['no value']+=1; continue
        fa,fb=depth(dj.get('from')),depth(dj.get('to'))
        ok=False
        for r in second:
            if num(r.get('value'))!=v: continue
            ra,rb=depth(r.get('from')),depth(r.get('to'))
            same_depth=None not in (fa,fb,ra,rb) and abs(fa-ra)<.06 and abs(fb-rb)<.06
            same_name=bool(toks(nm,dj.get('hole_or_sample'))&toks(r.get('sample'),r.get('hole'),re.sub(r'(?i)\b(oz|ppb|ppm|g/t)\S*\s*[\d.]+','',r.get('note') or '')))
            if r.get('unclear') and not same_name: continue   # an 'unclear' row counts only when value and sample/hole name both agree
            if same_depth or same_name: ok=True; break
        if ok: new.append({'report':m['doc'],'page':m['page'],'name':nm,'was':raw,'note':'Second read 2026-12-25 (check3): matched a blind re-read of the page image.'}); stat['matched']+=1; pages_ok[img]+=1
        else: stat['not matched']+=1
json.dump(new,open(D+f'matches{X}.json','w',encoding='utf-8'),indent=1,ensure_ascii=False)
print(dict(stat)); print('pages with at least one match',len(pages_ok),'of',len(man))
