// The /map side panel (2026-12-22, Graham: "not a nice interface to find and navigate"): tabs, a search box, and one Details view that takes the
// place of every pop-up on the map. Leaflet's L.Popup.openOn is patched for this map only, so every card the page and its scripts already make
// (ob-showing.js, ob-claims.js, ob-targets.js, ob-ask.js, the heat map, deals, drill holes...) lands in the panel instead of on top of the map.
// A ring marks the spot that was clicked; "Also at this spot" lists the other things under the click (o.also(latlng) gives them).
// obPanel(map, { esc, also }) -> { show(content, latlng), close(), tab(name) }
window.obPanel = function (map, o) {
  var side = document.querySelector('.ob-side'), body = side.querySelector('.ob-side-body'), det = side.querySelector('.ob-details'),
      detIn = det.querySelector('.ob-det-in'), alsoBox = det.querySelector('.ob-also'), tabs = side.querySelectorAll('.ob-tabs [data-tab]');
  var cur = null, ring = null, lastClick = null, scrollKeep = 0, esc = o.esc;
  map.createPane('obRing'); map.getPane('obRing').style.zIndex = 645; map.getPane('obRing').style.pointerEvents = 'none';

  // ---- tabs ----
  function tab(name, quiet) {
    close();
    tabs.forEach(function (b) { var on = b.getAttribute('data-tab') === name; b.setAttribute('aria-selected', on); b.tabIndex = on ? 0 : -1; });
    body.querySelectorAll('.ob-tab').forEach(function (s) { s.hidden = s.getAttribute('data-tab') !== name; });
    body.scrollTop = 0;
    if (!quiet) side.dispatchEvent(new CustomEvent('ob-tab', { detail: name }));
  }
  tabs.forEach(function (b, i) {
    b.addEventListener('click', function () { tab(b.getAttribute('data-tab')); });
    b.addEventListener('keydown', function (e) {   // arrow keys move along the tab row
      var d = e.key === 'ArrowRight' ? 1 : e.key === 'ArrowLeft' ? -1 : 0; if (!d) return;
      var vis = Array.prototype.filter.call(tabs, function (x) { return !x.hidden; }), j = (vis.indexOf(b) + d + vis.length) % vis.length;
      vis[j].focus(); vis[j].click(); e.preventDefault();
    });
  });

  // ---- the Details view ----
  function render() {
    if (!cur) return;
    var c = cur._content; if (typeof c === 'function') c = c(cur._source || cur);
    if (c && c.nodeType) { detIn.textContent = ''; detIn.appendChild(c); } else detIn.innerHTML = c == null ? '' : c;
  }
  function open(p) {
    if (!cur) scrollKeep = body.scrollTop;
    cur = p; map._popup = p;
    body.hidden = true; det.hidden = false; det.scrollTop = 0; side.classList.add('ob-has-det');
    render();
    var ll = p._latlng;
    if (ring) { map.removeLayer(ring); ring = null; }
    if (ll) ring = L.featureGroup([L.circleMarker(ll, { pane: 'obRing', radius: 13, color: '#fff', weight: 5, fill: false, interactive: false }),
      L.circleMarker(ll, { pane: 'obRing', radius: 13, color: '#1f6feb', weight: 2.5, fill: false, interactive: false })]).addTo(map);
    // what else is under the click: only for a click on the map (or a hop from this list), not for a list row that flew here
    var at = lastClick && Date.now() - lastClick.t < 1500 ? lastClick.ll : null; lastClick = null;
    alsoBox.textContent = '';
    var more = at && o.also ? o.also(at, p) : [];
    if (more.length) {
      var h = document.createElement('h4'); h.textContent = 'Also at this spot'; alsoBox.appendChild(h);
      more.forEach(function (x) {
        var b = document.createElement('button'); b.type = 'button'; b.className = 'ob-chip';
        b.innerHTML = (x.color ? '<i style="background:' + x.color + '"></i>' : '') + '<span>' + esc(x.kind) + '</span> ' + esc(x.label);
        b.addEventListener('click', function () { lastClick = { t: Date.now(), ll: at }; x.go(); });
        alsoBox.appendChild(b);
      });
    }
    map.fire('popupopen', { popup: p });
    if (window.matchMedia('(max-width:760px)').matches) {   // phones: the card covers the lower part of the screen, so the spot moves up out from under it
      det.querySelector('.ob-back').focus({ preventScroll: true });
      if (ll) { var y = map.latLngToContainerPoint(ll).y, top = window.innerHeight * .42 - map.getContainer().getBoundingClientRect().top;
        if (y > top - 30) map.panBy([0, y - top * .45]); }
    }
  }
  function close() {
    if (!cur) return;
    var p = cur; cur = null; if (map._popup === p) map._popup = null;
    det.hidden = true; body.hidden = false; side.classList.remove('ob-has-det'); body.scrollTop = scrollKeep;
    if (ring) { map.removeLayer(ring); ring = null; }
    map.fire('popupclose', { popup: p });
  }
  det.querySelector('.ob-back').addEventListener('click', close);
  document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && cur && !document.querySelector('.kg-pdf-open')) close(); });
  map.on('preclick', function (e) { lastClick = { t: Date.now(), ll: e.latlng }; });
  // phones: the side list sits under the map, so a tap on a property, an Ask answer or a deal moved a map that was scrolled off screen.
  // Within 1.5 s of a tap in the panel, if the map moves or a card opens while more than half the map is off screen, scroll the map back up.
  var sideTap = 0;
  side.addEventListener('click', function () { sideTap = Date.now(); }, true);
  map.on('movestart popupopen', function () {
    if (Date.now() - sideTap > 1500 || !window.matchMedia('(max-width:760px)').matches) return;
    var r = map.getContainer().getBoundingClientRect(), seen = Math.min(r.bottom, window.innerHeight) - Math.max(r.top, 0);
    if (seen < r.height / 2) map.getContainer().scrollIntoView({ block: 'start', behavior: 'smooth' });
  });

  // ---- every pop-up on this map goes to the panel ----
  var P = L.Popup.prototype, oOpen = P.openOn, oClose = P.close, oSet = P.setContent;
  P.openOn = function (m) {
    m = arguments.length ? m : this._source && this._source._map;
    if (m !== map) return oOpen.apply(this, arguments);
    open(this); return this;
  };
  P.close = function () { if (cur === this) { close(); return this; } return oClose.apply(this, arguments); };
  P.setContent = function () { oSet.apply(this, arguments); if (cur === this) render(); return this; };

  function show(content, ll) { var p = L.popup(); if (ll) p.setLatLng(ll); p.setContent(content); p.openOn(map); return p; }

  // ---- search: the set's own properties (in the page) first, then townships and mines / showings (/api/find) ----
  var form = document.getElementById('ob-find'), input = form.querySelector('input'), list = document.getElementById('ob-find-list'), seq = 0, timer = null, hits = [], sel = -1;
  function own(q) {
    var w = q.toLowerCase().split(/\s+/).filter(Boolean);
    return Array.prototype.map.call(side.querySelectorAll('li[data-name]'), function (li) { return li; }).filter(function (li) {
      var n = li.getAttribute('data-name').toLowerCase(); return w.every(function (x) { return n.indexOf(x) >= 0; });
    }).slice(0, 5).map(function (li) { return { kind: li.classList.contains('nbr') ? 'Neighbour' : 'Our property', name: li.getAttribute('data-name'), li: li }; });
  }
  function drawHits() {
    list.textContent = ''; list.hidden = !hits.length; input.setAttribute('aria-expanded', hits.length > 0);
    hits.forEach(function (h, i) {
      var li = document.createElement('li'); li.id = 'ob-find-' + i; li.setAttribute('role', 'option'); li.setAttribute('aria-selected', i === sel);
      li.innerHTML = '<b>' + esc(h.name) + '</b><small>' + esc(h.kind) + (h.note ? ' · ' + esc(h.note) : '') + '</small>';
      li.addEventListener('mousedown', function (e) { e.preventDefault(); go(h); });
      list.appendChild(li);
    });
    if (sel >= 0) input.setAttribute('aria-activedescendant', 'ob-find-' + sel); else input.removeAttribute('aria-activedescendant');
  }
  function find() {
    var q = input.value.trim(), my = ++seq; sel = -1;
    if (q.length < 2) { hits = []; drawHits(); return; }
    hits = own(q); drawHits();
    fetch('/api/find?q=' + encodeURIComponent(q), { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : []; }).then(function (l) {
      if (my !== seq) return; hits = own(q).concat(l).slice(0, 12); drawHits();
    }).catch(function () { });
  }
  function go(h) {
    hits = []; drawHits(); input.value = ''; input.blur();
    if (h.li) { tab('props', true); h.li.click(); return; }
    if (h.box) { map.fitBounds([[h.box[1], h.box[0]], [h.box[3], h.box[2]]], { maxZoom: 12 }); return; }
    var ll = L.latLng(h.lat, h.lon); map.setView(ll, Math.max(map.getZoom(), 12));
    if (h.id && window.obShowing) { var p = show('Loading…', ll); obShowing(h.id, h.lat, h.lon, function (x) { p.setContent(x); }); }
  }
  input.addEventListener('input', function () { clearTimeout(timer); timer = setTimeout(find, 180); });
  input.addEventListener('keydown', function (e) {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { if (!hits.length) return; sel = (sel + (e.key === 'ArrowDown' ? 1 : -1) + hits.length) % hits.length; drawHits(); e.preventDefault(); }
    else if (e.key === 'Escape') { hits = []; drawHits(); }
  });
  form.addEventListener('submit', function (e) { e.preventDefault(); if (hits.length) go(hits[Math.max(sel, 0)]); });
  input.addEventListener('blur', function () { setTimeout(function () { hits = []; drawHits(); }, 150); });

  tab('props', true);
  return { show: show, close: close, tab: tab, isOpen: function () { return !!cur; } };
};
