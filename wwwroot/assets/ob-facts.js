// The property card on /map (Services/PropertyFacts.cs): click a property in the side list and what has been read from the public reports
// on that ground opens under it. Every line links to its report at its page (data-report / data-page: kg-pdfview.js opens the PDF).
(function () {
  var side = document.querySelector('.ob-side'); if (!side) return;
  var css = document.createElement('style');
  css.textContent = '.ob-facts{background:#fff;border:1px solid var(--line,#ddd);border-radius:4px;margin:-2px 0 10px;padding:10px 12px;font-size:13px;cursor:default}' +
    '.ob-facts h4{margin:0 0 4px;font-size:14px}.ob-facts .rep{border-top:1px solid var(--line,#ddd);margin-top:10px;padding-top:8px}' +
    '.ob-facts table{width:100%;border-collapse:collapse;font-size:12px;margin:4px 0}.ob-facts td{padding:3px 4px 3px 0;vertical-align:top;border-top:1px solid #eee;overflow-wrap:anywhere}' +
    '.ob-facts td.p{white-space:nowrap;text-align:right;padding-right:0}.ob-facts .warn{background:#fff4d6;border-radius:3px;padding:5px 7px;margin:6px 0;font-size:12px}' +
    '.ob-facts .x{float:right;border:0;background:none;font-size:18px;line-height:1;cursor:pointer;padding:2px 6px}.ob-facts p{margin:4px 0}.ob-facts small{display:inline;color:var(--muted,#666)}';
  document.head.appendChild(css);
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function cite(id, page, label) {
    return '<a href="https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/' + encodeURIComponent(id) + '.html" data-report="' + esc(id) + '" data-page="' + (+page || 1) +
      '" target="_blank" rel="noopener">' + esc(label || 'p. ' + page) + '</a>';
  }
  function report(r) {
    var h = '<div class="rep"><b>' + cite(r.id, 1, 'Report ' + r.id) + '</b> <small>' + esc([r.year, r.work, r.pages ? r.pages + ' pages' : ''].filter(Boolean).join(' · ')) + '</small>';
    if (r.summary) h += '<details><summary>What the report is about</summary><p>' + esc(r.summary) + ' ' + cite(r.id, r.summaryPage) + '</p></details>';
    if (r.gold.length) h += '<p><b>Highest gold read</b> <small>(' + r.goldCount + ' gold results read)</small></p><table>' + r.gold.map(function (g) {
      var at = g.from == null ? '' : (g.to == null ? 'at ' + g.from : g.from + '–' + g.to) + (g.iu ? ' ' + g.iu : '');
      return '<tr><td><b>' + esc(g.value) + ' ' + esc(g.unit) + '</b><br><small>about ' + g.gpt + ' g/t</small></td><td>' + esc(g.name) + (at ? '<br><small>' + esc(at) + '</small>' : '') +
        (g.conf && g.conf !== 'high' ? '<br><small>' + esc(g.conf) + ' confidence</small>' : '') + '</td><td class="p">' + cite(r.id, g.page) + '</td></tr>';
    }).join('') + '</table>';
    else h += '<p><small>' + (r.goldCount ? r.goldCount + ' gold results read, none above trace.' : 'No gold results read.') + '</small></p>';
    if (r.holes.length) h += '<p><b>Drill holes</b> ' + r.holes.map(function (x) {
      return esc(x.name) + (x.length ? ' <small>(' + esc(x.length) + (x.lu ? ' ' + esc(x.lu) : '') + ')</small>' : '') + ' ' + cite(r.id, x.page);
    }).join(', ') + (r.holeCount > r.holes.length ? ' <small>and ' + (r.holeCount - r.holes.length) + ' more</small>' : '') + '</p>';
    return h + '</div>';
  }
  var open = null;
  function close() { if (open) { open.remove(); open = null; } }
  function show(li) {
    var name = li.getAttribute('data-name'), was = open && open.dataset.facts === name; close(); if (was) return;
    var box = open = document.createElement('li'); box.className = 'ob-facts'; box.dataset.facts = name; box.style.borderLeft = '4px solid var(--gold)'; box.textContent = 'Loading…';
    li.after(box);
    fetch('/api/facts/property?name=' + encodeURIComponent(name), { credentials: 'same-origin' }).then(function (r) { if (!r.ok) throw 0; return r.json(); }).then(function (d) {
      var n = d.reports.length;
      box.innerHTML = '<button type="button" class="x" aria-label="Close">×</button><h4>Read from public reports</h4>' +
        (!d.outline ? '<p>This property has no outline on the map yet, so reports can\'t be matched to it.</p>'
          : !n ? '<p>No report on this ground has been read yet.</p>'
          : '<p>' + n + (n === 1 ? ' report' : ' reports') + ' whose work area touches this ground. Some of the work may be outside it.</p><div class="warn">' + (d.test ? '<b>Test data.</b> ' : '') +
            'Read by AI and not checked by a person. Open the page before relying on a number.</div>' + d.reports.map(report).join(''));
    }).catch(function () { box.textContent = 'That didn\'t load. Click the property to try again.'; if (open === box) box.dataset.facts = ''; });
    box.addEventListener('click', function (e) { if (e.target.closest('.x')) close(); });
  }
  side.querySelectorAll('li[data-name]').forEach(function (li) {
    li.tabIndex = 0; li.setAttribute('role', 'button');
    li.addEventListener('click', function () { show(li); });
    li.addEventListener('keydown', function (e) { if (e.target === li && (e.key === 'Enter' || e.key === ' ')) { e.preventDefault(); li.click(); } });
  });
})();
