// The /map Layers panel (2026-12-22, step 2 of Graham's "interface and pop-up management"): one panel at the left of the map, outside it, in place of
// Leaflet's layer list (top right) and the separate legend (bottom left). Layers are grouped; each layer's colour key shows under its tick only while
// it is on. The ticks the person sets are remembered (localStorage ob-layers); layers the page turns on or off itself (who holds what setting the
// geology aside, a deal row turning the deal shapes on) only move the ticks. It fires overlayadd / overlayremove / baselayerchange as Leaflet's
// control did, so the page's other scripts keep working.
// obLayers(map, { base: [{ label, layer }], groups: [{ title, rows: [{ id, label, layer, key, minZoom, zoomNote, on }] }] }) -> { el }
window.obLayers = function (map, o) {
  var wrap = map.getContainer().parentNode, phone = window.matchMedia('(max-width:760px)');
  var el = document.createElement('aside'); el.className = 'ob-layers'; el.id = 'ob-layers'; el.setAttribute('aria-label', 'Map layers');
  if (o.host) o.host.appendChild(el); else wrap.insertBefore(el, map.getContainer());   // o.host: the rail's pop-out (ob-rail.js, 2026-12-23)
  var saved = null; try { saved = JSON.parse(localStorage.getItem('ob-layers') || 'null'); } catch (e) { }
  var rows = [], baseRows = [];
  // menus (2026-12-23, Graham: kirklandgold.com's rail, "Minerals is good", "change layers to Geology"): a group with `menu` shows only while the rail asks for that menu (view(menu));
  // o.baseMenu names the menu that holds the base-map choice; a group with `host` (an element) is drawn there instead, always shown (the Targets and Land lists keep their ticks on top)
  var h = '<div class="ob-lay-head"><b class="ob-lay-title">Layers</b><button type="button" class="ob-lay-x" aria-label="Hide the layers panel" title="Hide">«</button></div><div class="ob-lay-body">';
  h += '<input type="search" class="ob-lay-find" placeholder="Find a layer" aria-label="Find a layer"><p class="ob-lay-none" hidden>No layer matches.</p>';
  h += '<div class="ob-lay-base" role="radiogroup" aria-label="Base map"' + (o.baseMenu ? ' data-m="' + o.baseMenu + '"' : '') + '>' + o.base.map(function (b, i) {
    return '<label><input type="radio" name="ob-base" value="' + i + '"> ' + b.label + '</label>'; }).join('') + '</div>';
  var MENUS = { heat: 'Heat map', minerals: 'Minerals', drilling: 'Drilling', surveys: 'Surveys', geology: 'Geology', base: 'Base maps', targets: 'Targets', land: 'Land', access: 'Access', other: 'Other' };
  if (!document.getElementById('ob-lay-kg')) { var css = document.createElement('style'); css.id = 'ob-lay-kg';   // the switches and rows, as kirklandgold.com's layer panel
    css.textContent = '.ob-lay-find{display:block;width:100%;box-sizing:border-box;padding:8px 10px 8px 32px;border:2px solid #e3b23c;border-radius:10px;font:14px "Segoe UI",system-ui,sans-serif;margin:2px 0 10px;background:#fff url("data:image/svg+xml,%3Csvg xmlns=%27http://www.w3.org/2000/svg%27 width=%2716%27 height=%2716%27 viewBox=%270 0 24 24%27 fill=%27none%27 stroke=%27%23555%27 stroke-width=%272.5%27%3E%3Ccircle cx=%2711%27 cy=%2711%27 r=%277%27/%3E%3Cpath d=%27M21 21l-5-5%27/%3E%3C/svg%3E") 10px 50% no-repeat}' +
      '.ob-lay-none{color:#7a7f87;padding:6px 2px}' +
      '.ob-lay-body h4{color:#8a6a10 !important;font-weight:700}' +
      '.ob-lay-row{padding:0 !important;border-bottom:1px solid #eef0f2}.ob-lay-row > label.ob-lay-l{display:flex !important;align-items:center;gap:10px;padding:8px 2px;font-size:14px}' +
      '.ob-lay-t{flex:1;min-width:0;line-height:1.25}.ob-lay-t > small{display:block;color:#7a7f87;font-size:12px;margin-top:1px}' +
      '.ob-lay-row input[role=switch],.ob-lay-sub input[type=checkbox]{appearance:none;-webkit-appearance:none;flex:0 0 40px;width:40px;height:22px;border-radius:11px;background:#d5d8dd;position:relative;margin:0;cursor:pointer;transition:background .15s}' +
      '.ob-lay-row input[role=switch]::after,.ob-lay-sub input[type=checkbox]::after{content:"";position:absolute;top:2px;left:2px;width:18px;height:18px;border-radius:50%;background:#fff;box-shadow:0 1px 2px rgba(0,0,0,.3);transition:left .15s}' +
      '.ob-lay-row input[role=switch]:checked,.ob-lay-sub input[type=checkbox]:checked{background:#e3b23c}.ob-lay-row input[role=switch]:checked::after,.ob-lay-sub input[type=checkbox]:checked::after{left:20px}' +
      '.ob-lay-row input[role=switch]:focus-visible,.ob-lay-sub input:focus-visible{outline:2px solid #1a73e8;outline-offset:2px}' +
      '.ob-lay-sub:has(input[type=checkbox]){display:flex !important;align-items:center;gap:8px;padding:5px 0 5px 14px;border-top:1px solid #f2f3f5}.ob-lay-sub input[type=checkbox]{order:2;margin-left:auto;flex-basis:34px;width:34px;height:19px}' +
      '.ob-lay-sub input[type=checkbox]::after{width:15px;height:15px}.ob-lay-sub input[type=checkbox]:checked::after{left:17px}' +
      '.ob-lay-sub input[type=radio],.ob-lay-base input[type=radio]{appearance:none;-webkit-appearance:none;width:16px;height:16px;margin:0 6px 0 0;border:2px solid #9aa0a6;border-radius:50%;background:#fff;vertical-align:-3px;cursor:pointer;flex:none}' +
      '.ob-lay-sub input[type=radio]:checked,.ob-lay-base input[type=radio]:checked{border-color:#e3b23c;background:radial-gradient(circle,#e3b23c 0 4px,#fff 4.5px)}' +
      '.ob-lay-key{margin-left:0 !important}.ob-lay-zoom,.ob-lay-off{margin-left:0 !important}';
    document.head.appendChild(css); }
  function groupHtml(g, gi) {
    return '<div class="ob-lay-grp"' + (g.menu ? ' data-m="' + g.menu + '"' : '') + '>' + (g.title ? '<h4>' + g.title + '</h4>' : '') + (g.note ? '<p class="ob-lay-note">' + g.note + '</p>' : '') + g.rows.map(function (r, ri) {
      // KG-style row (Graham 2026-12-23, "KG toggle better"): the name, "Menu › group" small and grey under it, a switch on the right
      var trail = [MENUS[g.menu], g.title].filter(function (x, i, a) { return x && a.indexOf(x) === i; }).join(' › ');
      return '<div class="ob-lay-row" data-g="' + gi + '" data-r="' + ri + '"><label class="ob-lay-l"><span class="ob-lay-t"><span>' + r.label + '</span>' + (trail ? '<small>' + trail + '</small>' : '') + '</span><input type="checkbox" role="switch"></label>' +
        '<small class="ob-lay-zoom" hidden>' + (r.zoomNote || 'Zoom in to see these') + '</small>' + (r.key ? '<div class="ob-lay-key" hidden>' + r.key + '</div>' : '') + (r.offNote ? '<small class="ob-lay-off">' + r.offNote + '</small>' : '') + '</div>';
    }).join('') + '</div>';
  }
  o.groups.forEach(function (g, gi) { if (!g.host) h += groupHtml(g, gi); });
  el.innerHTML = h + '</div>';
  o.groups.forEach(function (g, gi) { if (!g.host) return;
    var d = document.createElement('div'); d.className = 'ob-lay-body ob-lay-hosted'; d.innerHTML = groupHtml(g, gi); g.host.insertBefore(d, g.host.firstChild); L.DomEvent.disableScrollPropagation(d); });
  function rowEl(gi, ri) { var s = '.ob-lay-row[data-g="' + gi + '"][data-r="' + ri + '"]'; return el.querySelector(s) || document.querySelector('.ob-lay-hosted ' + s); }
  o.groups.forEach(function (g, gi) { g.rows.forEach(function (r, ri) {
    var d = rowEl(gi, ri);
    r.box = d.querySelector('input'); r.keyEl = d.querySelector('.ob-lay-key'); r.zoomEl = d.querySelector('.ob-lay-zoom'); r.offEl = d.querySelector('.ob-lay-off'); rows.push(r);
    r.box.addEventListener('change', function () {
      if (r.box.checked) { map.addLayer(r.layer); map.fire('overlayadd', { layer: r.layer, name: r.label }); }
      else { map.removeLayer(r.layer); map.fire('overlayremove', { layer: r.layer, name: r.label }); }
      save(); sync();
    });
  }); });
  o.base.forEach(function (b, i) {
    var input = el.querySelector('input[name=ob-base][value="' + i + '"]'); baseRows.push({ b: b, input: input });
    input.addEventListener('change', function () {
      o.base.forEach(function (x) { if (x !== b && map.hasLayer(x.layer)) map.removeLayer(x.layer); });
      if (!map.hasLayer(b.layer)) { map.addLayer(b.layer); b.layer.bringToBack && b.layer.bringToBack(); }
      map.fire('baselayerchange', { layer: b.layer, name: b.label });
    });
  });
  // saved = { on: ids ticked, known: ids the person has seen }, so a row added later starts at its own default (the first save was a plain list of ids)
  function save() { try { localStorage.setItem('ob-layers', JSON.stringify({ on: rows.filter(function (r) { return r.id && r.box.checked; }).map(function (r) { return r.id; }), known: rows.filter(function (r) { return r.id; }).map(function (r) { return r.id; }) })); } catch (e) { } }
  if (Array.isArray(saved)) saved = { on: saved, known: ['bedrock', 'faults', 'mdi', 'drill', 'afri'] };
  function sync() {
    var z = map.getZoom();
    rows.forEach(function (r) {
      var on = map.hasLayer(r.layer); r.box.checked = on;
      if (r.keyEl) r.keyEl.hidden = !on;
      if (r.offEl) r.offEl.hidden = on;   // a hint while it is off: what ticking it shows
      r.zoomEl.hidden = !(on && r.minZoom && z < r.minZoom);
    });
    baseRows.forEach(function (x) { x.input.checked = map.hasLayer(x.b.layer); });
  }
  // first view: the remembered ticks, else each row's own default
  rows.forEach(function (r) { var on = saved && r.id && saved.known && saved.known.indexOf(r.id) >= 0 ? (saved.on || []).indexOf(r.id) >= 0 : !!r.on; if (on && !map.hasLayer(r.layer)) map.addLayer(r.layer); });
  map.on('layeradd layerremove zoomend', function () { clearTimeout(sync.t); sync.t = setTimeout(sync, 0); });
  sync();

  // with a host (the rail's pop-out) the rail shows and hides the panel: « only tells it (o.onHide)
  if (o.host) { el.querySelector('.ob-lay-x').addEventListener('click', function () { o.onHide && o.onHide(); }); }
  else {
  // hide / show: on a wide screen the panel folds to nothing and a "Layers" button sits on the map; on a phone it is a drawer over the map
  var btn = L.control({ position: 'topleft' });
  btn.onAdd = function () { var b = L.DomUtil.create('button', 'ob-lay-open'); b.type = 'button'; b.textContent = 'Layers'; b.setAttribute('aria-controls', 'ob-layers');
    L.DomEvent.disableClickPropagation(b); b.addEventListener('click', function () { show(true); }); return b; };
  btn.addTo(map);
  function show(yes, quiet) {
    el.classList.toggle('shut', !yes); document.body.classList.toggle('ob-lay-drawer', yes && phone.matches); btn.getContainer().hidden = yes && !phone.matches; btn.getContainer().setAttribute('aria-expanded', yes);
    if (!quiet && !phone.matches) { try { localStorage.setItem('ob-layers-shut', yes ? '0' : '1'); } catch (e) { } }
    setTimeout(function () { map.invalidateSize(); }, 0);
    if (yes && !quiet) (el.querySelector('.ob-lay-x')).focus();
  }
  el.querySelector('.ob-lay-x').addEventListener('click', function () { show(false); btn.getContainer().focus(); });
  var shut = false; try { shut = localStorage.getItem('ob-layers-shut') === '1'; } catch (e) { }
  function fit() { show(phone.matches ? false : !shut, true); }
  phone.addEventListener('change', fit); fit();
  map.on('popupopen', function () { if (phone.matches) show(false, true); });   // a card is opening: the drawer gets out of the way
  }
  L.DomEvent.disableScrollPropagation(el);
  // the find box: every menu's rows at once, only those whose words match; empty = back to the menu that was open
  var cur = null, find = el.querySelector('.ob-lay-find');
  find.addEventListener('input', function () {
    var q = find.value.trim().toLowerCase();
    if (!q) { el.querySelector('.ob-lay-none').hidden = true; el.querySelectorAll('.ob-lay-row,.ob-lay-base label').forEach(function (r) { r.style.display = ''; }); el.querySelectorAll('.ob-lay-grp,.ob-lay-base').forEach(function (g) { g.hidden = false; }); view(cur && cur[0], cur && cur[1]); return; }
    var any = false, words = q.split(/\s+/);
    function hit(t) { t = t.toLowerCase(); return words.every(function (w) { return t.indexOf(w) >= 0; }); }
    el.querySelectorAll('.ob-lay-grp').forEach(function (g) {
      var gt = (g.querySelector('h4') || { textContent: '' }).textContent, n = 0;
      g.querySelectorAll('.ob-lay-row').forEach(function (r) { var ok = hit((r.querySelector('.ob-lay-t') || r).textContent + ' ' + gt); r.style.display = ok ? '' : 'none'; if (ok) n++; });
      g.hidden = !n; if (n) any = true;
    });
    var base = el.querySelector('.ob-lay-base'), bn = 0;
    base.querySelectorAll('label').forEach(function (l) { var ok = hit(l.textContent + ' base map'); l.style.display = ok ? '' : 'none'; if (ok) bn++; });
    base.hidden = !bn; if (bn) any = true;
    el.querySelector('.ob-lay-none').hidden = any;
  });
  // show one menu's groups (and its title); no menu = every group, as before
  function view(menu, title) {
    cur = [menu, title];
    if (find && find.value) { find.value = ''; el.querySelectorAll('.ob-lay-row,.ob-lay-base label').forEach(function (r) { r.style.display = ''; }); el.querySelector('.ob-lay-none').hidden = true; el.querySelector('.ob-lay-base').hidden = false; el.querySelectorAll('.ob-lay-grp').forEach(function (g) { g.hidden = false; }); }
    el.querySelectorAll('[data-m]').forEach(function (x) { x.hidden = !!menu && x.getAttribute('data-m') !== menu; });
    el.querySelector('.ob-lay-title').textContent = title || 'Layers';
    el.querySelector('.ob-lay-body').scrollTop = 0;
  }
  return { el: el, sync: sync, view: view };
};
