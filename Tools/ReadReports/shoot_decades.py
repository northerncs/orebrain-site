import sys, os
from playwright.sync_api import sync_playwright
from PIL import Image
out = sys.argv[1]; os.makedirs(out, exist_ok=True)
frames = []
with sync_playwright() as p:
    b = p.chromium.launch(channel='chrome', headless=True)
    pg = b.new_page(viewport={'width': 1400, 'height': 1000})
    pg.goto('http://127.0.0.1:18431/'); pg.wait_for_timeout(2000)
    pg.evaluate("""()=>{document.getElementById('side').style.display='none';document.getElementById('map').style.left='0';
      document.getElementById('tl').style.left='20px';map.invalidateSize();map.fitBounds([[43.5,-95.2],[55.5,-74.5]]);
      document.querySelector('.leaflet-control-zoom').style.display='none';document.querySelector('#tl>div.n:last-child').style.display='none';
      const k=document.createElement('div');k.style.cssText='position:absolute;right:14px;top:14px;z-index:1000;background:rgba(255,255,255,.93);border:1px solid #bbb;border-radius:6px;padding:8px 12px;font:14px system-ui;line-height:1.55';
      k.innerHTML='<b>Ontario assessment reports</b><br><span style="color:#555;font-size:12px">one dot = one report, coloured by its main metal</span><br>'+['Gold','Copper','Silver','Zinc','Nickel','Cobalt','PGE','Diamonds','Uranium','Lithium','Rare earths'].map(m=>`<span style="display:inline-block;width:12px;height:12px;border-radius:50%;background:${C[m]};border:1px solid #222;vertical-align:-1px;margin-right:6px"></span>${m}`).join('<br>')+'<br><span style="color:#555;font-size:11px">Source: Ontario Geological Survey<br>assessment files (public). First draft.</span>';
      document.body.appendChild(k);}""")
    pg.wait_for_timeout(3000)
    def shot(i, cum, name=None):
        pg.evaluate(f"()=>{{document.getElementById('cum').checked={str(cum).lower()};document.getElementById('dec').value={i};setDec()}}")
        pg.wait_for_load_state('networkidle'); pg.wait_for_timeout(700)
        f = os.path.join(out, name or f'_f{i}{"c" if cum else ""}.png'); pg.screenshot(path=f); return f
    for i in range(4, 14):               # 1930s .. 2020s, one decade at a time
        frames.append(shot(i, False))
    for i, n in [(9, '1980s-gold-boom.png'), (11, '2000s-diamonds-pge.png'), (13, '2020s-lithium.png')]:
        shot(i, False, n)
    shot(13, True, 'all-decades-built-up.png')
ims = [Image.open(f).convert('RGB').resize((1050, 750), Image.LANCZOS) for f in frames]
ims = [i.quantize(colors=200, method=Image.MEDIANCUT) for i in ims]
ims[0].save(os.path.join(out, 'ontario-exploration-by-decade.gif'), save_all=True, append_images=ims[1:], duration=[1400]*(len(ims)-1) + [3500], loop=0)
for f in frames: os.remove(f)
print('ok', os.listdir(out), flush=True); os._exit(0)
