// "3D this area" on /map (2026-12-20): press the button, drag a box, and the 3D view opens on that ground (/map/3d?box=west,south,east,north).
// At most 10 km a side: the server checks the same limit (Terrain.ParseBox, Services/Terrain.cs), so change both.
function obBox3d(map) {
  var MAX = 10, on = false, start = null, rect = null, eat = false, box = map.getContainer(), btn, note;
  function km(b) {
    var lat = (b.getNorth() + b.getSouth()) / 2;
    return [(b.getEast() - b.getWest()) * 111.2 * Math.cos(lat * Math.PI / 180), (b.getNorth() - b.getSouth()) * 111.2];
  }
  function say(t) { note.textContent = t; note.hidden = !t; }
  function stop() {
    on = false; start = null; btn.classList.remove('on'); box.style.cursor = ''; map.dragging.enable(); say('');
    if (rect) { map.removeLayer(rect); rect = null; }
  }
  var ctl = L.control({ position: 'topleft' });
  ctl.onAdd = function () {
    var d = L.DomUtil.create('div', 'leaflet-bar ob-box3d');
    btn = L.DomUtil.create('a', '', d); btn.href = '#'; btn.setAttribute('role', 'button'); btn.title = 'Drag a box on the map and let go: that ground opens in 3D (a bigger box opens its middle ' + MAX + ' km)';
    btn.textContent = '3D this area'; btn.style.cssText = 'width:auto;padding:0 8px;font-weight:600;white-space:nowrap';
    note = L.DomUtil.create('div', '', d); note.hidden = true;
    note.style.cssText = 'background:#fff;padding:4px 8px;font-size:12px;max-width:230px;border-top:1px solid #ccc';
    L.DomEvent.on(btn, 'click', function (e) {
      L.DomEvent.preventDefault(e); L.DomEvent.stopPropagation(e);
      if (on) { stop(); return; }
      on = true; btn.classList.add('on'); box.style.cursor = 'crosshair'; map.dragging.disable(); map.closePopup();
      say('Drag a box over the ground you want, up to ' + MAX + ' km a side. Esc to cancel.');
    });
    L.DomEvent.disableClickPropagation(d);
    return d;
  };
  ctl.addTo(map);

  box.addEventListener('pointerdown', function (e) {
    if (!on || e.button || e.target.closest('.leaflet-control')) return;
    e.preventDefault(); e.stopPropagation();
    start = map.mouseEventToLatLng(e);
    if (rect) map.removeLayer(rect);
    rect = L.rectangle([start, start], { color: '#7a3cff', weight: 2, dashArray: '6 4', fillOpacity: .08, interactive: false }).addTo(map);
    box.setPointerCapture(e.pointerId);
  }, true);
  box.addEventListener('pointermove', function (e) {
    if (!on || !start) return;
    var b = L.latLngBounds(start, map.mouseEventToLatLng(e)), k = km(b), big = k[0] > MAX || k[1] > MAX;
    rect.setBounds(b); rect.setStyle({ color: big ? '#c62828' : '#7a3cff' });
    say(k[0].toFixed(1) + ' × ' + k[1].toFixed(1) + ' km' + (big ? ': over ' + MAX + ' km, so the middle ' + MAX + ' km will open' : ''));
  }, true);
  box.addEventListener('pointerup', function (e) {
    if (!on || !start) return;
    var b = L.latLngBounds(start, map.mouseEventToLatLng(e)), k = km(b); start = null; eat = true; setTimeout(function () { eat = false; }, 50);
    if (k[0] < 0.2 || k[1] < 0.2) { say('Drag a bigger box (at least 200 m a side).'); return; }
    // too big: open the middle of it, MAX km a side (2026-12-23, Graham: "release mouse and it should go 3d"), never a refusal
    if (k[0] > MAX || k[1] > MAX) {
      var c = b.getCenter(), hw = Math.min(k[0], MAX * .99) / 2 / (111.2 * Math.cos(c.lat * Math.PI / 180)), hh = Math.min(k[1], MAX * .99) / 2 / 111.2;
      b = L.latLngBounds([c.lat - hh, c.lng - hw], [c.lat + hh, c.lng + hw]); k = km(b); rect.setBounds(b); rect.setStyle({ color: '#7a3cff' });
    }
    say('Opening the 3D view… New ground can take 1-3 minutes the first time.');
    location.href = '/map/3d?box=' + [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()].map(function (v) { return v.toFixed(4); }).join(',') +
      '&t=' + encodeURIComponent('Selected area, ' + k[0].toFixed(1) + ' × ' + k[1].toFixed(1) + ' km');
  }, true);
  box.addEventListener('click', function (e) { if (eat) { e.stopPropagation(); e.preventDefault(); } }, true);   // the click that ends a drag opens no card
  document.addEventListener('keydown', function (e) { if (on && e.key === 'Escape') stop(); });
}
