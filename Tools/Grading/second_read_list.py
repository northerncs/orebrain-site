import gzip,json,re,glob,os,pyodbc
S='C:/Users/robinsong/AppData/Local/Temp/claude/s/535541870939/scratchpad/'; D='D:/OreBrain-reports/check3/'
a=json.load(gzip.open(S+'grading-normal-1226.json.gz')); b=json.load(gzip.open(S+'grading-checkedonly-1225h.json.gz'))
gi=a['Keys'].index('grade'); B={s['Id']:s for s in b['Spots']}
miss=[s for s in a['Spots'] if s['V'][gi]>=0 and B[s['Id']]['V'][gi]<0]
reads={}
for f in glob.glob(D+'out*/batch*.json'):
    for x in json.load(open(f,encoding='utf-8')): reads.setdefault(os.path.basename(x['image'])[:-4],[]).extend(x.get('results') or [])
imgs={os.path.basename(p)[:-4]:p for p in glob.glob(D+'img*/*.png')}
db=pyodbc.connect('DRIVER={ODBC Driver 17 for SQL Server};SERVER=.;DATABASE=orebrain_dev;Trusted_Connection=yes')
chk={(c['report'],c['page'],c['name'],c['was']) for c in json.load(open('C:/Users/robinsong/Documents/Visual Studio Claude/orebrain.ca/Site/Data/Seed/checked-values.json',encoding='utf-8'))}
out=[];seen=set()
for s in miss:
    w=s['Why'][gi]; m=re.search(r'([\d.]+) g/t gold over ([\d.]+) m along hole (.+?), from ([\d.]+) m',w)
    doc=s['Report']+('' if s.get('Part',1)==1 else f"-{s['Part']}"); pg=s['Page']
    if (doc,pg,w) in seen: continue
    seen.add((doc,pg,w))
    h,F,L=m.group(3).strip(),float(m.group(4)),float(m.group(2)); T=F+L
    rows=db.execute("select f.Name,f.Data from Facts f join SourceDocs d on d.Id=f.SourceDocId where f.Kind='assay' and d.TechId=? and f.PageNo=? and f.Run not like '%script%'",doc,pg).fetchall()
    cand=[]
    for nm,dj in rows:
        d=json.loads(dj)
        if str(d.get('element','')).lower() not in('au','gold'): continue
        nm=nm or d.get('hole_or_sample') or ''
        if h.upper() not in nm.upper(): continue
        try: fa,fb=float(d['from']),float(d['to'])
        except: continue
        k=0.3048 if str(d.get('interval_unit','')).lower().startswith('f') else 1
        if fa*k<T-.05 and fb*k>F+.05:
            try: v=float(re.sub(r'[^\d.]','',str(d['value'])) or 'x')
            except: continue
            cand.append((v,nm,str(d['value']),d.get('unit'),fa,fb,d.get('interval_unit'),(doc,pg,nm,str(d['value'])) in chk))
    top=max(cand,default=None)
    sec=[]
    if top:
        tk=set(re.findall(r'\d{3,}',top[1]))
        for r in reads.get(f'{doc}-p{pg}',[]):
            rt=set(re.findall(r'\d{3,}',(r.get('sample') or '')+' '+(r.get('hole') or '')))
            try: same=abs(float(r.get('from'))-top[4])<.06
            except: same=False
            if (tk&rt and tk-set(re.findall(r'\d{3,}',h))) or same: sec.append(f"{r.get('value')} {r.get('unit') or ''}{' (unclear)' if r.get('unclear') else ''}{' (repeat)' if 'repeat' in (r.get('note') or '') else ''}".strip())
    out.append({'spot':s.get('Name') or s['Id'],'grade':w.split(' AI-read')[0],'doc':doc,'page':pg,'img':imgs.get(f'{doc}-p{pg}'),
      'sample':top[1] if top else None,'ours':f"{top[2]} {top[3] or ''}".strip() if top else None,'depth':f"{top[4]}-{top[5]} {top[6] or ''}" if top else None,
      'topChecked':top[7] if top else None,'second':sec,'rowsInInterval':len(cand)})
json.dump(out,open(D+'list56.json','w',encoding='utf-8'),indent=1,ensure_ascii=False)
import collections
print(len(out),'items'); print(collections.Counter(('no top' if not o['sample'] else 'top checked' if o['topChecked'] else 'second agrees?' if any(o['ours'].split()[0]==x.split()[0] for x in o['second']) else 'differs' if o['second'] else 'not found in 2nd read') for o in out))
for o in out[:8]: print(o['doc'],o['page'],o['sample'],o['ours'],o['second'][:3],o['topChecked'])
