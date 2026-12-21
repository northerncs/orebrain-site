// /map layer "Gold results (test data)" (Services/GoldTestLayer.cs, GET /api/gold/test - Development only).
// One dot per drill hole (or per report where no hole is placed), coloured by its best gold grade in g/t. The pop-up lists the top values,
// each linked to its report at its page (data-report / data-page: kg-pdfview.js opens the PDF). AI readings, not checked: test data.
// obGold(map, { renderer }) returns a Leaflet layer that loads its points the first time it is turned on.
function obGold(map, o) {
  o = o || {};
  if (!map.getPane('gold')) { map.createPane('gold'); map.getPane('gold').style.zIndex = 430; }
  var layer = L.layerGroup(), loaded = false;
  var STEPS = [[10, '#7f0000', '10+ g/t'], [5, '#d7301f', '5–10 g/t'], [2, '#fc8d59', '2–5 g/t'], [1, '#fdcc8a', '1–2 g/t'], [0, '#fef0d9', 'under 1 g/t']];
  function col(g) { for (var i = 0; i < STEPS.length; i++) if (g >= STEPS[i][0]) return STEPS[i][1]; return STEPS[STEPS.length - 1][1]; }
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function cite(id, page, label) {
    return '<a href="https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/' + encodeURIComponent(id) + '.html" data-report="' + esc(id) + '" data-page="' + (+page || 1) +
      '" target="_blank" rel="noopener">' + esc(label || 'p. ' + page) + '</a>';
  }
  function pop(p) {
    var rows = p.values.map(function (v) {
      var at = v.from == null ? '' : (v.to == null ? 'at ' + v.from : v.from + '–' + v.to) + (v.iu ? ' ' + v.iu : '');
      return '<tr><td style="white-space:nowrap"><b>' + esc(v.gpt) + ' g/t</b><br><small>as printed: ' + esc(v.value) + ' ' + esc(v.unit) + '</small></td><td>' + esc(v.name) +
        (at ? '<br><small>' + esc(at) + (v.width != null ? ' (' + esc(v.width) + (v.iu ? ' ' + esc(v.iu) : '') + ' along hole)' : '') + '</small>' : '') +
        (v.ok ? '<br><small style="color:#1d7a3a">✓ checked against page</small>' : '') + (v.conf && v.conf !== 'high' ? '<br><small>' + esc(v.conf) + ' confidence</small>' : '') +
        '</td><td style="text-align:right;white-space:nowrap">' + cite(p.report, v.page) + '</td></tr>';
    }).join('');
    return '<div style="font-size:12px;max-width:320px"><b>' + (p.hole ? 'Hole ' + esc(p.hole) + ' · ' : '') + cite(p.report, 1, 'Report ' + p.report) + '</b>' +
      '<br><small>' + (p.kind === 'hole' ? 'Placed at the province\'s collar for this hole.' : 'Placed at the middle of the report\'s work area, not at the samples.') +
      ' ' + p.count + ' gold value' + (p.count === 1 ? '' : 's') + ' read; top ' + p.values.length + ' below.</small>' +
      '<table style="width:100%;border-collapse:collapse;margin:4px 0">' + rows + '</table>' +
      '<small style="color:#a15c00">TEST DATA: read by AI, not checked by a person. Open the page before using a figure.</small></div>';
  }
  function load() {
    if (loaded) return; loaded = true;
    fetch('/api/gold/test', { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : null; }).then(function (d) {
      if (!d || !d.points) return;
      d.points.sort(function (a, b) { return a.best - b.best; });   // best on top
      d.points.forEach(function (p) {
        L.circleMarker([p.lat, p.lon], { pane: 'gold', renderer: o.renderer, radius: p.kind === 'hole' ? 5 : 7, weight: p.kind === 'hole' ? 1 : 2, color: '#333',
          dashArray: p.kind === 'hole' ? null : '3 2', fillColor: col(p.best), fillOpacity: .9 })
          .bindTooltip((p.hole ? p.hole + ' · ' : '') + p.report + ': best ' + p.best + ' g/t (test data)').bindPopup(function () { return pop(p); }, { maxWidth: 340 }).addTo(layer);
      });
    });
  }
  var legend = L.control({ position: 'bottomright' });
  legend.onAdd = function () {
    var div = L.DomUtil.create('div', 'ob-gold-legend');
    div.style.cssText = 'background:#fff;padding:6px 8px;border-radius:4px;font-size:12px;box-shadow:0 1px 4px rgba(0,0,0,.3)';
    div.innerHTML = '<b>Gold results (test data)</b><br>' + STEPS.map(function (s) { return '<span style="display:inline-block;width:10px;height:10px;border-radius:50%;border:1px solid #333;background:' + s[1] + '"></span> ' + s[2]; }).join('<br>') +
      '<br><small>Small dot = drill hole, dashed = report area</small>';
    return div;
  };
  layer.on('add', function () { load(); legend.addTo(map); });
  layer.on('remove', function () { legend.remove(); });
  return layer;
}
