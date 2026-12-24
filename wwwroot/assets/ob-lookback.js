// Look-back map (2026-12-24): showings coloured by where they stood in 2000 within their metal group, the finds made after 2000 on top,
// each linking to its province record. Data from Pages/Map/LookBack.cshtml (#lb-data, Grading.LookBack). No names: records by id only.
(function () {
  var el = document.getElementById('lb-data'); if (!el || !window.L) return;
  var D = JSON.parse(el.textContent); if (!D) return;
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"]/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]; }); }
  var FAM = { gold: 'Gold', base: 'Base metals', nickel: 'Nickel', silver: 'Silver', lithium: 'Lithium' };
  function band(p) { return p <= 10 ? ['#b2182b', 'top 10%'] : p <= 25 ? ['#ef8a62', 'top 10–25%'] : p <= 50 ? ['#fddb5c', 'top 25–50%'] : ['#9aa0a8', 'lower half']; }
  function stood(p) { return 'top ' + (p < 1 ? '1' : Math.round(p)) + '% of its metal group'; }

  var map = L.map('lb-map', { preferCanvas: true, zoomSnap: .5 });
  L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/Canvas/World_Light_Gray_Base/MapServer/tile/{z}/{y}/{x}', { maxZoom: 16, attribution: 'Base map &copy; Esri' }).addTo(map);
  var dots = L.layerGroup().addTo(map), finds = L.layerGroup().addTo(map), rend = L.canvas({ padding: .3 });

  function card(s) {
    var b = band(s.topPctInFamily);
    return '<b>' + (s.isLaterFind ? 'Found after 2000' : 'Known showing in 2000') + '</b><br>' + esc(FAM[s.family] || s.family) +
      (s.isLaterFind && s.firstDrilled ? ' · first drilled ' + s.firstDrilled : '') + '<br>In 2000 it stood in the <b>' + stood(s.topPctInFamily) + '</b> (' + b[1] + ')' +
      '<br><a href="' + esc(s.source) + '" target="_blank" rel="noopener">Ontario record ' + esc(s.id) + '</a>';
  }

  function show(fam) {
    var h = D.headline.filter(function (x) { return x.family === fam; })[0];
    document.getElementById('lb-cards').innerHTML = [[10, 'top10'], [25, 'top25'], [50, 'top50']].map(function (q) {
      return '<div class="lb-card"><b class="big">' + h[q[1]] + '%</b>of the later finds sat in the <b>top ' + q[0] + '%</b> of showings, as graded in 2000<div class="vs">By chance: ' + h.chance[q[1]] + '%</div></div>';
    }).join('') + '<div class="lb-card"><b class="big" style="color:#171e28">' + h.laterFinds + '</b>finds made after 2000, among ' + h.showings.toLocaleString() + ' showings ' + (fam === 'gold' ? 'of gold' : 'of all metals') + ' in this test<div class="vs">Graded with only what was known by 2000</div></div>';
    document.getElementById('lb-limits').textContent = D.limits.line;
    dots.clearLayers(); finds.clearLayers();
    var list = D.spots.filter(function (s) { return fam === 'all metals' || s.family === fam; });
    // lower ranks first, so the best sit on top; finds last of all
    list.slice().sort(function (a, b) { return b.topPctInFamily - a.topPctInFamily; }).forEach(function (s) {
      if (s.isLaterFind) return; var b = band(s.topPctInFamily), top = s.topPctInFamily <= 50;
      L.circleMarker([s.lat, s.lon], { renderer: rend, radius: top ? 4 : 2.5, color: '#333', weight: top ? .6 : .3, fillColor: b[0], fillOpacity: top ? .9 : .55 }).bindPopup(card(s)).addTo(dots);
    });
    var later = list.filter(function (s) { return s.isLaterFind; }).sort(function (a, b) { return a.topPctInFamily - b.topPctInFamily; });
    later.forEach(function (s) { L.circleMarker([s.lat, s.lon], { renderer: rend, radius: 6.5, color: '#111', weight: 2, fillColor: '#00e5ff', fillOpacity: 1 }).bindPopup(card(s)).addTo(finds); });
    document.getElementById('lb-list-h').textContent = 'The ' + later.length + ' finds made after 2000' + (fam === 'gold' ? ' (gold)' : '');
    document.getElementById('lb-list').innerHTML = later.map(function (s) {
      var b = band(s.topPctInFamily);
      return '<tr><td><a href="' + esc(s.source) + '" target="_blank" rel="noopener">' + esc(s.id) + '</a> <a href="#" data-at="' + s.lat + ',' + s.lon + '" title="Show on the map">map</a></td><td>' + esc(FAM[s.family] || s.family) + '</td><td>' + (s.firstDrilled || '') +
        '</td><td><i style="display:inline-block;width:10px;height:10px;border-radius:50%;background:' + b[0] + ';box-shadow:0 0 0 1px rgba(0,0,0,.35);margin-right:6px"></i>' + stood(s.topPctInFamily) + '</td></tr>';
    }).join('');
    var pts = list.map(function (s) { return [s.lat, s.lon]; }); if (pts.length) map.fitBounds(pts, { padding: [20, 20] });
  }
  document.getElementById('lb-list').addEventListener('click', function (e) {
    var a = e.target.closest('a[data-at]'); if (!a) return; e.preventDefault();
    var p = a.getAttribute('data-at').split(',').map(Number); map.setView(p, 12); document.getElementById('lb-map').scrollIntoView({ behavior: 'smooth', block: 'center' });
    finds.eachLayer(function (m) { var q = m.getLatLng(); if (Math.abs(q.lat - p[0]) < 1e-6 && Math.abs(q.lng - p[1]) < 1e-6) m.openPopup(); });
  });
  document.querySelectorAll('.lb-tabs button').forEach(function (b) {
    b.addEventListener('click', function () { document.querySelectorAll('.lb-tabs button').forEach(function (x) { x.classList.toggle('on', x === b); }); show(b.getAttribute('data-f')); });
  });
  show('all metals');
})();
