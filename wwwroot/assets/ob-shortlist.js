// /map layer "Short-listed areas" (Services/ShortList.cs, GET /api/shortlist - Admins only; the page loads this file for Admins only).
// The two area short lists from Tools/ReadReports: C = rich camps (rank_areas.py), H = strong geology with little recorded work (rank_hidden.py),
// with the H areas' word-search rank (score_words.py). Outline = where the assessment work on file is, padded 1.5 km - not a township line.
// obShortList(map, { esc }) returns a Leaflet layer that loads the first time it is turned on. A click opens the area's card (the side panel shows it).
function obShortList(map, o) {
  o = o || {};
  var esc = o.esc || function (s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); };
  if (!map.getPane('shortlist')) { map.createPane('shortlist'); map.getPane('shortlist').style.zIndex = 420; }
  var COL = { camps: '#e65100', hidden: '#1565c0' };
  var layer = L.layerGroup(), loaded = false;
  function card(a) {
    var w = a.words, camp = a.list === 'camps';
    return '<div style="font-size:13px;max-width:330px"><b>' + esc(a.id) + ' · ' + esc(a.name) + '</b><br><small>' + esc(a.district) + ' district</small>' +
      '<p style="margin:6px 0">' + (camp ? 'Short list 1 (rich, well-known camps), number ' + a.rank + ' of 15.' : 'Short list 2 (strong geology, little recorded work), number ' + a.rank + ' of 15.') + '</p>' +
      '<table style="font-size:12px;border-collapse:collapse">' +
      '<tr><td>Points (lead township)</td><td style="text-align:right"><b>' + a.points + '</b></td></tr>' +
      '<tr><td>Assessment files on record</td><td style="text-align:right">' + a.files + '</td></tr>' +
      (camp ? '<tr><td>Files since 2010</td><td style="text-align:right">' + a.recent + '</td></tr><tr><td>Showings graded B or better</td><td style="text-align:right">' + a.strong + '</td></tr>'
            : '<tr><td>Recorded drill holes</td><td style="text-align:right">' + a.holes + '</td></tr><tr><td>Strong showings</td><td style="text-align:right">' + a.strong + '</td></tr>' +
              '<tr><td>Ground that can be got (lead)</td><td style="text-align:right">' + a.gettable + '</td></tr>') +
      '</table>' +
      (w ? '<p style="margin:6px 0 2px"><b>What the reports say</b> (word search, rank ' + w.rank + ' of 15)</p><small>' + w.withSign + ' of ' + w.reports +
           ' downloaded reports mention a good result: gold ' + w.gold + ', base metals ' + w.base + ', lithium ' + w.lithium + ', massive sulphide ' + w.sulphide +
           '. Rough count from scanned text: ranks areas for reading, not a result.</small>' : '') +
      '<p style="margin:6px 0 2px"><b>Best showings</b></p><small>' + a.best.map(esc).join('<br>') + '</small>' +
      '<p style="margin:8px 0 0;color:#a15c00"><small>FIRST DRAFT, Admins only: our points, not a geologist\'s. Outline = where the assessment work on file is, not a township line. ' +
      'Little recorded work means little on the public record, never unexplored.</small></p></div>';
  }
  function load() {
    if (loaded) return; loaded = true;
    fetch('/api/shortlist', { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : null; }).then(function (d) {
      if (!d || !d.areas) return;
      d.areas.forEach(function (a) {
        if (!a.ring) return;
        var c = COL[a.list];
        L.polygon(a.ring, { pane: 'shortlist', color: c, weight: 2, dashArray: a.list === 'hidden' ? '6 4' : null, fillColor: c, fillOpacity: .08 })
          .bindTooltip(a.id + ' · ' + a.name, { sticky: true }).bindPopup(function () { return card(a); }, { maxWidth: 350 }).addTo(layer);
        L.marker(a.mid, { pane: 'shortlist', interactive: false, icon: L.divIcon({ className: '', iconSize: null,
          html: '<span style="background:' + c + ';color:#fff;font:600 11px/1 sans-serif;padding:2px 5px;border-radius:9px;white-space:nowrap">' + esc(a.id) + '</span>' }) }).addTo(layer);
      });
    });
  }
  layer.on('add', load);
  return layer;
}
