"""Puts the cards on one plain web page for Graham to read.   python cards_page.py <trial folder> <out.html> ["title"]"""
import glob, html, json, sys
o, out = sys.argv[1:3]; title = sys.argv[3] if len(sys.argv) > 3 else 'Report summaries'; e = lambda s: html.escape(str(s or '')); man = {m['report']: m for m in json.load(open(o + '/in/_list.json', encoding='utf-8'))}; C = {}
for f in glob.glob(o + '/out/batch*.json'):
    for c in json.load(open(f, encoding='utf-8')): C[c['report']] = c
L = [('done_by', 'Who'), ('where', 'Where'), ('when', 'When'), ('looking_for', 'Looking for'), ('work_done', 'Work done'), ('found', 'Found'), ('recommended', 'Recommended'), ('why_stopped', 'Why it stopped')]
b = []
for t, c in sorted(C.items(), key=lambda x: (man[x[0]]['district'], man[x[0]]['township'])):
    m = man[t]; rows = ''.join(f"<tr><th>{n}</th><td>{e(c[k]['value'])} <small>{e(', '.join(c[k]['pages']))}</small></td></tr>" for k, n in L if not c[k]['value'].lower().startswith('not stated'))
    ns = ', '.join(n.lower() for k, n in L if c[k]['value'].lower().startswith('not stated'))
    b.append(f"<article><h2>{e(m['township'])} <span>{e(m['district'])}, {e(m['year'] or 'no year')}</span></h2>{'<p class=n><b>Not a mineral report</b></p>' if c.get('topic', 'mineral') != 'mineral' else ''}<p>{e(c['summary']['value'])}</p><details><summary>Details</summary><table>{rows}</table>"
             + (f"<p class=n>Not stated on the pages read: {ns}</p>" if ns else '') + f"<p class=n>Doubts: {e(c['doubts'] or 'none noted')}</p></details><p class=n>Readability: {e(c['quality'])}. {len(m['read'])} of {m['pages']} pages read. "
             f"<a href='https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/{e(t)}.html' target=_blank rel=noreferrer>Report {e(t)}</a></p></article>")
open(out, 'w', encoding='utf-8').write(f"<!doctype html><html lang=en><meta charset=utf-8><meta name=viewport content='width=device-width'><meta name=robots content=noindex><title>{e(title)}</title>" "<style>body{font:16px/1.5 system-ui;max-width:820px;margin:2rem auto;padding:0 1rem;color:#222}article{border-top:1px solid #ccc;padding:.6rem 0}h2{font-size:1.1rem;margin:.3rem 0}h2 span{font-weight:400;color:#555}th{text-align:left;vertical-align:top;width:8rem;padding:.2rem .6rem .2rem 0}small,.n{color:#555;font-size:.85rem}input{font:inherit;width:100%;padding:.4rem;box-sizing:border-box}</style>"
  f"<h1>{e(title)}</h1><p>Written by AI from up to 9 pages of each report and only spot-checked. Check any grade on the report page before using it.</p><input aria-label='Filter' placeholder='Type to filter: gold, Kenora, 1965...' oninput=\"for(const a of document.querySelectorAll('article'))a.hidden=!a.textContent.toLowerCase().includes(this.value.toLowerCase())\">" + ''.join(b))
print(len(b), 'cards')
