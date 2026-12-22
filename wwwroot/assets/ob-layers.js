// The /map Layers panel (2026-12-22, step 2 of Graham's "interface and pop-up management"): one panel at the left of the map, outside it, in place of
// Leaflet's layer list (top right) and the separate legend (bottom left). Layers are grouped; each layer's colour key shows under its tick only while
// it is on. The ticks the person sets are remembered (localStorage ob-layers); layers the page turns on or off itself (who holds what setting the
// geology aside, a deal row turning the deal shapes on) only move the ticks. It fires overlayadd / overlayremove / baselayerchange as Leaflet's
// control did, so the page's other scripts keep working.
// obLayers(map, { base: [{ label, layer }], groups: [{ title, rows: [{ id, label, layer, key, minZoom, zoomNote, on }] }] }) -> { el }
window.obLayers = function (map, o) {
  var wrap = map.getContainer().parentNode, phone = window.matchMedia('(max-width:760px)');
  var el = document.createElement('aside'); el.className = 'ob-layers'; el.id = 'ob-layers'; el.setAttribute('aria-label', 'Map layers');
  wrap.insertBefore(el, map.getContainer());
  var saved = null; try { saved = JSON.parse(localStorage.getItem('ob-layers') || 'null'); } catch (e) { }
  var rows = [], baseRows = [];
  var h = '<div class="ob-lay-head"><b>Layers</b><button type="button" class="ob-lay-x" aria-label="Hide the layers panel" title="Hide">«</button></div><div class="ob-lay-body">';
  h += '<div class="ob-lay-base" role="radiogroup" aria-label="Base map">' + o.base.map(function (b, i) {
    return '<label><input type="radio" name="ob-base" value="' + i + '"> ' + b.label + '</label>'; }).join('') + '</div>';
  o.groups.forEach(function (g, gi) {
    h += '<h4>' + g.title + '</h4>';
    g.rows.forEach(function (r, ri) {
      h += '<div class="ob-lay-row" data-g="' + gi + '" data-r="' + ri + '"><label><input type="checkbox"> <span>' + r.label + '</span></label>' +
        '<small class="ob-lay-zoom" hidden>' + (r.zoomNote || 'Zoom in to see these') + '</small>' + (r.key ? '<div class="ob-lay-key" hidden>' + r.key + '</div>' : '') + (r.offNote ? '<small class="ob-lay-off">' + r.offNote + '</small>' : '') + '</div>';
    });
  });
  el.innerHTML = h + '</div>';
  o.groups.forEach(function (g, gi) { g.rows.forEach(function (r, ri) {
    var d = el.querySelector('.ob-lay-row[data-g="' + gi + '"][data-r="' + ri + '"]');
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
  L.DomEvent.disableScrollPropagation(el);
  return { el: el, sync: sync };
};
