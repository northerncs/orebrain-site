// The property card on /map (Services/PropertyFacts.cs): click a property (side list or map) and what has been read from the public reports
// on that ground opens in the Details view (obFacts, called by propCard in Pages/Map/Index.cshtml). Every line links to its report at its page (data-report / data-page: kg-pdfview.js opens the PDF).
(function () {
  window.OBFacts = { report: report, cite: cite };   // also used by Rank my property (ob-rank.js)
  var css = document.createElement('style');
  css.textContent = '.ob-facts{margin:12px 0 0;padding:10px 0 0;border-top:1px solid var(--line,#ddd);font-size:13px;cursor:default}' +
    '.ob-facts h4{margin:0 0 4px;font-size:14px}.ob-facts .rep{border-top:1px solid var(--line,#ddd);margin-top:10px;padding-top:8px}' +
    '.ob-facts table{width:100%;border-collapse:collapse;font-size:12px;margin:4px 0}.ob-facts td{padding:3px 4px 3px 0;vertical-align:top;border-top:1px solid #eee;overflow-wrap:anywhere}' +
    '.ob-facts td:first-child{width:84px}.ob-facts td.p{white-space:nowrap;text-align:right;padding-right:0}.ob-facts .warn{background:#fff4d6;border-radius:3px;padding:5px 7px;margin:6px 0;font-size:12px}' +
    '.ob-facts .x{float:right;border:0;background:none;font-size:18px;line-height:1;cursor:pointer;padding:2px 6px}.ob-facts p{margin:4px 0}.ob-side .ob-facts small{display:inline;margin:0;color:var(--muted,#666)}';
  document.head.appendChild(css);
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function cite(id, page, label) {
    var m = /^(.+)-(\d+)$/.exec(id || ''), base = m ? m[1] : id;   // "20000013644-4" = that report's 4th PDF
    return '<a href="https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/' + encodeURIComponent(base) + '.html" data-report="' + esc(base) + '" data-page="' + (+page || 1) +
      (m ? '" data-part="' + m[2] : '') + '" target="_blank" rel="noopener">' + esc(label || 'p. ' + page) + '</a>';
  }
  function goldTable(r, list) {
    return '<table>' + list.map(function (g) {
      var at = g.from == null ? '' : (g.to == null ? 'at ' + g.from : g.from + '–' + g.to) + (g.iu ? ' ' + g.iu : '');
      return '<tr><td><b>' + esc(g.value) + ' ' + esc(g.unit) + '</b><br><small>' + (g.whole ? 'lab, whole sample' : 'about ' + g.gpt + ' g/t') + (g.quoted ? '<br>quoted from older work' : '') + '</small></td><td>' + esc(g.name) + (at ? '<br><small>' + esc(at) + '</small>' : '') +
        (g.person ? '<br><small style="color:#1d7a3a">✓ checked by a person against the page</small>' : g.ok ? '<br><small style="color:#1d7a3a">✓ second read matched</small>' : '') + (g.on !== null ? '' : '<br><small>Place not confirmed: may be off this ground</small>') + (g.note ? '<br><small>' + esc(g.note) + '</small>' : '') +
        (g.conf && g.conf !== 'high' ? '<br><small>' + esc(g.conf) + ' confidence</small>' : '') +
        (g.others && g.others.length ? '<br><small>Also printed: ' + g.others.map(function (o) {
          return esc(o.gpt) + ' g/t' + (o.label ? ' ' + esc(o.label) : '') + ' (' + o.pages.map(function (p) { return cite(r.id, p); }).join(', ') + ')';
        }).join('; ') + '</small>' : '') + '</td><td class="p">' + cite(r.id, g.page) + '</td></tr>';
    }).join('') + '</table>';
  }
  function report(r) {
    var h = '<div class="rep"><b>' + cite(r.id, 1, 'Report ' + r.id.replace(/-(\d+)$/, ', part $1')) + '</b> <small>' + esc([r.year, r.work, r.pages ? r.pages + ' pages' : ''].filter(Boolean).join(' · ')) + '</small>';
    if (r.summary) h += '<details><summary>What the report is about</summary><p>' + esc(r.summary) + ' ' + cite(r.id, r.summaryPage) + '</p></details>';
    if (r.gold.length) h += '<p><b>Highest gold read</b> <small>(' + r.goldCount + ' gold results read)</small></p>' + goldTable(r, r.gold);
    else h += '<p><small>' + (!r.goldCount ? 'No gold results read.' : r.goldCount + ' gold results read, ' + (r.lowCount ? 'none above trace that were read with confidence.' : 'none above trace, or the unit is unclear.')) + '</small></p>';
    if (r.lowCount) h += '<details><summary><small>' + r.lowCount + (r.lowCount === 1 ? ' value' : ' values') + ' left out: low confidence</small></summary><p><small>Hard to read or doubtful on the page. Don\'t use without checking.' +
      (r.lowCount > r.lowGold.length ? ' Highest ' + r.lowGold.length + ' shown.' : '') + '</small></p>' + goldTable(r, r.lowGold) + '</details>';
    var left = (r.off ? [r.off + (r.off === 1 ? ' result' : ' results') + ' from drill holes that start outside this ground'] : []).concat(r.why || []);
    if (left.length) h += '<p><small>Left out: ' + esc(left.join('; ')) + '.</small></p>';
    if (r.holes.length) h += '<p><b>Drill holes</b> ' + r.holes.map(function (x) {
      return esc(x.name) + (x.length ? ' <small>(' + esc(x.length) + (x.lu ? ' ' + esc(x.lu) : '') + ')</small>' : '') + ' ' + cite(r.id, x.page);
    }).join(', ') + (r.holeCount > r.holes.length ? ' <small>and ' + (r.holeCount - r.holes.length) + ' more</small>' : '') + '</p>';
    return h + '</div>';
  }
  // Samples traced to the spot they were taken (empty except on a development PC)
  if (!document.querySelector('.ob-side')) return;
  var map = window.obMap;
  if (map && window.L) fetch('/api/facts/spots', { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : []; }).then(function (list) {
    list.forEach(function (s) {
      L.marker([s.lat, s.lon], { title: s.title, alt: s.title, icon: L.divIcon({ className: '', iconSize: [24, 24], iconAnchor: [12, 12],
        html: '<span style="display:block;width:24px;height:24px;line-height:24px;text-align:center;font-size:24px;color:#ffc400;text-shadow:0 0 2px #000,0 0 2px #000,0 0 3px #000">★</span>' }) })
        .bindPopup('<b>' + esc(s.title) + '</b><p style="margin:6px 0">' + esc(s.text) + '</p>' + (s.caution ? '<p style="margin:6px 0"><b>Keep in mind:</b> ' + esc(s.caution) + '</p>' : '') +
          '<p style="margin:6px 0"><small>' + esc(s.place) + '</small></p><p style="margin:6px 0">' + s.sources.map(function (c) { return cite(c.id, c.page, c.label); }).join('<br>') +
          '</p><small>Read by AI, not checked by a person.</small>', { maxWidth: 300 }).addTo(map);
    });
  }).catch(function () { });
  // obFacts(name, box): fills box (in the /map Details view, wwwroot/assets/ob-panel.js) with what was read on that property
  window.obFacts = function (name, box) {
    box.classList.add('ob-facts'); box.textContent = 'Loading what was read from the reports…';
    fetch('/api/facts/property?name=' + encodeURIComponent(name), { credentials: 'same-origin' }).then(function (r) { if (!r.ok) throw 0; return r.json(); }).then(function (d) {
      var n = d.reports.length, near = d.reports.filter(function (r) { return r.edge; }), main = d.reports.filter(function (r) { return !r.edge; });
      box.innerHTML = known(d.known || []) + '<h4>Read from public reports</h4>' +
        (!d.outline ? '<p>This property has no outline on the map yet, so reports can\'t be matched to it.</p>'
          : !n ? '<p>No report on this ground has been read yet.</p>'
          : '<p>' + n + (n === 1 ? ' report' : ' reports') + ' whose work area touches this ground. Some of the work may be outside it.</p><div class="warn">' + (d.test ? '<b>AI-read, unverified.</b> ' : '') +
            (d.checkedOnly ? 'Read by AI. Only figures that a second AI reading of the same page matched are shown; ' + (d.reports.some(function (r) { return r.gold.some(function (g) { return g.person; }); }) ? 'those marked “checked by a person” were also read off the page by a person. ' : 'no person has checked them yet. ') + 'Historical assessment data, not NI 43-101 resources. Open the page before relying on a number.</div>'
              : 'Read by AI and not checked by a person. Open the page before relying on a number. “Second read matched” means AI read the page a second time and the number matched.</div>') + main.map(report).join('') +
            (near.length ? '<details class="rep"><summary><b>' + near.length + (near.length === 1 ? ' report' : ' reports') + ' that only touch the edge</b></summary><p><small>Less than 5% of the work area is on this ground, so these results are most likely from next door.</small></p>' + near.map(report).join('') + '</details>' : ''));
    }).catch(function () { box.textContent = 'That didn\'t load. Click the property again to try again.'; });
  };
  // Hand-checked published results by place (Data/Seed/known-results.json via Services/KnownResults.cs): inside the outline, then within 3 km
  function known(list) {
    var on = list.filter(function (x) { return !x.km; }), near = list.filter(function (x) { return x.km; });
    function rows(l, showKm) {
      return '<table>' + l.map(function (x) {
        return '<tr><td>' + (showKm ? '<b>' + esc(x.km) + ' km</b><br>' : '') + '<small>' + (x.kind === 'historic' ? 'historic figure' : 'lab assay') + '</small></td><td>' + esc(x.place) + '<br><b>' + esc(x.what) + '</b>' +
          (x.note ? '<br><small>' + esc(x.note) + '</small>' : '') + '<br><small style="color:#1d7a3a">✓ checked against page</small></td><td class="p">' + cite(x.report, x.page) + '</td></tr>';
      }).join('') + '</table>';
    }
    return (on.length ? '<div class="rep"><h4>Published results on this ground</h4><p><small>Figures printed in public reports, each checked against its page. Historic figures are not current resources.</small></p>' + rows(on, false) + '</div>' : '') +
      (near.length ? '<div class="rep"><h4>Next door, not on this ground</h4><p><small>Published results within 3 km of this property. They show what the neighbouring ground holds, not what this ground holds.</small></p>' + rows(near, true) + '</div>' : '');
  }
})();
