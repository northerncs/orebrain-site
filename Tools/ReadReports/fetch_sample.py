# Picks 20 belt reports across the decades (drilling first) and downloads the province's free PDFs; then scan-vs-text per page.
import csv,random,re,os,sys,time,html,urllib.request,warnings
warnings.filterwarnings('ignore'); import pymupdf
random.seed(20); fails=0; import urllib.parse, urllib.error
src,outdir,outcsv=sys.argv[1:4]; os.makedirs(outdir,exist_ok=True)
rows=[r for r in csv.DictReader(open(src,encoding='utf-8')) if r['pages'].isdigit() and 5<=int(r['pages'])<=40 and int(r['report_kb'])<60000 and r['reports']=='1']
def era(r):
    y=int(r['year']) if r['year'].isdigit() else 0
    return 'undated' if not y else 'pre1960' if y<1960 else '1960-79' if y<1980 else '1980s' if y<1990 else '1990s' if y<2000 else '2000s' if y<2010 else '2010+'
want={'pre1960':3,'1960-79':4,'1980s':4,'1990s':3,'2000s':2,'2010+':3,'undated':1}
UA={'User-Agent':'Mozilla/5.0 (research; small sample)'}
def get(u): return urllib.request.urlopen(urllib.request.Request(u,headers=UA),timeout=180).read()
pymupdf.TOOLS.mupdf_display_errors(False)
out=csv.writer(open(outcsv,'w',newline='',encoding='utf-8')); out.writerow(['tech_id','year','era','township','work','pdf_pages','mb','scanned_pages','scan_with_ocr_text','text_pages','blank_pages','kind'])
for e,n in want.items():
    c=[r for r in rows if era(r)==e]; random.shuffle(c); c.sort(key=lambda r:'Drilling' not in r['work']); got=0
    for r in c:
        if got==n: break
        t=r['tech_id']
        if not re.fullmatch(r'[A-Za-z0-9]+',t): continue
        p=f'{outdir}/{t}.pdf'
        try:
            if not os.path.exists(p):
                h=get(f'https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/{t}.html').decode('utf-8','replace')
                m=re.search(r'/mndmfiles/afri/data/imaging/([^"/]+/[^"/]+)\.pdf"',h,re.I)
                if not m: print('no pdf link',t); continue
                b=None; time.sleep(1)
                for ext in ('.Pdf','.pdf','.PDF'):
                    try: b=get('https://prd-0420-geoontario-0000-blob-cge0eud7azhvfsf7.z01.azurefd.net/lrc-geology-documents/assessment/'+urllib.parse.quote(html.unescape(m[1]))+ext); break
                    except urllib.error.HTTPError as x: code=x.code; time.sleep(.5)
                if b is None:
                    print('skip',t,code); fails+=1
                    if fails>=12: sys.exit('too many failures, stopping')
                    continue
                if b[:5]!=b'%PDF-': print('not a pdf',t); continue
                open(p,'wb').write(b); time.sleep(1)
            d=pymupdf.open(p)
        except Exception as x: print('skip',t,x); continue
        sc=ocr=tx=bl=0
        for pg in d:
            txt=len(pg.get_text().strip()); A=abs(pg.rect) or 1
            cov=max([abs(pymupdf.Rect(i['bbox'])&pg.rect)/A for i in pg.get_image_info()] or [0])
            if cov>.6: 
                if txt>50: ocr+=1
                else: sc+=1
            elif txt>50 or pg.get_drawings(): tx+=1
            else: bl+=1
        k='scan' if sc+ocr>.8*len(d) else 'text' if tx>.8*len(d) else 'mixed'
        out.writerow([t,r['year'],e,r['township'],r['work'],len(d),round(os.path.getsize(p)/1e6,1),sc,ocr,tx,bl,k]); got+=1
