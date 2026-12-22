// "Ask the Brain" box on /map (Services/AskBrain.cs, GET /api/ask): a typed question, how it was read, the words it did not use, and rows that
// each link to their source. The matches show as pink dots on the map. No AI: the server reads the question with plain rules.
(function () {
  var form = document.getElementById('ob-ask'), map = window.obMap; if (!form || !map) return;
  var css = document.createElement('style');
  css.textContent = '#ob-ask{display:flex;gap:6px;margin:0}#ob-ask input{flex:1;min-width:0;font:inherit;font-size:14px;padding:7px 9px;border:1px solid var(--line,#ccc);border-radius:4px}' +
    '.ob-ask-ex{display:flex;flex-wrap:wrap;gap:4px;margin:6px 0 0}.ob-ask-ex button{font:inherit;font-size:12px;text-align:left;padding:3px 8px;border:1px solid var(--line,#ccc);background:#fff;border-radius:12px;cursor:pointer}' +
    '#ob-ask-out{font-size:13px;margin-top:8px}#ob-ask-out p{margin:6px 0}#ob-ask-out .x{float:right;border:0;background:none;font-size:18px;line-height:1;cursor:pointer;padding:2px 6px}' +
    '#ob-ask-out .chip{display:inline-block;background:#e8eaf0;color:#1d2730;border-radius:3px;padding:1px 6px;margin:0 4px 4px 0;font-size:12px}' +
    '#ob-ask-out .warn{background:#fff4d6;color:#1d2730;border-radius:3px;padding:6px 8px}#ob-ask-out .note{font-size:12px;color:var(--muted,#666)}' +
    '.ob-side li.hit{border-left-color:#d81b60;overflow-wrap:anywhere}.ob-side li.hit:focus-visible{outline:2px solid #1f6feb}';
  document.head.appendChild(css);
  map.createPane('ask'); map.getPane('ask').style.zIndex = 620;
  var layer = L.layerGroup(), out = document.getElementById('ob-ask-out'), input = form.querySelector('input'), seq = 0;

  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function src(s) {
    if (s.report) return '<a href="https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/' + encodeURIComponent(s.report) + '.html" data-report="' + esc(s.report) + '"' +
      (s.page ? ' data-page="' + (+s.page) + '"' : '') + ' target="_blank" rel="noopener">' + esc(s.label) + '</a>';
    return /^https?:\/\//.test(s.href || '') ? '<a href="' + esc(s.href) + '" target="_blank" rel="noopener">' + esc(s.label) + '</a>' : esc(s.label);
  }
  function dist(r) { return r.km == null || !r.near ? '' : r.km < 0.05 ? 'On or touching ' + r.near : r.km.toFixed(1) + ' km from ' + r.near; }
  function body(r) { return '<b>' + esc(r.title) + '</b><small>' + esc(r.line) + '</small>' + (dist(r) ? '<small>' + esc(dist(r)) + '</small>' : '') + '<small>Source: ' + src(r.src) + '</small>'; }
  function legend() { return map.getSize().x > 700 ? [265, 10] : [10, 10]; }   // keep clear of the legend on the left
  function clear() { seq++; layer.clearLayers(); layer.remove(); out.innerHTML = ''; }
  function goTo(r) {
    map.setView([r.lat, r.lon], Math.max(map.getZoom(), 13), { animate: false });
    L.popup({ maxWidth: 290, autoPanPaddingTopLeft: legend() }).setLatLng([r.lat, r.lon]).setContent('<div class="ob-pop">' + body(r).replace(/<small>/g, '<br><small>') + '</div>').openOn(map);
  }

  function ask(q) {
    q = q.trim(); if (!q) return;
    input.value = q; clear(); var my = seq; out.textContent = 'Looking…'; map.closePopup();
    fetch('/api/ask?q=' + encodeURIComponent(q), { credentials: 'same-origin' }).then(function (r) { if (!r.ok) throw 0; return r.json(); }).then(function (a) {
      if (my !== seq) return;
      out.innerHTML = '<button type="button" class="x" aria-label="Clear the answer">×</button><p><b>' + esc(a.headline) + '</b></p>' +
        (a.unused.length ? '<p class="warn"><b>Not used in this answer:</b> ' + a.unused.map(esc).join(', ') + '</p>' : '') +
        (a.read.length ? '<div><small>I read that as:</small><br>' + a.read.map(function (x) { return '<span class="chip">' + esc(x) + '</span>'; }).join('') + '</div>' : '') +
        a.notes.map(function (n) { return '<p class="note">' + esc(n) + '</p>'; }).join('') + '<ul></ul>' +
        (a.total > a.rows.length ? '<p class="note">Showing the first ' + a.rows.length + ' of ' + a.total.toLocaleString('en-CA') + (a.points.length < a.total ? '; the map shows ' + a.points.length.toLocaleString('en-CA') : '') + '.</p>' : '');
      out.querySelector('.x').addEventListener('click', function () { clear(); input.focus(); });
      var ul = out.querySelector('ul');
      a.rows.forEach(function (r) {
        var li = document.createElement('li'); li.className = 'hit'; li.innerHTML = body(r); ul.appendChild(li);
        if (r.lat == null) { li.classList.add('off'); return; }
        li.tabIndex = 0;
        li.addEventListener('click', function (e) { if (!e.target.closest('a')) goTo(r); });
        li.addEventListener('keydown', function (e) { if (e.target === li && (e.key === 'Enter' || e.key === ' ')) { e.preventDefault(); goTo(r); } });
      });
      var dots = L.canvas({ pane: 'ask', tolerance: 3 }), at = {};
      a.rows.forEach(function (r) { at[r.lat + ',' + r.lon] = r; });
      a.points.forEach(function (p) {
        var r = at[p[0] + ',' + p[1]], m = L.circleMarker(p, { pane: 'ask', renderer: dots, radius: r ? 6 : 4, color: '#fff', weight: 1.5, fillColor: '#d81b60', fillOpacity: .95, interactive: !!r });
        if (r) m.on('click', function (e) { L.DomEvent.stopPropagation(e); goTo(r); });
        m.addTo(layer);
      });
      if (a.points.length) { layer.addTo(map); map.fitBounds(L.latLngBounds(a.points).pad(0.1), { maxZoom: 13, animate: false, paddingTopLeft: legend() }); }
    }).catch(function () { if (my === seq) out.innerHTML = '<p class="warn">The search didn\'t go through. Try again in a moment.</p>'; });
  }
  form.addEventListener('submit', function (e) { e.preventDefault(); ask(input.value); });
  document.querySelectorAll('.ob-ask-ex button').forEach(function (b) { b.addEventListener('click', function () { ask(b.textContent); }); });
})();
