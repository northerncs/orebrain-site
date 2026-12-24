"""Builds a stand-alone map page (one HTML file, Leaflet + OpenStreetMap from the web) from tag_metals.py's output: one dot a report, coloured by its main metal.
   python make_metal_map.py <tags.json> <out.html> [card folder ...]   (card folders = summary runs holding out/batch*.json; a later folder wins for the same report)
Local page for Graham, not part of the website. People are never named: "Performed for" that does not read as a company shows as "an individual"."""
import json, os, re, sys
rows = json.load(open(sys.argv[1], encoding='utf-8')); import glob; CARDS = {}
for o in sys.argv[3:]:
    for f in sorted(glob.glob(o + '/out/batch*.json')):
        for c in json.load(open(f, encoding='utf-8')): CARDS[c['report']] = c
def card(t):
    c = CARDS.get(t)
    if not c: return 0
    v = lambda k: [str((c.get(k) or {}).get('value', '')), re.sub(r'\b' + re.escape(t) + r'\.pdf\s*', '', ', '.join(map(str, (c.get(k) or {}).get('pages', []))))]
    return [v('summary'), v('found'), v('recommended'), c.get('quality', ''), c.get('doubts', '') or '', c.get('topic', 'mineral')]
CO = re.compile(r'\b(ltd|limited|inc|incorporated|corp|corporation|co|company|mines?|mining|resources?|exploration|explorations|minerals?|metals?|gold|ventures?|capital|'
                r'holdings?|group|enterprises?|syndicate|partnership|lp|plc|ontario|canada|canadian|international|developments?|industries|energy|uranium|nickel|copper|diamonds?)\b', re.I)
def firm(s):
    if not s: return ''
    parts = [p.strip() for p in re.split(r'[/;]|\band\b', s) if CO.search(p)]
    return ', '.join(parts) if parts else 'an individual'
COL = {'Gold': '#d4a017', 'Copper': '#c0582b', 'Nickel': '#2e8b57', 'Zinc': '#6a5acd', 'Lead': '#708090', 'Silver': '#9aa5b1', 'PGE': '#1f77b4', 'Uranium': '#9acd32',
       'Lithium': '#e377c2', 'Cobalt': '#0047ab', 'Molybdenum': '#8c564b', 'Iron': '#8b0000', 'Diamonds': '#17becf', 'Graphite': '#333333', 'Rare earths': '#ff7f0e',
       'Chromium': '#556b2f', 'Tungsten': '#bc8f8f', 'Titanium-vanadium': '#4b0082', 'Other metals': '#a0522d', 'Industrial': '#bdb76b'}
data = [[r['id'], r['lat'], r['lon'], r['twp'] or '', r['dist'] or '', r['year'] or 0, firm(r['co']), r['work'] or 'Other', r['main'], r['how'], r['counts'], r['link'] or '', r['prop'] or '', card(r['id'])]
        for r in rows]
metals = sorted({m for r in rows for m in r['main']}, key=lambda m: -sum(m in r['main'] for r in rows))
html = '''<!DOCTYPE html><html><head><meta charset="utf-8"><meta name="robots" content="noindex"><title>Ore Brain - NREPORTS reports by metal (first draft)</title>
<style>LEAFCSS</style><script>LEAFJS</script>
<style>body{margin:0;font:14px system-ui,sans-serif}#map{position:absolute;left:300px;right:0;top:0;bottom:0}#side{position:absolute;left:0;top:0;bottom:0;width:284px;padding:8px;overflow:auto;background:#fafafa;border-right:1px solid #ccc}
h1{font-size:16px;margin:4px 0}.note{color:#555;font-size:12px}label{display:block;cursor:pointer}.sw{display:inline-block;width:11px;height:11px;border-radius:50%;margin-right:5px;vertical-align:-1px}
.n{color:#777;font-size:12px}select,input{font:inherit}button{font-size:12px}
#tl{position:absolute;left:320px;right:70px;bottom:22px;z-index:1000;background:rgba(255,255,255,.93);border:1px solid #bbb;border-radius:6px;padding:6px 10px;box-shadow:0 1px 4px rgba(0,0,0,.25)}#tl input[type=range]{width:100%}#decl{font-size:22px;font-weight:600;margin-right:12px}#tl .row{display:flex;align-items:center;gap:10px;flex-wrap:wrap}#play{font-size:14px;padding:2px 10px}</style></head><body><div id="side">
<h1>NREPORTS assessment reports by metal</h1><div class="note">FIRST DRAFT, no AI. Each dot is one report, placed at the centre of its work area and coloured by its main metal.
"Listed" = the province's own commodity list (about 3 reports in 10); otherwise the metal its own PDF text mentions most (word counts: a rough guide, company and place names count too).
Grey = no metal named. Click a dot for the report and its record page. Dots with a black ring have a short AI summary (NCARDS reports): click to read it.</div>
<p><label><input type="checkbox" id="onlyc"> only reports with an AI summary <span class="n">(grey ones too: they name no metal)</span></label></p>
<p><b>Showing <span id="cnt"></span></b></p>
<p>Years <input id="y0" type="number" value="1900" style="width:60px"> to <input id="y1" type="number" value="2026" style="width:60px"></p>
<p>Work <select id="wk"><option value="">all</option>WORKS</select></p>
<p>Tags from <select id="how"><option value="">listed or words</option><option value="listed">province list only</option><option value="words">words only</option></select></p>
<p><label><input type="checkbox" id="any"> a dot for every metal a report names (not only the main one)</label></p>
<p><b>Metal</b> <button id="all">all</button> <button id="none">none</button><br><span class="n">number = reports naming it at all; a dot shows its main metal only, unless ticked above</span></p><div id="leg"></div>
<p><label><input type="checkbox" id="nometal"> <span class="sw" style="background:#bbb"></span>no metal named <span class="n" id="nn"></span></label></p>
<p class="note">Sources: assessment report index and PDFs, Ontario Geological Survey (public). Counts are mentions in the PDF text, not grades.</p></div><div id="map"></div><div id="tl"><div class="row"><button id="play" title="Play through the decades">&#9654; Play</button><span id="decl">All years</span><label style="display:inline"><input type="checkbox" id="cum"> build up (show every decade so far)</label><span class="n" id="tops"></span></div><input type="range" id="dec" min="0" max="13" value="0"><div class="n" style="display:flex;justify-content:space-between" id="ticks"></div><div class="n">Slide or press Play to watch exploration move decade by decade. Far left = all years. Reports with no year are left out while a decade is on.</div></div>
<script>const D=DATA,C=COLS,M=METALS;const map=L.map('map',{preferCanvas:true}).setView([49.5,-85],5);
L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png',{maxZoom:17,attribution:'&copy; OpenStreetMap contributors'}).addTo(map);
const on=new Set(M),leg=document.getElementById('leg');
M.forEach(m=>{const n=D.filter(d=>d[8].includes(m)).length;leg.insertAdjacentHTML('beforeend',`<label><input type="checkbox" data-m="${m}" checked> <span class="sw" style="background:${C[m]}"></span>${m} <span class="n">${n}</span></label>`)});
document.getElementById('nn').textContent=D.filter(d=>!d[8].length).length;
const lay=L.layerGroup().addTo(map),$=id=>document.getElementById(id),esc=s=>String(s).replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
function pop(d){const c=Object.entries(d[10]).map(([k,v])=>k+' '+v).join(', ');return `<b>${d[0]}</b>${d[12]?' &middot; '+esc(d[12]):''}<br>${esc(d[3])}, ${esc(d[4])} &middot; ${d[5]||'no year'}<br>${esc(d[6]||'')}<br>
Work: ${esc(d[7])}<br>Main metal: ${d[8].join(', ')||'none named'} <i>(${d[9]==='listed'?'province list':d[9]?'from the words':''})</i><br><span class="n">Mentions in the PDF text: ${c||'none'}</span><br>
${d[11]?`<a href="${esc(d[11])}" target="_blank" rel="noopener">Province record page</a>`:''}${d[13]?crd(d[13]):''}`}
const nst=v=>!v[0]||/^not stated/i.test(v[0]);
function crd(c){const f=(t,v)=>nst(v)?'':`<p style="margin:4px 0"><b>${t}:</b> ${esc(v[0])} <span class="n">${esc(v[1])}</span></p>`;
return `<div style="border-top:1px solid #ccc;margin-top:6px;padding-top:4px;max-height:260px;overflow:auto"><b>AI summary</b> <span class="n">(readability: ${esc(c[3])}; written from up to 9 pages, only spot-checked: check a figure on its page before using it)</span>${c[5]!=='mineral'?'<br><i>Not a mineral report</i>':''}
${f('Summary',c[0])}${f('Found',c[1])}${f('Recommended',c[2])}${c[4]?`<p class="n" style="margin:4px 0">Doubts: ${esc(c[4])}</p>`:''}</div>`}
function draw(){lay.clearLayers();const y0=+$('y0').value,y1=+$('y1').value,wk=$('wk').value,how=$('how').value,any=$('any').checked,dec=+$('dec').value,top={};let n=0;
for(const d of D){if(dec&&!d[5])continue;if(d[5]&&(d[5]<y0||d[5]>y1))continue;if(wk&&d[7]!==wk)continue;if(how&&d[9]!==how)continue;if($('onlyc').checked&&!d[13])continue;
 let ms=d[8].length?(any?d[8]:[d[8][0]]).filter(m=>on.has(m)):($('nometal').checked||($('onlyc').checked&&d[13])?[null]:[]);if(!ms.length)continue;n++;
 if(ms[0])top[ms[0]]=(top[ms[0]]||0)+1;ms.forEach((m,i)=>L.circleMarker([d[1]+i*0.004,d[2]],{radius:d[13]?5:4,weight:d[13]?1.8:0.6,color:'#000',fillColor:m?C[m]:'#bbb',fillOpacity:.85}).bindPopup(()=>pop(d),{maxWidth:380}).addTo(lay))}
$('cnt').textContent=n+' reports';$('tops').textContent=n+' reports; most: '+Object.entries(top).sort((a,b)=>b[1]-a[1]).slice(0,3).map(([k,v])=>k+' '+v).join(', ')}
const DEC=[];for(let y=1900;y<=2020;y+=10)DEC.push(y);$('dec').max=DEC.length;$('ticks').innerHTML='<span>all</span>'+DEC.map(y=>`<span>${y}s</span>`).join('');
function setDec(){const i=+$('dec').value;if(!i){$('y0').value=1900;$('y1').value=2026;$('decl').textContent='All years'}else{const y=DEC[i-1];$('y0').value=$('cum').checked?1900:y;$('y1').value=y+9;$('decl').textContent=($('cum').checked?'Up to the ':'The ')+y+'s'}draw()}
let timer=null;function stop(){clearInterval(timer);timer=null;$('play').innerHTML='&#9654; Play'}
$('play').onclick=()=>{if(timer)return stop();if(+$('dec').value>=DEC.length)$('dec').value=0;$('play').innerHTML='&#10074;&#10074; Pause';const step=()=>{const i=+$('dec').value+1;if(i>DEC.length)return stop();$('dec').value=i;setDec()};step();timer=setInterval(step,1600)};
$('dec').addEventListener('input',()=>{stop();setDec()});$('cum').addEventListener('change',setDec);
['y0','y1'].forEach(i=>$(i).addEventListener('input',()=>{stop();$('dec').value=0;$('decl').textContent='Years box'}));
leg.addEventListener('change',e=>{const m=e.target.dataset.m;e.target.checked?on.add(m):on.delete(m);draw()});
['y0','y1','wk','how','any','nometal','onlyc'].forEach(i=>$(i).addEventListener('change',draw));
$('all').onclick=()=>{M.forEach(m=>on.add(m));leg.querySelectorAll('input').forEach(i=>i.checked=true);draw()};
$('none').onclick=()=>{on.clear();leg.querySelectorAll('input').forEach(i=>i.checked=false);draw()};draw();</script></body></html>'''
works = sorted({d[7] for d in data})
lib = os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../wwwroot/lib/leaflet-1.9.4/')   # Leaflet built in: only the map tiles need the web
html = html.replace('LEAFCSS', open(lib + 'leaflet.min.css', encoding='utf-8').read()).replace('<script>LEAFJS', '<script>' + open(lib + 'leaflet.min.js', encoding='utf-8').read().replace('</script', '<\\/script'))
html = (html.replace('NREPORTS', f'{len(rows):,}').replace('NCARDS', f'{sum(1 for d in data if d[13]):,}').replace('COLS', json.dumps(COL)).replace('METALS', json.dumps(metals)).replace('WORKS', ''.join(f'<option>{w}</option>' for w in works))
        .replace('const D=DATA', 'const D=' + json.dumps(data, ensure_ascii=False, separators=(',', ':')).replace('</', '<\\/')))   # data last, so its text is never replaced
open(sys.argv[2], 'w', encoding='utf-8').write(html); print(len(data), 'dots;', len(html) // 1024, 'KB;', 'individuals', sum(d[6] == 'an individual' for d in data))
