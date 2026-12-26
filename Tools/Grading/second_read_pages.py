import gzip,json,os,glob,collections,pymupdf,sys
pymupdf.TOOLS.mupdf_display_errors(False)
G='C:/Users/robinsong/Documents/Visual Studio Claude/orebrain.ca/Site/App_Data/grading.json.gz'; OUT='D:/OreBrain-reports/check3/'
d=json.load(gzip.open(G)); gi=d['Keys'].index('grade')
spots=[s for s in d['Spots'] if s['V'][gi]>=0]
need=collections.defaultdict(list)
for s in spots:
    doc=s['Report']+('' if s.get('Part',1)==1 else f"-{s['Part']}"); need[(doc,s['Page'])].append(s['Id'])
idx=collections.defaultdict(list)
for root in ('D:/OreBrain-reports','C:/Users/robinsong/Documents/Visual Studio Claude/orebrain.ca/Site/App_Data'):
    for p in glob.glob(root+'/**/*.pdf',recursive=True):
        idx[os.path.basename(p)[:-4]].append(p)
print(len(idx),'pdf names indexed')
done=miss=0; man=[]
for (doc,pg),ids in sorted(need.items()):
    cands=sorted(idx.get(doc,[]),key=lambda p:-os.path.getsize(p))
    ok=False
    for p in cands:
        try:
            D=pymupdf.open(p)
            if pg<1 or pg>len(D): continue
            g=D[pg-1]; z=min(1800/max(g.rect.width,g.rect.height),4)
            png=f'{OUT}img/{doc}-p{pg}.png'; g.get_pixmap(matrix=pymupdf.Matrix(z,z)).save(png)
            man.append({'doc':doc,'page':pg,'png':png,'pdf':p,'spots':ids}); ok=True; done+=1; break
        except Exception as e: pass
    if not ok: miss+=1; man.append({'doc':doc,'page':pg,'png':None,'spots':ids})
json.dump(man,open(OUT+'manifest.json','w'),indent=1); print('rendered',done,'missing',miss)
