// The /map left rail (2026-12-23, Graham: "We like the kirkland gold setup better ... black on the side menu, small left menu and pop out"):
// a dark strip of buttons at the far left, like kirklandgold.com's viewer, and ONE pop-out panel beside it that shows either the Layers panel
// (ob-layers.js, given this pop-out as its host) or the side panel (.ob-side, ob-panel.js) on one of its tabs. The side panel's own tab row is
// hidden; a rail button presses the real tab button, so ob-panel.js keeps working as before. Pressing the button that is on folds the pop-out
// away (« does too); every card that opens (a click on a claim, a mine, a property...) opens the pop-out on the side panel's Details view.
// obRail(map, { menu(name, title) }) -> { show(view), hide() }   view = 'layers', 'm:<menu>' (one group of the Layers panel: o.menu shows it, 2026-12-23 eight-menu rail)
// or a tab name (props, ask, targets, deals, who)
window.obRail = function (map, o) {
  o = o || {};
  var rail = document.querySelector('.ob-rail'), pop = document.getElementById('ob-pop'), side = pop.querySelector('.ob-side'),
      phone = window.matchMedia('(max-width:760px)'), btns = rail.querySelectorAll('[data-v]');
  var view = 'props', open = true;
  try { open = localStorage.getItem('ob-rail-shut') !== '1'; } catch (e) { }
  if (phone.matches) open = false;
  function lay() { return document.getElementById('ob-layers'); }
  function isLay(v) { return v === 'layers' || v.indexOf('m:') === 0; }
  function tabBtn(v) { return side.querySelector('.ob-tabs [data-tab="' + v + '"]'); }
  function render() {
    var l = lay();
    if (l) l.hidden = !isLay(view);
    side.hidden = isLay(view);
    pop.hidden = !open;
    document.body.classList.toggle('ob-pop-open', open);
    btns.forEach(function (b) { var on = open && b.getAttribute('data-v') === view; b.classList.toggle('on', on); b.setAttribute('aria-pressed', on); });
    setTimeout(function () { map.invalidateSize(); }, 0);
  }
  function remember() { if (!phone.matches) try { localStorage.setItem('ob-rail-shut', open ? '0' : '1'); } catch (e) { } }
  function show(v) {
    view = v; open = true;
    if (isLay(v)) { var b = rail.querySelector('[data-v="' + v + '"]'); if (o.menu) o.menu(v === 'layers' ? null : v.slice(2), b && b.lastChild.textContent.trim()); }
    else { var t = tabBtn(v); if (t && (t.getAttribute('aria-selected') !== 'true' || side.classList.contains('ob-has-det'))) t.click(); }
    render(); remember();
  }
  function hide() { open = false; render(); remember(); }
  btns.forEach(function (b) {
    b.addEventListener('click', function () { var v = b.getAttribute('data-v'); if (open && view === v) hide(); else show(v); });
  });
  rail.querySelector('.ob-rail-fold').addEventListener('click', function () { if (open) hide(); else show(view); });
  pop.querySelectorAll('.ob-pop-x').forEach(function (x) { x.addEventListener('click', hide); });
  // a card opened (ob-panel.js adds ob-has-det): the pop-out comes out on the side panel, whatever was showing
  new MutationObserver(function () {
    if (side.classList.contains('ob-has-det') && (!open || isLay(view))) {
      var sel = side.querySelector('.ob-tabs [aria-selected=true]'); view = sel ? sel.getAttribute('data-tab') : 'props'; open = true; render();
    }
  }).observe(side, { attributes: true, attributeFilter: ['class'] });
  // a tab chosen by the page itself (/map?who=1, a Targets link): the rail follows; the Deals button shows once the deal list has loaded
  side.querySelectorAll('.ob-tabs [data-tab]').forEach(function (t) {
    var r = rail.querySelector('[data-v="' + t.getAttribute('data-tab') + '"]');
    new MutationObserver(function () {
      if (r) r.hidden = t.hidden;
      if (t.getAttribute('aria-selected') === 'true' && !isLay(view) && view !== t.getAttribute('data-tab')) { view = t.getAttribute('data-tab'); render(); }
    }).observe(t, { attributes: true, attributeFilter: ['hidden', 'aria-selected'] });
    if (r) r.hidden = t.hidden;
  });
  phone.addEventListener('change', function () { if (phone.matches) { open = false; render(); } });
  render();
  return { show: show, hide: hide };
};
