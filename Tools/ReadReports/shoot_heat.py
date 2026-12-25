# Front-page heat-map shot (wwwroot/assets/shots/belt-heat.jpg): public data only, set ground hidden. python shoot_heat.py out.png  (site running on :5340; save as JPG q86). 2026-12-25
import sys, os
from playwright.sync_api import sync_playwright
out=sys.argv[1]
with sync_playwright() as p:
    b=p.chromium.launch(channel='chrome',headless=True)
    pg=b.new_page(viewport={'width':1120,'height':784},device_scale_factor=2)
    pg.goto('http://localhost:5340/map',timeout=120000); pg.wait_for_timeout(8000)
    pg.evaluate("""()=>{
      [...document.querySelectorAll('input[type=checkbox]')].filter(i=>i.checked&&/^Mines and showings/.test(((i.closest('label,.row,div')||{}).textContent||'').trim())).forEach(i=>i.click()); var r=[...document.querySelectorAll('input[name=ob-base]')].find(i=>i.value=='2'); if(r) r.click();
      document.querySelector('header.top').style.display='none';
      var m=document.getElementById('obmap'); m.style.cssText+=';position:fixed!important;left:0;top:0;width:100vw;height:100vh;z-index:500';
      ['tooltipPane','heatRings'].forEach(n=>{var e=obMap.getPane(n); if(e) e.style.display='none'});
      document.querySelectorAll('.leaflet-control-zoom, .leaflet-control:not(.leaflet-control-attribution), .ob-busy').forEach(e=>e.style.display='none');
      document.querySelectorAll('.ob-redline').forEach(e=>e.style.display='none'); obMap.eachLayer(l=>{ if(l.options&&(l.options.color=='#e3262e'||l.options.fillColor=='#e3262e')&&l.setStyle) l.setStyle({opacity:0,fillOpacity:0}); if(l.feature&&l.feature.properties&&l.setStyle&&(l.options.pane||'overlayPane')=='overlayPane') l.setStyle({opacity:0,fillOpacity:0}); if(l instanceof L.Marker && (l.options.pane||'markerPane')=='markerPane') l.setOpacity(0); }); obMap.eachLayer(l=>{ if(l instanceof L.CircleMarker && (l.options.pane||'overlayPane')=='overlayPane') l.setStyle({opacity:0,fillOpacity:0}); }); obMap.invalidateSize(); obMap.fitBounds([[47.55,-82.6],[48.95,-79.45]],{paddingTopLeft:[255,8],paddingBottomRight:[8,8]});
      var K=[['#1c0010','Top 0.1%'],['#800026','Top 1%'],['#d21e1e','Top 5%'],['#f56e1e','Top 10%'],['#faaf32','Top 20%'],['#ffeb78','Top 40%']];
      var k=document.createElement('div'); k.style.cssText='position:fixed;left:14px;bottom:30px;z-index:2000;background:rgba(255,255,255,.94);border:1px solid #bbb;border-radius:6px;padding:9px 13px;font:13px Segoe UI,system-ui;line-height:1.5;max-width:250px';
      k.innerHTML='<b>Where to look</b> <span style="font-size:11px;color:#a33">FIRST DRAFT</span><br><span style="color:#555;font-size:11.5px">Abitibi gold belt, Ontario part: 579,080 squares of 250 m ranked against 197 known gold mines and deposits</span><br>'+K.map(x=>'<span style="display:inline-block;width:13px;height:13px;background:'+x[0]+';vertical-align:-2px;margin-right:7px;border:1px solid rgba(0,0,0,.2)"></span>'+x[1]).join('<br>')+'<br><span style="color:#555;font-size:11px">Black lines: faults.<br>Source: Ontario Geological Survey (public).</span>';
      document.body.appendChild(k);
    }""")
    pg.wait_for_timeout(9000); print(pg.evaluate("()=>{var p=obMap.getPane('heat'); var i=p.querySelector('img'); var r=[p.style.opacity, i&&i.style.opacity]; p.style.opacity=1; if(i) i.style.opacity=.85; return r}")); pg.wait_for_load_state('networkidle'); pg.wait_for_timeout(2000)
    print(pg.evaluate("()=>Object.fromEntries(['faults','mdi','roads','overlayPane','markerPane'].map(n=>[n,obMap.getPane(n).childElementCount]))")); pg.screenshot(path=out); sys.stdout.flush(); os._exit(0)
