// "Why this score" panel (2026-12-25, Graham: "Start step 1", Knowledge Base\2026-12-25-best-of-each-plan.md). Data: /api/rank/why (Services/ScoreWhy.cs).
// Any page can use it, nothing is hooked in by this file:
//   OBWhy.html(data)                -> the panel's HTML for one record (from /api/rank/why)
//   OBWhy.load(id | {lat, lon, family}) -> Promise of the data
//   OBWhy.into(el, id | {lat, lon})  -> loads and draws it inside el
// Report pages are cited the site's way (data-report / data-page, kg-pdfview.js opens them). Each line's share of the score is shown, never the weights.
(function () {
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  var COVER = { 'Well covered': '#1a7f37', 'Partly covered': '#9a6700', 'Thin data': '#b3261e' };

  function load(q) {
    var u = typeof q === 'string' ? 'id=' + encodeURIComponent(q)
      : 'lat=' + q.lat + '&lon=' + q.lon + (q.family ? '&family=' + encodeURIComponent(q.family) : '');
    return fetch('/api/rank/why?' + u, { credentials: 'same-origin' }).then(function (r) {
      return r.json().catch(function () { return { error: 'No answer (' + r.status + ').' }; }).then(function (d) { if (!r.ok && !d.error) d.error = 'No answer (' + r.status + ').'; return d; });
    });
  }

  function html(d) {
    if (!d || d.error) return '<p class="obw-err">' + esc(d && d.error || 'Nothing to show.') + '</p>';
    var groups = [], by = {};
    d.lines.forEach(function (l) { var g = l.group || ''; if (!by[g]) { by[g] = []; groups.push(g); } by[g].push(l); });
    var name = d.name || 'Named after a person';
    var h = '<div class="obw">' +
      '<div class="obw-head"><b>' + esc(name) + '</b> <span class="obw-grade">' + esc(d.grade || '–') + '</span>' +
      (d.score != null ? ' <span class="obw-sc">' + d.score + ' / 100</span>' : '') +
      (d.rank ? '<div class="obw-sub">Place ' + Number(d.rank).toLocaleString('en-CA') + ' of ' + Number(d.of).toLocaleString('en-CA') + ' · ' + esc(d.status) + ' · ' + esc(d.metals) + '</div>' : '') +
      (d.under ? '<div class="obw-sub">Grouped under a better record within 500 m; its place is shown.</div>' : '') + '</div>' +
      '<div class="obw-cover" style="border-color:' + (COVER[d.coverLabel] || '#888') + '"><b style="color:' + (COVER[d.coverLabel] || '#888') + '">' + esc(d.coverLabel) +
      '</b>: ' + d.evidenceOn + ' of ' + d.evidenceOf + ' kinds of direct evidence on record here.<ul>' +
      d.evidence.map(function (e) { return '<li class="' + (e.has ? 'on' : 'off') + '">' + (e.has ? '✓ ' : '✗ ') + esc(e.label) + '</li>'; }).join('') + '</ul>' +
      (d.evidenceOn <= 1 ? '<p>The score rests mostly on the geology around it. Treat it as a lead to check, not a result.</p>' : '') + '</div>' +
      '<table class="obw-t"><thead><tr><th>Line</th><th class="num">Share of score</th><th>Why, for this record</th></tr></thead><tbody>';
    groups.forEach(function (g) {
      h += '<tr class="obw-g"><td colspan="3">' + esc(g.replace(/^\d+\.\s*/, '')) + '</td></tr>';
      by[g].forEach(function (l) {
        var bar = l.measured && l.of ? '<span class="obw-bar"><i style="width:' + Math.round(100 * l.points / l.of) + '%"></i></span>' : '';
        var src = l.report ? ' · <a href="#" data-report="' + esc(l.report) + '" data-page="' + (l.page || 1) + '">report ' + esc(l.report) + ', page ' + (l.page || 1) + '</a>' : '';
        h += '<tr' + (l.measured ? '' : ' class="obw-no"') + '><td>' + esc(l.label) + (l.kind === 'practical' ? ' <small>(can it be got)</small>' : '') + '</td>' +
          '<td class="num">' + (l.measured ? l.points + ' <small>of ' + l.of + '</small>' + bar : '<small>not measured</small>') + '</td>' +
          '<td>' + esc(l.why || '') + src +
          '<details><summary>How it is measured, and the source</summary><p>' + esc(l.levels || '') + '</p><p><i>' + esc(l.source || '') + '</i></p></details></td></tr>';
      });
    });
    h += '</tbody></table><p class="obw-note">Lines not measured here are left out of this record\'s score, so they neither help nor hurt it. Graded ' +
      esc((d.built || '').slice(0, 10)) + ' from public records' + (d.link ? '; <a href="' + esc(d.link) + '" target="_blank" rel="noopener">the province\'s record</a>' : '') + '.</p></div>';
    return h;
  }

  var css = '.obw{font:14px/1.4 system-ui,sans-serif;color:#1c2330}.obw-head{margin:0 0 8px}.obw-grade{display:inline-block;min-width:22px;text-align:center;font-weight:700;background:#171e28;color:#f2b631;border-radius:5px;padding:0 6px}' +
    '.obw-sc{color:#5b6270}.obw-sub{color:#5b6270;font-size:13px}.obw-cover{border-left:4px solid;padding:6px 10px;background:#f6f7f9;margin:0 0 10px}.obw-cover ul{margin:4px 0 0;padding-left:4px;list-style:none}' +
    '.obw-cover li.off{color:#8a8f98}.obw-cover p{margin:6px 0 0}.obw-t{width:100%;border-collapse:collapse}.obw-t th,.obw-t td{border-bottom:1px solid #e3e5e8;padding:5px 6px;vertical-align:top;text-align:left}' +
    '.obw-t .num{text-align:right;white-space:nowrap}.obw-g td{background:#eef0f3;font-weight:600}.obw-no td{color:#8a8f98}.obw-bar{display:block;height:4px;background:#e3e5e8;border-radius:2px;margin-top:3px}' +
    '.obw-bar i{display:block;height:100%;background:#f2b631;border-radius:2px}.obw-t details summary{cursor:pointer;color:#3b6fb6;font-size:12px}.obw-note,.obw-err{color:#5b6270;font-size:12px}';
  if (!document.getElementById('obw-css')) { var st = document.createElement('style'); st.id = 'obw-css'; st.textContent = css; document.head.appendChild(st); }

  window.OBWhy = {
    load: load, html: html,
    into: function (el, q) { el.innerHTML = '<p class="obw-note">Loading why this score…</p>'; return load(q).then(function (d) { el.innerHTML = html(d); return d; }); },
  };
})();
