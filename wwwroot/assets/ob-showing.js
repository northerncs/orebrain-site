// The card for one mine or showing (MDI), shared by /map and /map/3d. obShowing(id, lat, lon, set): set(html) is called each time a part arrives
// (the record and what is around it: /api/geo/mdi/{id} in Services/ShowingCard.cs; the heat-map rank; who holds the ground, asked live).
// A card replaced by another click stops updating (the caller's set is not called again once obShowing is called for another dot).
(function () {
  var turn = 0, css = document.createElement('style');
  css.textContent = '.ob-show-sub{margin:0 0 4px;color:#444}.ob-show-badge{display:inline-block;font-size:12px;background:#fde7d6;color:#7a3300;border-radius:3px;padding:0 6px}' +
    '.ob-show-tiles{display:grid;grid-template-columns:repeat(3,1fr);gap:6px;margin:10px 0}.ob-show-tiles div{background:#f3f5f8;border-radius:6px;padding:6px 4px;text-align:center;line-height:1.2}' +
    '.ob-show-tiles b{display:block;font-size:17px}.ob-show-tiles span{font-size:11px;color:#555}.ob-show .ob-show-p{margin:8px 0}' +
    '.ob-show details{border-top:1px solid #e3e6ea;padding:6px 0;font-size:13px}.ob-show summary{cursor:pointer;font-weight:600}.ob-show details[open] summary{margin-bottom:4px}';
  document.head.appendChild(css);
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function yrs(a, b) { return a && b && a !== b ? a + '–' + b : (b || a || ''); }
  function many(n, one) { return n + ' ' + one + (n === 1 ? '' : 's'); }
  function get(u) { return fetch(u, { credentials: 'same-origin' }).then(function (r) { if (r.status === 204) return null; if (!r.ok) throw r.status; return r.json(); }); }
  function report(a) {   // opens the report's PDF in the pop-up (kg-pdfview.js); Ctrl-click = the province's record page
    var href = 'https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/' + encodeURIComponent(a.techId) + '.html';
    return '<a href="' + href + '" data-report="' + esc(a.techId) + '" target="_blank" rel="noopener">' + esc(a.techId) + '</a>' + (a.year ? ' (' + a.year + ')' : '') +
      (a.work ? ' · ' + esc(a.work.replace(/\b[A-Z0-9]{2,} \(([^)]*)\)/g, '$1').split(',').slice(0, 2).join(', ')) : '') + (a.forWho ? ' · ' + esc(a.forWho) : '');
  }
  window.obShowing = function (id, lat, lon, set) {
    var my = ++turn, d = null, rank, ground;
    function draw() {
      if (my !== turn) return;
      if (!d) { set('Loading…'); return; }
      var h = d.holes, r = d.reports;
      // most needed first: what it is, three numbers, who holds the ground; the long lists fold away; sources last
      var tile = function (v, t) { return '<div><b>' + v + '</b><span>' + t + '</span></div>'; };
      set('<div class="ob-pop ob-show"><b>' + esc(d.name || 'Named after a person') + '</b>' +
        '<div class="ob-show-sub">' + (d.status ? '<span class="ob-show-badge">' + esc(d.status) + '</span> ' : '') + esc(d.kind || '') + '</div>' +
        (d.primary ? '<div>' + esc(d.primary) + '</div>' : '') +
        (d.township || d.district ? '<small>' + esc([d.township ? d.township + ' township' : '', d.district ? d.district + ' district' : ''].filter(Boolean).join(', ')) + '</small>' : '') +
        '<div class="ob-show-tiles">' + tile(h.count, 'drill holes within 500 m') + tile(h.deepest ? h.deepest + ' m' : '–', 'deepest hole') + tile(r.count, 'assessment reports') + '</div>' +
        (rank ? '<p class="ob-show-p"><b>Where to look</b> <span style="background:#b3261e;color:#fff;border-radius:3px;padding:0 4px;font-size:10px">FIRST DRAFT</span><br>' + rank + '</p>' : '') +
        '<p class="ob-show-p"><b>Ground</b><br>' + (ground || 'Checking the province\'s claim map…') + '</p>' +
        (h.count ? '<details><summary>Drill holes within 500 m (' + h.count + ')</summary>' + (yrs(h.first, h.last) ? 'Drilled ' + yrs(h.first, h.last) + '. ' : '') +
          (h.firms.length ? 'Mostly by ' + esc(h.firms.join(', ')) + '.' : '') + '</details>' : '') +
        (r.recent.length ? '<details><summary>Assessment reports (' + r.count + (yrs(r.first, r.last) ? ', ' + yrs(r.first, r.last) : '') + ')</summary>' + (r.count > r.recent.length ? 'Latest ' + r.recent.length + ':<br>' : '') + r.recent.map(report).join('<br>') + '</details>' : '') +
        (d.otherNames.length || d.secondary ? '<details><summary>Other names and metals</summary>' + (d.otherNames.length ? 'Also called ' + esc(d.otherNames.join(', ')) + '.' : '') +
          (d.secondary ? (d.otherNames.length ? '<br>' : '') + 'Also: ' + esc(d.secondary) : '') + '</details>' : '') +
        '<span class="src">' + esc(d.id) + (/^https?:/.test(d.link || '') ? ' · <a href="' + esc(d.link) + '" target="_blank" rel="noopener">Mineral inventory record</a>' : '') +
        '<br>Mineral Deposit Inventory, drill holes and assessment files: Ontario Geological Survey. Claims: MLAS, read just now.</span></div>');
    }
    draw();
    get('/api/geo/mdi/' + encodeURIComponent(id)).then(function (x) { d = x; draw(); }).catch(function () { if (my === turn) set('<div class="ob-pop">This record didn\'t load. Click the dot again to try again.</div>'); });
    get('/api/geo/prospect/at?lat=' + lat.toFixed(5) + '&lon=' + lon.toFixed(5) + '&view=all').then(function (c) {
      if (!c) return; var top = Math.max(0.1, 100 - c.pct); rank = 'This spot is in the top ' + (top < 1 ? top.toFixed(1) : Math.round(top)) + '% of the ' + (c.area || 'Kirkland Lake–Larder Lake belt') + '.'; draw();
    }).catch(function () { });
    get('/api/geo/holders/at?lat=' + lat.toFixed(6) + '&lon=' + lon.toFixed(6)).then(function (g) {
      var seen = {}, rows = [];
      (g.pieces || []).forEach(function (p) {
        var who = p.holders.map(function (x) { return x.name + (x.pct && x.pct < 100 ? ' ' + Math.round(x.pct) + '%' : ''); }).join(', ') || 'Holder not given';
        var k = who + '|' + p.kind + '|' + (p.part || ''); if (seen[k]) return; seen[k] = 1;
        rows.push(esc(who) + ' <small>(' + esc(p.kind) + (p.due ? ', due ' + esc(String(p.due).slice(0, 10)) : '') + ')</small>' + (p.part ? '<br><small><b>Part of ' + esc(p.part) + '</b></small>' : ''));
      });
      ground = rows.length ? rows.join('<br>') : 'No claim, lease or patent at this exact point. That doesn\'t make it open: it may be private land or closed to staking. Check the province\'s staking grid.';
      draw();
    }).catch(function () { ground = 'The province\'s claim map didn\'t answer.'; draw(); });
  };
})();
