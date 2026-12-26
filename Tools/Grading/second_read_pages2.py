import gzip,json,re,os,glob,collections,pyodbc,pymupdf
pymupdf.TOOLS.mupdf_display_errors(False)
S='C:/Users/robinsong/AppData/Local/Temp/claude/s/535541870939/scratchpad/'; OUT='D:/OreBrain-reports/check3/'
a=json.load(gzip.open(S+'grading-normal-1225b.json.gz')); b=json.load(gzip.open(S+'grading-checkedonly-1225b.json.gz'))
gi=a['Keys'].index('grade'); B={s['Id']:s for s in b['Spots']}
todo=[s for s in a['Spots'] if s['V'][gi]>=0 and (B[s['Id']]['V'][gi]<0 or abs(B[s['Id']]['V'][gi]-s['V'][gi])>1e-9)]
print(len(todo),'showings')
read={(m['doc'],m['page']) for m in json.load(open(OUT+'manifest.json'))}
db=pyodbc.connect('DRIVER={ODBC Driver 17 for SQL Server};SERVER=.;DATABASE=orebrain_dev;Trusted_Connection=yes')
need=collections.defaultdict(set); nohole=0
for s in todo:
    doc=s['Report']+('' if s.get('Part',1)==1 else f"-{s['Part']}")
    m=re.search(r'along hole (.+?), from',s['Why'][gi])
    if not m: nohole+=1; continue
    hole=m.group(1).strip()
    rows=db.execute("select distinct f.PageNo from Facts f join SourceDocs d on d.Id=f.SourceDocId where f.Kind='assay' and d.TechId=? and f.Run not like '%script%' and (f.Name like ? or f.Data like ?)",doc,f'%{hole}%',f'%{hole}%').fetchall()
    for (pg,) in rows:
        if (doc,pg) not in read: need[(doc,pg)].add(s['Id'])
print('no hole name',nohole,'| new pages',len(need))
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
            g=D[pg-1]; z=min(1800/max(g.rect.width,g.rect.height),4); png=f'{OUT}img2/{doc}-p{pg}.png'
            g.get_pixmap(matrix=pymupdf.Matrix(z,z)).save(png); man.append({'doc':doc,'page':pg,'png':png,'pdf':p,'spots':sorted(ids)}); ok=True; break
        except Exception: pass
    if not ok: miss+=1
json.dump(man,open(OUT+'manifest2.json','w'),indent=1); print('rendered',len(man),'missing',miss)
