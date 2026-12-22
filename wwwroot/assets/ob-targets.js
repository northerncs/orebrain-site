/* "Best targets" on /map (Services/Targets.cs, /api/targets): blocks of strong geology with no recorded drilling, ranked for the set that is on.
   The list and the numbered outlines show only with the "Strong geology, little drilling" view. */
function obTargets(map, o) {
  var esc = o.esc, sec = document.getElementById('ob-targets'), ul = document.getElementById('ob-target-list'), more = document.getElementById('ob-target-more');
  var layer = L.layerGroup(), data = null, asked = false, on = false, filter = 'all', shown = 10;
  map.createPane('targets'); map.getPane('targets').style.zIndex = 415;
  var TEST = { all: function () { return true; }, own: function (x) { return x.own > 0; }, open: function (x) { return x.open >= 10; }, near: function (x) { return x.km != null && x.km <= 5; }, dry: function (x) { return x.water < 20; } };
  function num(v) { return Number(v).toLocaleString('en-CA'); }
  function pct(v) { return (v < 1 ? 'under 1' : v) + '%'; }
  function near(x) { return x.km == null ? '' : x.own > 0 ? pct(x.own) + ' on ' + x.nearName : x.km < .1 ? 'next to ' + x.nearName : x.km + ' km from ' + x.nearName; }
  function card(x) {
    var row = function (a, b) { return '<tr><td>' + a + '</td><td style="text-align:right;white-space:nowrap;vertical-align:top">' + b + '</td></tr>'; };
    return '<div class="ob-pop"><b>' + x.rank + '. ' + esc(x.township || 'Unnamed area') + '</b> <span class="ob-tag draft">FIRST DRAFT</span> <a href="' + url3d(x) + '">See it in 3D</a> · <a href="' + urlCut(x) + '">Section</a><br><small>' + num(x.ha) + ' ha of strong geology with no drill hole on public record within 500 m</small>' +
      '<table style="width:100%;font-size:12px;margin-top:4px">' + x.why.map(function (w) { return row(esc(w.what), w.points + ' / ' + w.of); }).join('') + row('<b>Score</b>', '<b>' + x.score + ' / 100</b>') + '</table>' +
      '<small><b>Who holds it</b></small><table style="width:100%;font-size:12px">' + x.who.slice(0, 6).map(function (w) { return row(esc(w.name), pct(w.pct)); }).join('') + (x.who.length > 6 ? row('and ' + (x.who.length - 6) + ' more', '') : '') + '</table>' +
      '<small><b>Geology:</b> ' + x.geology.map(esc).join('; ') + '</small>' + (x.flags.length ? '<br><small><b>Check:</b> ' + x.flags.map(esc).join('; ') + '</small>' : '') +
      '<span class="src">Sources: Ontario Geological Survey bedrock, faults and drill holes; Ontario MLAS (holders read ' + esc(data.holders.slice(0, 10)) + '); Ontario Hydro Network lakes. Shares are by 250 m square, so they are approximate. Holes never reported to the province are not counted. A screening list, not advice or a title search.</span></div>';
  }
  // the block in 3D (/map/3d?box=, Services/Terrain.cs): the block and 1 km round it, at most 10 km a side (the server's limit) round its middle
  function url3d(x) {
    var b = L.geoJSON(x.geometry).getBounds(), c = b.getCenter(), k = 111.2, cl = Math.cos(c.lat * Math.PI / 180);
    var hw = Math.min(4.95, (b.getEast() - b.getWest()) * k * cl / 2 + 1) / (k * cl), hh = Math.min(4.95, (b.getNorth() - b.getSouth()) * k / 2 + 1) / k;
    return '/map/3d?box=' + [c.lng - hw, c.lat - hh, c.lng + hw, c.lat + hh].map(function (v) { return v.toFixed(4); }).join(',') + '&t=' + encodeURIComponent('Target ' + x.rank + ': ' + (x.township || 'Unnamed area'));
  }
  // the same, cut through the block's long side and 1 km past each end (ob-3d.js reads cut= and cw=), 1 km wide: these blocks have no hole within 500 m
  function urlCut(x) {
    var b = L.geoJSON(x.geometry).getBounds(), c = b.getCenter(), k = 111.2, cl = Math.cos(c.lat * Math.PI / 180), ew = (b.getEast() - b.getWest()) * cl >= b.getNorth() - b.getSouth();
    var e = ew ? [b.getWest() - .95 / (k * cl), c.lat, b.getEast() + .95 / (k * cl), c.lat] : [c.lng, b.getSouth() - .95 / k, c.lng, b.getNorth() + .95 / k];
    var m = ew ? [b.getWest(), c.lat, b.getEast(), c.lat] : [c.lng, b.getSouth(), c.lng, b.getNorth()];
    function f(a) { return a.map(function (v) { return v.toFixed(5); }).join(','); }
    return url3d(x) + '&cut=' + f(e) + '&cw=1000&mark=' + f(m);
  }
  function room() {   // keep the card clear of the legend (left) and the layer list (right) when the map is wide enough
    var leg = document.querySelector('#obmap .ob-legend'), lay = document.querySelector('#obmap .leaflet-control-layers');
    if (!leg || !lay) return { maxWidth: 340 };   // no legend or layer list over the map any more (cards open in the side panel)
    return map.getSize().x > 900 ? { maxWidth: 340, maxHeight: Math.max(220, map.getSize().y - 60), autoPanPaddingTopLeft: [leg.offsetWidth + 20, 10], autoPanPaddingBottomRight: [lay.offsetWidth + 20, 10] } : { maxWidth: 260, maxHeight: 300 };
  }
  function fitRoom() {   // padding for the fit: the block lands clear of the legend and the open layer list, not under them
    var s = map.getSize(), leg = document.querySelector('#obmap .ob-legend'), lay = document.querySelector('#obmap .leaflet-control-layers-expanded');
    if (window.innerWidth <= 900 || !leg) return {};   // up to 900 px the legend and list fold into buttons
    var l = leg.offsetWidth + 20, t = lay ? lay.offsetHeight + 20 : 10;
    return (s.x - l < 300 || s.y - t < 250) ? {} : { paddingTopLeft: [l, t], paddingBottomRight: [20, 20] };
  }
  function go(x) { if (window.innerWidth <= 760) map.getContainer().scrollIntoView({ block: 'start' });   // phone: the list sits under the map
    map.closePopup(); map.fitBounds(x.shape.getBounds().pad(.6), Object.assign({ maxZoom: 13, animate: false }, fitRoom())); x.shape.openPopup([x.lat, x.lon]); }
  function draw() {
    layer.clearLayers(); ul.textContent = '';
    var hit = data.targets.filter(TEST[filter]);
    if (!hit.length) { var none = document.createElement('li'); none.className = 'off'; none.textContent = 'None in the top ' + data.targets.length + '.'; ul.appendChild(none); }
    hit.slice(0, shown).forEach(function (x) {
      x.shape = L.geoJSON({ type: 'Feature', properties: {}, geometry: x.geometry }, { pane: 'targets', style: { pane: 'targets', color: '#2a0a3d', weight: 2, fillOpacity: 0 } }).bindPopup(function () { return card(x); }, room());
      x.shape.on('click', function (e) { L.DomEvent.stopPropagation(e); });
      layer.addLayer(x.shape);
      layer.addLayer(L.marker([x.lat, x.lon], { pane: 'targets', title: x.rank + '. ' + (x.township || ''), icon: L.divIcon({ className: 'ob-target-no', html: '<span>' + x.rank + '</span>', iconSize: [22, 22] }) }).on('click', function (e) { L.DomEvent.stopPropagation(e); x.shape.openPopup([x.lat, x.lon]); }));
      var li = document.createElement('li'), w = x.who[0]; li.className = 'target'; li.tabIndex = 0; li.setAttribute('role', 'button');
      li.innerHTML = '<span class="sc">' + Math.round(x.score) + '</span><b>' + x.rank + '. ' + esc(x.township || 'Unnamed area') + '</b><small>' + num(x.ha) + ' ha' + (x.km == null ? '' : ' · ' + esc(near(x))) + '</small><small>' + esc(w.name) + (x.who.length > 1 ? ' ' + pct(w.pct) + ', ' + (x.who.length - 1) + ' more' : '') + '</small>' +
        (x.own > 0 ? '<span class="ob-tag">' + (x.own >= 50 ? 'mostly on our ground' : 'partly on our ground') + '</span>' : '') + (x.open >= 10 ? '<span class="ob-tag open">' + x.open + '% open to stake</span>' : '') + (x.water >= 20 ? '<span class="ob-tag water">' + x.water + '% under water</span>' : '') + '<a class="ob-tag go3d" href="' + url3d(x) + '">3D view</a><a class="ob-tag go3d" href="' + urlCut(x) + '">Section</a>';
      li.querySelectorAll('.go3d').forEach(function (a) { a.addEventListener('click', function (e) { e.stopPropagation(); }); });
      li.addEventListener('click', function () { go(x); });
      li.addEventListener('keydown', function (e) { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); go(x); } });
      ul.appendChild(li);
    });
    more.hidden = hit.length <= shown;
  }
  function load() {
    asked = true;
    var note = document.getElementById('ob-target-note'); note.textContent = 'Loading…';
    fetch('/api/targets', { credentials: 'same-origin' }).then(function (r) { return r.status === 200 ? r.json() : Promise.reject(r.status); }).then(function (d) {
      data = d;
      note.textContent = 'Purple squares near Kirkland Lake–Larder Lake joined into ' + d.total + ' blocks, scored out of 100 on geology (40), size of dry land (30) and distance to our ground (30). The best ' + Math.min(d.total, d.targets.length) + ' are listed. Holders from MLAS, ' + d.holders.slice(0, 10) + '; check again before acting.';
      draw();
    }).catch(function (s) { asked = s === 204; note.textContent = s === 204 ? 'The list has not been built for this heat map yet.' : 'The list could not be loaded. Switch the view off and on to try again.'; });
  }
  sec.querySelectorAll('.ob-target-f button').forEach(function (b) { b.addEventListener('click', function () {
    filter = b.getAttribute('data-t'); shown = 10; map.closePopup();
    sec.querySelectorAll('.ob-target-f button').forEach(function (q) { q.setAttribute('aria-pressed', q === b); });
    if (data) draw();
  }); });
  more.addEventListener('click', function () { shown += 20; draw(); });
  var btn = document.getElementById('ob-target-btn');
  btn.addEventListener('click', function () { o.view(on ? 'all' : 'gap'); if (on) sec.scrollIntoView({ block: 'start' }); });
  return { show: function (yes) {
    on = yes; sec.hidden = !yes; btn.setAttribute('aria-pressed', yes); btn.textContent = yes ? 'Hide best targets' : 'Show best targets';
    if (yes) { layer.addTo(map); if (!asked) load(); } else map.removeLayer(layer);
  } };
}
