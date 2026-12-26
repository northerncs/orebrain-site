"""Round 3: for showings still missing or different in the checked-only grade, find every page (in ANY report) with gold readings for
the best hole that overlap the best interval (depths in m or ft), skip pages already read, draw them."""
import gzip,json,re,os,glob,collections,pyodbc,pymupdf
pymupdf.TOOLS.mupdf_display_errors(False)
S='C:/Users/robinsong/AppData/Local/Temp/claude/s/535541870939/scratchpad/'; OUT='D:/OreBrain-reports/check3/'
a=json.load(gzip.open(S+'grading-normal-1225c.json.gz')); b=json.load(gzip.open(S+'grading-checkedonly-1225c.json.gz'))
gi=a['Keys'].index('grade'); B={s['Id']:s for s in b['Spots']}
todo=[s for s in a['Spots'] if s['V'][gi]>=0 and (B[s['Id']]['V'][gi]<0 or abs(B[s['Id']]['V'][gi]-s['V'][gi])>1e-9)]
read={(m['doc'],m['page']) for f in ('manifest.json','manifest2.json') for m in json.load(open(OUT+f))}
db=pyodbc.connect('DRIVER={ODBC Driver 17 for SQL Server};SERVER=.;DATABASE=orebrain_dev;Trusted_Connection=yes')
need=collections.defaultdict(set); nohit=[]
for s in todo:
    m=re.search(r'over ([\d.]+) m along hole (.+?), from ([\d.]+) m',s['Why'][gi])
    if not m: nohit.append(s['Id']); continue
    L,h,F=float(m.group(1)),m.group(2).strip(),float(m.group(3)); T=F+L
    rows=db.execute("""select d.TechId,f.PageNo,try_cast(json_value(f.Data,'$.from') as float),try_cast(json_value(f.Data,'$.to') as float)
      from Facts f join SourceDocs d on d.Id=f.SourceDocId where f.Kind='assay' and f.Run not like '%script%'
      and (f.Name like ? or json_value(f.Data,'$.hole_or_sample') like ?) and json_value(f.Data,'$.element') in ('Au','au','Gold','gold')""",f'%{h}%',f'%{h}%').fetchall()
    hit=0
    for doc,pg,fa,fb in rows:
        if fa is None or fb is None: continue
        if any(fa<T*k+0.05 and fb>F*k-0.05 for k in (1,3.28084)):
            hit+=1
            if (doc,pg) not in read: need[(doc,pg)].add(s['Id'])
    if not hit: nohit.append(s['Id'])
print(len(todo),'showings | no overlapping rows found',len(nohit),'| new pages',len(need))
idx=collections.defaultdict(list)
for root in ('D:/OreBrain-reports','C:/Users/robinsong/Documents/Visual Studio Claude/orebrain.ca/Site/App_Data'):
    for p in glob.glob(root+'/**/*.pdf',recursive=True): idx[os.path.basename(p)[:-4]].append(p)
man=[];miss=0
for (doc,pg),ids in sorted(need.items()):
    ok=False
    for p in sorted(idx.get(doc,[]),key=lambda p:-os.path.getsize(p)):
        try:
            D=pymupdf.open(p)
            if pg<1 or pg>len(D): continue
            g=D[pg-1]; z=min(1800/max(g.rect.width,g.rect.height),4); png=f'{OUT}img3/{doc}-p{pg}.png'
            g.get_pixmap(matrix=pymupdf.Matrix(z,z)).save(png); man.append({'doc':doc,'page':pg,'png':png,'pdf':p,'spots':sorted(ids)}); ok=True; break
        except Exception: pass
    if not ok: miss+=1
json.dump(man,open(OUT+'manifest3.json','w'),indent=1); json.dump(nohit,open(OUT+'nohit3.json','w')); print('rendered',len(man),'missing pdf',miss)
