// kg-pdfview.js – report PDFs open in a pop-up over the page, at the page a fact came from. Copied from kirklandgold.com 2026-12-18 and
// cut down: no list of known PDFs, no record pages of our own; each report's PDFs are looked up when it is opened (Services/ReportPdfs.cs).
// Catches a click on:
//   <a href="(the province's record)" data-report="42A01SE0034" data-page="12"> – a report by its file number, at PDF page 12 (data-page is
//       optional; first page = 1; data-part="2" = the report's second PDF). THE way to cite a source: one link, report and page;
//   a GeologyOntario record link (…/persistent-linking?assessment=…, …/records/….html) – the same, without the attribute;
//   a .pdf on our site or on GeologyOntario's file host (#page=12 opens it there), or any link marked data-pdf (data-cap = title).
// Left alone: PDFs on other sites, data-nopdf, download links, Ctrl/Shift/middle clicks (those follow the link's own address).
// GeologyOntario's PDFs (2026-12-20, Graham): shown straight from the province's file host in the browser's own viewer, at the cited page
// (#page=); a phone gets a card that opens the province's copy. Never passed through our server.
// PDF.js (wwwroot/lib/pdfjs) draws only PDFs on our own site: 100% at the start, only the pages being looked at load. If it
// can't open a file, the browser's own viewer shows it in a frame, or a card with an Open button on phones.
// API: KGPdf.open([{ url, title, pages, record }], startIndex) and KGPdf.report(fileNumber, page, part)
(() => {
  if (window.KGPdf) return;
  const GO_PDF = /^[\w-]*geoontario[\w-]*\.[\w.-]*azurefd\.net$/i;   // prd-0420-geoontario-…z01.azurefd.net/lrc-geology-documents/…
  const ID = "(2\\d{10}|\\d{2}[A-P]\\d{2}[NS][EW]\\d{4})";
  const GO_REC = new RegExp("^https?://(?:www\\.)?geologyontario\\.(?:mines|mndm)\\.gov\\.on\\.ca/(?:persistent-linking\\?assessment=|assessment/|mndmfiles/afri/data/records/)" + ID + "(?:\\.html)?/?(?:[?#&].*)?$", "i");
  const IS_ID = new RegExp("^" + ID + "$", "i");
  // the province's own record page (its older address, which still shows the right report)
  const recordUrl = id => "https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/" + id + ".html";

  // ---- which links: { items, start } for a link the viewer takes, null for one it leaves alone
  const urlOf = (a, s) => { try { return new URL(s, a.ownerDocument.baseURI); } catch { return null; } };
  const isPdf = u => /\.pdf$/i.test(u.pathname) && (u.origin === location.origin || (u.protocol === "https:" && GO_PDF.test(u.hostname)));
  // a GeologyOntario PDF's file number: …/lrc-geology-documents/assessment/{file}/{name}.pdf
  const pdfFile = u => GO_PDF.test(u.hostname) && (/\/assessment\/([^/]+)\//i.exec(u.pathname) || [])[1] || null;
  // a report's file number: the link's data-report, or a GeologyOntario record link's own
  const recordId = (a, u) => { const id = a.dataset.report || (GO_REC.exec(u.href) || [])[1] || ""; return IS_ID.test(id) ? id.toUpperCase() : null; };
  const clean = s => (s || "").replace(/\s+/g, " ").replace(/\s*↗\s*/g, " ").replace(/\s*\((?:PDF|record page)\)\s*/gi, " ")
    .replace(/\s+on GeologyOntario\b/i, "").replace(/^PDF\b[,\s]*(\d+\s*pp)?$/i, "").trim();
  const fileName = u => { try { return decodeURIComponent(u.pathname.split("/").pop()); } catch { return u.pathname.split("/").pop(); } };
  function titleOf(a, u) {
    const t = clean(a.dataset.cap) || clean(a.getAttribute("title")) || clean(a.textContent);
    return t && !/^the full geologyontario record$/i.test(t) ? t : fileName(u);
  }
  // a report's parts as viewer items; the titles are GeologyOntario's own (often upper case), kept as filed
  function itemsFor(id, list) {
    return list.map((p, i) => ({
      url: p.url, pages: p.pages, record: recordUrl(id), title: `Report ${id} – ${p.title || "Assessment report"}`, part: list.length > 1 ? `Part ${i + 1}` : "" }));
  }

  // a report's PDFs, asked for when it is first opened: the list, [] when it has none, null when the province's site didn't answer
  const known = new Map();
  function lookUp(id) {
    if (!known.has(id)) known.set(id, fetch("/api/report-pdfs/" + id, { credentials: "same-origin" })
      .then(r => { if (r.status === 404) return []; if (!r.ok || r.redirected) throw new Error(r.status); return r.json().then(j => j.pdfs); })
      .catch(() => { known.delete(id); return null; }));   // not kept: the next click asks again
    return known.get(id);
  }

  function pick(a) {
    if (a.hasAttribute("data-nopdf") || a.hasAttribute("download") || a.closest(".kgpdf")) return null;
    if (/\bopen in (?:a )?new tab\b/i.test(a.textContent)) return null;   // another viewer's own "Open in new tab" means just that
    const u = urlOf(a, a.getAttribute("href")); if (!u || u.searchParams.get("download") === "1") return null;
    if (a.hasAttribute("data-pdf") || isPdf(u)) {
      const pu = a.dataset.pdf ? urlOf(a, a.dataset.pdf) : u; if (!pu) return null;
      const id = pdfFile(pu);
      return { items: [{ url: pu.href, title: titleOf(a, pu), record: id ? recordUrl(id) : "" }] };
    }
    const id = recordId(a, u);
    return id ? { report: id, page: +a.dataset.page || 1, part: +a.dataset.part || 1 } : null;
  }

  // ---- the pop-up itself, built once in the page that shows it
  let dlg, frame, card, titleEl, subEl, partsEl, recEl, tabEl, dlEl, cOpen, cDl, cTitle, cSub, cNote, items = [], k = 0;
  // phones, and browsers that say they can't show a PDF themselves, get the card instead of a frame
  const useCard = () => navigator.pdfViewerEnabled === false || matchMedia("(pointer: coarse) and (max-width: 760px), (pointer: coarse) and (max-height: 500px)").matches;
  function build() {
    const st = document.createElement("style");
    st.textContent = `
dialog.kgpdf { position:fixed; inset:0; width:100vw; height:100vh; height:100dvh; max-width:none; max-height:none; margin:0; padding:0; border:0;
  background:rgba(8,12,18,.88); color:#fff; font:14px/1.4 system-ui,-apple-system,"Segoe UI",Roboto,sans-serif; }
dialog.kgpdf::backdrop { background:transparent; }
dialog.kgpdf [hidden], dialog.kgpdf .kgpdf-short { display:none !important; }
dialog.kgpdf .kgpdf-box { position:absolute; inset:16px; display:flex; flex-direction:column; background:#1f2d3a;
  border-radius:8px; overflow:hidden; box-shadow:0 8px 40px rgba(0,0,0,.6); }
dialog.kgpdf .kgpdf-bar { display:flex; flex-wrap:wrap; align-items:center; gap:8px 12px; padding:10px 12px; background:#17222c; border-bottom:2px solid var(--gold,#d9a441); }
dialog.kgpdf .kgpdf-t { flex:1 1 280px; min-width:0; }
dialog.kgpdf .kgpdf-title { display:block; margin:0; font:600 15px/1.35 system-ui,-apple-system,"Segoe UI",Roboto,sans-serif; text-transform:none; letter-spacing:0;
  color:#fff; white-space:nowrap; overflow:hidden; text-overflow:ellipsis; }
dialog.kgpdf .kgpdf-sub { display:block; color:#90a3b5; font-size:12px; }
dialog.kgpdf .kgpdf-acts, dialog.kgpdf .kgpdf-parts { display:flex; flex-wrap:wrap; gap:6px; align-items:center; }
dialog.kgpdf .kgpdf-parts { flex-basis:100%; }
dialog.kgpdf .kgpdf-btn { display:inline-flex; align-items:center; gap:5px; padding:6px 11px; border:1px solid #3c4f60; border-radius:4px; background:transparent;
  color:#fff; font:inherit; font-size:13px; line-height:1.3; text-decoration:none; white-space:nowrap; cursor:pointer; }
dialog.kgpdf .kgpdf-btn:hover, dialog.kgpdf .kgpdf-btn:focus-visible { border-color:var(--gold,#d9a441); color:var(--gold,#d9a441); }
dialog.kgpdf .kgpdf-btn[aria-pressed="true"] { background:var(--gold,#d9a441); border-color:var(--gold,#d9a441); color:#111; }
dialog.kgpdf .kgpdf-x { border:0; border-radius:20px; padding:6px 14px; background:#fff; color:#111; font:inherit; font-weight:700; cursor:pointer; }
dialog.kgpdf .kgpdf-stage { position:relative; flex:1; min-height:0; background:#525659; }
dialog.kgpdf .kgpdf-wait { position:absolute; inset:0; display:flex; align-items:center; justify-content:center; padding:20px; text-align:center; color:#dde3e8; }
dialog.kgpdf .kgpdf-wait a { color:var(--gold,#d9a441); }
dialog.kgpdf iframe { position:absolute; inset:0; width:100%; height:100%; border:0; background:transparent; }
dialog.kgpdf .kgpdf-view { position:absolute; inset:0; display:flex; flex-direction:column; }
dialog.kgpdf .kgpdf-tools { display:flex; flex-wrap:wrap; align-items:center; justify-content:center; gap:6px 10px; padding:6px 10px; background:#2b3a48;
  border-bottom:1px solid #3c4f60; color:#dde3e8; font-size:13px; }
dialog.kgpdf .kgpdf-tools button { min-width:30px; height:28px; padding:0 9px; border:1px solid #3c4f60; border-radius:4px; background:#1f2d3a; color:#fff;
  font:inherit; font-size:13px; cursor:pointer; }
dialog.kgpdf .kgpdf-tools button:hover, dialog.kgpdf .kgpdf-tools button:focus-visible { border-color:var(--gold,#d9a441); color:var(--gold,#d9a441); }
dialog.kgpdf .kgpdf-tools input { width:46px; height:26px; box-sizing:border-box; border:1px solid #3c4f60; border-radius:4px; background:#17222c; color:#fff;
  font:inherit; font-size:13px; text-align:center; }
dialog.kgpdf .kgpdf-zl { min-width:44px; text-align:center; font-variant-numeric:tabular-nums; }
dialog.kgpdf .kgpdf-sep { width:1px; height:20px; background:#3c4f60; }
dialog.kgpdf .kgpdf-pages { position:relative; flex:1; min-height:0; overflow:auto; background:#525659; padding:12px 8px; box-sizing:border-box; outline:0;
  touch-action:pan-x pan-y; -webkit-overflow-scrolling:touch; overscroll-behavior:contain; }
dialog.kgpdf .kgpdf-pg { position:relative; margin:0 auto 12px; background:#fff; box-shadow:0 1px 4px rgba(0,0,0,.5); }
dialog.kgpdf .kgpdf-pg canvas { position:absolute; inset:0; width:100%; height:100%; }
dialog.kgpdf .kgpdf-card { position:absolute; inset:0; display:flex; flex-direction:column; align-items:center; justify-content:center; gap:12px;
  padding:24px 20px; background:#1f2d3a; text-align:center; overflow:auto; }
dialog.kgpdf .kgpdf-ico { width:58px; height:72px; border-radius:4px 16px 4px 4px; background:#fff; color:#c62828; font:800 15px/72px system-ui,sans-serif; }
dialog.kgpdf .kgpdf-ct { margin:0; max-width:520px; color:#fff; font-size:17px; font-weight:600; }
dialog.kgpdf .kgpdf-cs, dialog.kgpdf .kgpdf-note { margin:0; max-width:520px; color:#90a3b5; font-size:13px; }
dialog.kgpdf .kgpdf-big { display:block; width:100%; max-width:340px; box-sizing:border-box; padding:14px; border-radius:6px; background:var(--gold,#d9a441); color:#111;
  font-size:17px; font-weight:700; text-align:center; text-decoration:none; }
dialog.kgpdf .kgpdf-card .kgpdf-btn { justify-content:center; width:100%; max-width:340px; box-sizing:border-box; padding:12px; font-size:15px; }
dialog.kgpdf.kgpdf--card .kgpdf-bar .kgpdf-tab, dialog.kgpdf.kgpdf--card .kgpdf-bar .kgpdf-dl, dialog.kgpdf.kgpdf--card .kgpdf-bar .kgpdf-t { display:none; }
dialog.kgpdf.kgpdf--card .kgpdf-acts { margin-left:auto; }
@media (max-width:700px) {
  dialog.kgpdf .kgpdf-box { inset:0; border-radius:0; }
  dialog.kgpdf .kgpdf-title { white-space:normal; display:-webkit-box; -webkit-line-clamp:2; -webkit-box-orient:vertical; }
  dialog.kgpdf .kgpdf-bar { padding:8px 10px; gap:6px 8px; }
  /* phones: short button words, the buttons on one line under the title with Close at its end, and the page tools on one line
     (Fit covers "Actual size" there) */
  dialog.kgpdf .kgpdf-long { display:none; }
  dialog.kgpdf .kgpdf-short { display:inline !important; }
  dialog.kgpdf .kgpdf-title { font-size:14px; }
  dialog.kgpdf .kgpdf-acts { flex:1 1 100%; flex-wrap:nowrap; }
  dialog.kgpdf .kgpdf-x { margin-left:auto; }
  dialog.kgpdf .kgpdf-tools { flex-wrap:nowrap; gap:4px 6px; padding:5px 6px; }
  dialog.kgpdf .kgpdf-tools [data-z="100"], dialog.kgpdf .kgpdf-sep { display:none; }
  dialog.kgpdf .kgpdf-tools button { min-width:34px; height:32px; }
  dialog.kgpdf .kgpdf-pages { padding:8px 4px; }
}`;
    document.head.appendChild(st);
    dlg = document.createElement("dialog"); dlg.className = "kgpdf"; dlg.setAttribute("aria-label", "PDF viewer");
    // data-nopdf: the viewer's own links are never caught again; their own target keeps kg-newtab.js away too
    dlg.innerHTML = `<div class="kgpdf-box"><div class="kgpdf-bar">` +
      `<div class="kgpdf-t"><h2 class="kgpdf-title"></h2><span class="kgpdf-sub"></span></div>` +
      `<div class="kgpdf-acts">` +
        // (kgpdf-long words drop out on phones, so the buttons fit one line there: "Record ↗", "New tab ↗")
        `<a class="kgpdf-btn kgpdf-rec" target="_blank" rel="noopener" data-nopdf title="The province's record page: the work done, the PDFs"><span class="kgpdf-long">Report record</span><span class="kgpdf-short">Record</span> ↗</a>` +
        // for every view, owner 2026-10-22: "Keep 'Open in new tab' – it's the backup when a PDF won't show in the pop-up"
        `<a class="kgpdf-btn kgpdf-tab" target="_blank" rel="noopener" data-nopdf><span class="kgpdf-long">Open in new tab</span><span class="kgpdf-short">New tab</span> ↗</a>` +
        `<a class="kgpdf-btn kgpdf-dl" data-nopdf>Download</a>` +
        `<button type="button" class="kgpdf-x">Close ✕</button></div>` +
      `<div class="kgpdf-parts" hidden></div></div>` +
      `<div class="kgpdf-stage"><div class="kgpdf-wait"></div><iframe title="PDF document"></iframe>` +
        `<div class="kgpdf-view" hidden><div class="kgpdf-tools" role="toolbar" aria-label="Pages and zoom">` +
          `<button type="button" data-z="prev" title="Previous page">‹</button><span><span class="kgpdf-long">Page </span><input type="text" inputmode="numeric" aria-label="Page number"> / <span class="kgpdf-n">–</span></span>` +
          `<button type="button" data-z="next" title="Next page">›</button><span class="kgpdf-sep"></span>` +
          `<button type="button" data-z="out" title="Zoom out (Ctrl + mouse wheel)">−</button><span class="kgpdf-zl">100%</span>` +
          `<button type="button" data-z="in" title="Zoom in (Ctrl + mouse wheel)">+</button>` +
          `<button type="button" data-z="100" title="Actual size">100%</button><button type="button" data-z="fit" title="Fit the page to the width">Fit<span class="kgpdf-long"> width</span></button>` +
        `</div><div class="kgpdf-pages" tabindex="0"></div></div>` +
        `<div class="kgpdf-card" hidden><div class="kgpdf-ico" aria-hidden="true">PDF</div><p class="kgpdf-ct"></p><p class="kgpdf-cs"></p>` +
        `<a class="kgpdf-big" target="_blank" rel="noopener" data-nopdf>Open the PDF</a><a class="kgpdf-btn" data-nopdf>Download</a>` +
        `<p class="kgpdf-note">It opens in your phone's own PDF viewer. Come back to this tab to keep browsing.</p></div></div></div>`;
    document.body.appendChild(dlg);
    const q = s => dlg.querySelector(s);
    frame = q("iframe"); card = q(".kgpdf-card"); titleEl = q(".kgpdf-title"); subEl = q(".kgpdf-sub"); partsEl = q(".kgpdf-parts");
    recEl = q(".kgpdf-rec"); tabEl = q(".kgpdf-tab"); dlEl = q(".kgpdf-bar .kgpdf-dl");
    cOpen = q(".kgpdf-big"); cDl = q(".kgpdf-card .kgpdf-btn"); cTitle = q(".kgpdf-ct"); cSub = q(".kgpdf-cs"); cNote = q(".kgpdf-note");
    frame.__kgPdf = true;   // (not hooked by our own click listener)
    V.view = q(".kgpdf-view"); V.pages = q(".kgpdf-pages"); V.num = q(".kgpdf-tools input"); V.total = q(".kgpdf-n"); V.zl = q(".kgpdf-zl");
    q(".kgpdf-tools").addEventListener("click", e => { const b = e.target.closest("button[data-z]"); if (b) tool(b.dataset.z); });
    V.num.addEventListener("change", () => goTo(parseInt(V.num.value, 10) - 1));
    V.num.addEventListener("keydown", e => { if (e.key === "Enter") goTo(parseInt(V.num.value, 10) - 1); });
    V.pages.addEventListener("scroll", () => { if (!V.tick) V.tick = requestAnimationFrame(() => { V.tick = 0; showPageNo(); }); }, { passive: true });
    // Ctrl + wheel (and a trackpad pinch) zooms the pages, not the whole web page
    V.pages.addEventListener("wheel", e => { if (!e.ctrlKey || !V.doc) return; e.preventDefault(); tool(e.deltaY < 0 ? "in" : "out"); }, { passive: false });
    // phones: two fingers zoom the pages (not the web page). While pinching the drawn pages just stretch; they redraw sharp on release.
    const span = t => Math.hypot(t[0].clientX - t[1].clientX, t[0].clientY - t[1].clientY);
    V.pages.addEventListener("touchstart", e => { if (e.touches.length === 2 && V.doc) V.pinch = { d: span(e.touches) || 1, z: V.zoom }; }, { passive: true });
    V.pages.addEventListener("touchmove", e => {
      if (!V.pinch || e.touches.length !== 2) return;
      e.preventDefault();
      V.pinchZ = Math.min(4, Math.max(0.1, V.pinch.z * span(e.touches) / V.pinch.d));
      if (!V.pinchTick) V.pinchTick = requestAnimationFrame(() => { V.pinchTick = 0; keepPlace(() => { V.zoom = V.pinchZ; layout(); }); });
    }, { passive: false });
    const pinchEnd = e => { if (V.pinch && e.touches.length < 2) { V.pinch = null; V.seen.forEach(i => draw(i)); } };
    V.pages.addEventListener("touchend", pinchEnd, { passive: true }); V.pages.addEventListener("touchcancel", pinchEnd, { passive: true });
    dlg.addEventListener("keydown", e => {
      if (!V.doc || V.view.hidden || e.target === V.num) return;
      if ((e.key === "+" || e.key === "=") && !e.altKey) { e.preventDefault(); tool("in"); }
      else if (e.key === "-" && !e.altKey) { e.preventDefault(); tool("out"); }
      else if (e.key === "0" && (e.ctrlKey || e.metaKey)) { e.preventDefault(); tool("100"); }
    });
    q(".kgpdf-x").onclick = close;
    partsEl.addEventListener("click", e => { const b = e.target.closest("button[data-i]"); if (b) show(+b.dataset.i); });
    // click outside the box closes
    dlg.addEventListener("click", e => { if (e.target === dlg) close(); });
    dlg.addEventListener("close", () => { frame.src = "about:blank"; closeDoc(); });   // stops a big PDF still loading
  }
  // a download link: our /files/ route saves with ?download=1, our other files with the download attribute; another site's PDF
  // can't be forced to save from here, so it opens in a new tab, where the browser's own Save button works
  // only the Owner downloads (owner 2026-10-21): the page marks the Owner view with <html data-kg-owner="1">; others get no button
  const OWNER = (document.documentElement.dataset.kgOwner === "1");
  function setDownload(el, it) {
    el.hidden = !OWNER; if (!OWNER) { el.removeAttribute("href"); return; }
    const u = new URL(it.url, location.href), ours = u.origin === location.origin;
    el.removeAttribute("download"); el.removeAttribute("target"); el.removeAttribute("rel");
    if (ours && u.pathname.startsWith("/files/")) { u.searchParams.set("download", "1"); el.href = u.href; }
    else if (ours) { el.href = u.href; el.setAttribute("download", fileName(u)); }
    else { el.href = u.href; el.target = "_blank"; el.rel = "noopener"; }
    el.title = ours ? "Save the PDF" : "Opens the PDF on GeologyOntario's site – save it from there";
  }
  function show(i) {
    k = (i + items.length) % items.length; const it = items[k];
    try { if (window.kgTrack) kgTrack("file: " + (fileName(new URL(it.url, location.href)) || it.title)); } catch (_) { }   // (Admin › Activity: every file opened)
    const host = new URL(it.url, location.href).origin === location.origin ? "Ore Brain" : "GeologyOntario (public)";
    const sub = [it.part && `${it.part} of ${items.length}`, it.pages && `${it.pages} pages`, host].filter(Boolean).join(" · ");
    titleEl.textContent = it.title; titleEl.title = it.title; subEl.textContent = sub;
    recEl.hidden = !it.record; if (it.record) { recEl.href = it.record; }
    tabEl.href = it.url + (it.page > 1 && !it.url.includes("#") ? "#page=" + it.page : ""); setDownload(dlEl, it);
    partsEl.hidden = items.length < 2;
    partsEl.innerHTML = items.length < 2 ? "" : items.map((x, j) =>
      `<button type="button" class="kgpdf-btn" data-i="${j}" aria-pressed="${j === k}">${x.part || "Part " + (j + 1)}${x.pages ? ` · ${x.pages} pp` : ""}</button>`).join("");
    // our page viewer wherever PDF.js can read the file (phones too); the card only for a file it can't, on a device that can't frame it
    const src = sourceOf(it.url), asCard = !src && useCard();
    showCard(asCard ? it : null); frame.hidden = true; V.view.hidden = true;
    if (!asCard) {
      wait(`Loading the PDF… If it doesn't appear, <a href="${it.url.replace(/"/g, "&quot;")}" target="_blank" rel="noopener" data-nopdf>open it in a new tab</a>.`);
      frame.src = "about:blank";
      if (src) viewPdf(src, it); else { closeDoc(); frame.hidden = false; frame.src = framed(it); }
    }
  }
  // the card with a big Open button (it = null hides it)
  function showCard(it) {
    dlg.classList.toggle("kgpdf--card", !!it); card.hidden = !it; if (!it) return;
    cTitle.textContent = it.title; cSub.textContent = subEl.textContent; cOpen.href = it.url; setDownload(cDl, it);
    cNote.textContent = matchMedia("(pointer: coarse)").matches ? "It opens in your phone's own PDF viewer. Come back to this tab to keep browsing."
                                                                 : "This browser can't show a PDF inside the page, so it opens in a new tab.";
    frame.hidden = true; frame.src = "about:blank"; closeDoc(); V.view.hidden = true;
  }

  // ---- our own page viewer (PDF.js). One box per page, each centred on its own; only pages near the view are drawn, and pages
  // far away are dropped again, so a 110-page report with big maps stays light.
  const V = { doc: null, task: null, pg: [], zoom: 1, seen: new Set(), obs: null, gen: 0 };
  const PX = 96 / 72;   // CSS pixels per PDF point at 100%, like every browser's own PDF viewer
  const ZOOMS = [0.25, 0.33, 0.5, 0.67, 0.75, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4];
  let pdfLib = null;
  function loadPdfLib() {
    return pdfLib ||= new Promise((ok, no) => {
      if (window.pdfjsLib) return ok(window.pdfjsLib);
      const sc = document.createElement("script"); sc.src = "/lib/pdfjs/pdf.min.js";
      sc.onload = () => { const L = window.pdfjsLib; if (!L) return no(new Error("no PDF.js")); L.GlobalWorkerOptions.workerSrc = "/lib/pdfjs/pdf.worker.min.js"; ok(L); };
      sc.onerror = () => no(new Error("PDF.js didn't load"));
      document.head.appendChild(sc);
    }).catch(e => { pdfLib = null; throw e; });
  }
  // where PDF.js reads the file: ours only. GeologyOntario's and anything else stay with the browser's viewer, from their own site
  function sourceOf(url) {
    const u = new URL(url, location.href); u.hash = "";
    return u.origin === location.origin ? u.href : null;
  }
  function closeDoc() {
    V.gen++;
    if (V.obs) { V.obs.disconnect(); V.obs = null; }
    if (V.task) { try { V.task.destroy(); } catch { /* already gone */ } }
    V.doc = null; V.task = null; V.pg = []; V.seen.clear();
    if (V.pages) V.pages.textContent = "";
  }
  async function viewPdf(src, it) {
    closeDoc();
    const gen = V.gen, startPage = Math.max(0, (it.page || parseInt((/[#&]page=(\d+)/.exec(it.url) || [])[1], 10) || 1) - 1);
    try {
      const L = await loadPdfLib(); if (gen !== V.gen) return;
      const task = V.task = L.getDocument({ url: src, rangeChunkSize: 1048576, disableAutoFetch: true, disableStream: true, isEvalSupported: false });
      const doc = await task.promise; if (gen !== V.gen) { doc.destroy(); return; }
      const first = await doc.getPage(1); if (gen !== V.gen) return;
      const vp = first.getViewport({ scale: 1 });
      V.doc = doc; V.total.textContent = doc.numPages; V.num.value = 1;
      // every page starts with page 1's size; its own size replaces that when it is fetched
      V.pg = Array.from({ length: doc.numPages }, (_, i) => {
        const el = document.createElement("div"); el.className = "kgpdf-pg"; el.dataset.i = i;
        el.setAttribute("aria-label", `Page ${i + 1}`);
        V.pages.appendChild(el);
        return { el, w: vp.width, h: vp.height, page: i === 0 ? first : null, canvas: null, drawn: 0, job: null };
      });
      V.view.hidden = false; wait("");
      // 100%, or less when the window is narrower than the page (owner: "start at 100")
      V.zoom = Math.min(1, fitZoom(0));
      layout();
      V.obs = new IntersectionObserver(es => es.forEach(e => {
        const i = +e.target.dataset.i;
        if (e.isIntersecting) { V.seen.add(i); draw(i); } else { V.seen.delete(i); drop(i); }
      }), { root: V.pages, rootMargin: "600px 0px" });
      V.pg.forEach(p => V.obs.observe(p.el));
      if (startPage) goTo(startPage);
      V.pages.focus({ preventScroll: true });
    } catch (e) {
      if (gen !== V.gen) return;
      if (useCard()) { showCard(it); return; }   // a phone's frame would show one page or nothing
      closeDoc(); V.view.hidden = true; frame.hidden = false; frame.src = framed(it);   // the browser's own viewer, as before
    }
  }
  const room = () => Math.max(200, V.pages.clientWidth - 24);
  const fitZoom = i => room() / ((V.pg[i] || V.pg[0]).w * PX);
  function layout() {
    for (const p of V.pg) { p.el.style.width = Math.round(p.w * PX * V.zoom) + "px"; p.el.style.height = Math.round(p.h * PX * V.zoom) + "px"; }
    V.zl.textContent = Math.round(V.zoom * 100) + "%";
  }
  async function draw(i) {
    const p = V.pg[i], gen = V.gen; if (!p || !V.doc) return;
    const want = V.zoom; if (p.drawn === want || p.job) return;
    try {
      if (!p.page) {
        p.page = await V.doc.getPage(i + 1); if (gen !== V.gen) return;
        const v1 = p.page.getViewport({ scale: 1 });
        if (Math.abs(v1.width - p.w) > 0.5 || Math.abs(v1.height - p.h) > 0.5) keepPlace(() => { p.w = v1.width; p.h = v1.height; layout(); }, false);
      }
      // sharp on high-DPI screens, but never a canvas over ~16 million pixels (a 36-inch map at 300% would be far more); phones,
      // with far less memory for pictures (iPhones stop drawing canvases past a few hundred MB), get 5 million
      const scale = V.zoom * PX * (window.devicePixelRatio || 1), v = p.page.getViewport({ scale }), max = COARSE ? 5e6 : 16e6;
      const vv = v.width * v.height > max ? p.page.getViewport({ scale: scale * Math.sqrt(max / (v.width * v.height)) }) : v;
      const c = document.createElement("canvas"); c.width = Math.floor(vv.width); c.height = Math.floor(vv.height);
      p.job = p.page.render({ canvasContext: c.getContext("2d"), viewport: vv });
      await p.job.promise; p.job = null;
      if (gen !== V.gen || !V.seen.has(i)) { free(c); return; }
      if (p.canvas) free(p.canvas);
      p.canvas = c; p.el.appendChild(c); p.drawn = want;
      if (V.zoom !== want) draw(i);   // zoomed again while drawing
    } catch (e) { p.job = null; /* cancelled, or a damaged page: the white box stays */ }
  }
  // a canvas set to 0×0 gives its memory back at once (Safari otherwise holds it until a later clean-up)
  const free = c => { c.width = c.height = 0; c.remove(); };
  const COARSE = matchMedia("(pointer: coarse)").matches;
  function drop(i) {
    const p = V.pg[i]; if (!p) return;
    if (p.job) { try { p.job.cancel(); } catch { /* done */ } p.job = null; }
    if (p.canvas) { free(p.canvas); p.canvas = null; }
    p.drawn = 0;
    if (p.page && i > 0) p.page.cleanup();
  }
  // the page at the top of the view, and how far into it, so a zoom (or a page growing to its real size) keeps the place
  function place() {
    const top = V.pages.scrollTop + 12;
    for (const p of V.pg) { const b = p.el.offsetTop + p.el.offsetHeight; if (b > top) return { i: +p.el.dataset.i, f: (top - p.el.offsetTop) / p.el.offsetHeight }; }
    return { i: 0, f: 0 };
  }
  // keepX: a zoom keeps the middle of the view where it was; a page growing to its real size doesn't move the view sideways (a wide
  // map page further down only widens the scroll area – sliding over for it pushed the page being read off the left edge on phones)
  function keepPlace(change, keepX = true) {
    const at = place(), cx = V.pages.scrollLeft + V.pages.clientWidth / 2, sw = V.pages.scrollWidth;
    change();
    const p = V.pg[at.i]; if (!p) return;
    V.pages.scrollTop = p.el.offsetTop + at.f * p.el.offsetHeight - 12;
    if (keepX) V.pages.scrollLeft = sw ? cx * V.pages.scrollWidth / sw - V.pages.clientWidth / 2 : 0;
  }
  function setZoom(z) {
    z = Math.min(4, Math.max(0.1, z)); if (!V.doc || Math.abs(z - V.zoom) < 0.001) return;
    keepPlace(() => { V.zoom = z; layout(); });
    V.seen.forEach(i => draw(i));
  }
  function tool(t) {
    if (!V.doc) return;
    const cur = place().i;
    if (t === "prev") return goTo(cur - 1);
    if (t === "next") return goTo(cur + 1);
    if (t === "100") return setZoom(1);
    if (t === "fit") return setZoom(fitZoom(cur));
    if (t === "in") return setZoom(ZOOMS.find(z => z > V.zoom + 0.001) || 4);
    if (t === "out") return setZoom([...ZOOMS].reverse().find(z => z < V.zoom - 0.001) || 0.25);
  }
  function goTo(i) {
    if (!V.doc || !Number.isFinite(i)) { showPageNo(); return; }
    i = Math.min(V.pg.length - 1, Math.max(0, i));
    V.pages.scrollTop = V.pg[i].el.offsetTop - 12; showPageNo();
  }
  function showPageNo() { if (V.doc && document.activeElement !== V.num) V.num.value = place().i + 1; }
  // non-owners: the browser's own PDF toolbar (its Save and Print buttons) is hidden with #toolbar=0 (owner 2026-10-22: "If you can
  // hide save from non owners amazing do it"). Chrome and Edge honour it; Firefox ignores it; Ctrl+S still works – a deterrent, not a lock.
  // Every view: the pop-up uses the whole screen width and a report page fills it (owner 2026-10-23: "not full width"). Chrome
  // ignores view=FitH and opens at "fit page", so for a multi-page report the zoom is worked out from the frame's width for a
  // report page (~850 px wide at 100%), pinned to the page's left edge (",0,0" – a wide map sheet inside would otherwise shift
  // it right). A single sheet or unknown page count (usually a map) keeps "fit page". navpanes=0 drops the thumbnail strip
  // (the Owner can open it from the toolbar).
  function framed(it) {
    const url = it.url + (it.page > 1 && !it.url.includes("#") ? "#page=" + it.page : ""), w = frame.getBoundingClientRect().width || innerWidth - 32;
    const zoom = it.pages > 1 ? "&zoom=" + Math.max(50, Math.min(400, Math.floor((w - 48) / 850 * 100))) + ",0,0" : "";
    return url + (url.includes("#") ? "&" : "#") + (OWNER ? "" : "toolbar=0&") + "navpanes=0" + zoom;
  }
  const wait = html => { dlg.querySelector(".kgpdf-wait").innerHTML = html; };
  function close() { if (dlg && dlg.open) dlg.close(); }
  function openHere(list, start) {
    if (!list || !list.length) return;
    if (!dlg) build();
    asked++;
    items = list.map(x => typeof x === "string" ? { url: x, title: fileName(new URL(x, location.href)) } : x);
    if (!dlg.open) dlg.showModal();
    show(start || 0); dlg.querySelector(".kgpdf-x").focus();
  }
  // a report by its file number: the pop-up opens at once and fills in when the province's site has answered
  let asked = 0;
  async function reportHere(id, page, part) {
    if (!dlg) build();
    const mine = ++asked;
    items = []; titleEl.textContent = titleEl.title = `Report ${id}`; subEl.textContent = "GeologyOntario (public)"; partsEl.hidden = true;
    recEl.hidden = false; recEl.href = tabEl.href = recordUrl(id); dlEl.hidden = true;
    showCard(null); frame.hidden = true; V.view.hidden = true; closeDoc(); wait("Finding the report…");
    if (!dlg.open) dlg.showModal();
    const list = await lookUp(id);
    if (!dlg.open || mine !== asked) return;   // closed, or another report opened meanwhile
    if (!list || !list.length) {
      wait(`<span>${list ? "The province has no PDF online for this report." : "The province's site didn't answer. Close this and try again in a minute."}<br>` +
        `<a href="${recordUrl(id)}" target="_blank" rel="noopener" data-nopdf>Open its record page</a></span>`);
      return;
    }
    items = itemsFor(id, list);
    const at = Math.min(items.length, Math.max(1, part || 1)) - 1;
    if (page > 1) items[at].page = page;
    show(at);
  }
  // the topmost same-origin page that has this script shows the pop-up (so it covers the whole screen, not just an iframe)
  function host() {
    let h = window, w = window;
    while (w.parent && w.parent !== w) { try { w = w.parent; if (w.KGPdf) h = w; } catch { break; } }
    return h;
  }
  const open = (list, start) => { const h = host(); (h === window ? openHere : h.KGPdf._openHere)(list, start); };
  const report = (id, page, part) => { const h = host(); (h === window ? reportHere : h.KGPdf._reportHere)(id, page, part); };

  // ---- the click: on this page and on every same-origin iframe inside it
  function onClick(e) {
    if (e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey || e.defaultPrevented) return;
    const a = e.target.closest && e.target.closest("a[href]"); if (!a) return;
    const p = pick(a); if (!p) return;
    e.preventDefault(); e.stopPropagation(); e.stopImmediatePropagation();
    if (p.report) report(p.report, p.page, p.part); else open(p.items, 0);
  }
  function hook(doc) {
    if (!doc || doc.__kgPdf) return; doc.__kgPdf = true;
    doc.addEventListener("click", onClick, true);
    const frames = root => root.querySelectorAll && root.querySelectorAll("iframe").forEach(watchFrame);
    frames(doc);
    new MutationObserver(ms => ms.forEach(m => m.addedNodes.forEach(n => {
      if (n.nodeType !== 1) return; if (n.tagName === "IFRAME") watchFrame(n); else frames(n); }))).observe(doc.documentElement, { childList: true, subtree: true });
  }
  function watchFrame(f) {
    if (f.__kgPdf) return;   // the viewer's own frame
    const tryHook = () => { try { const d = f.contentDocument; if (d && d.readyState !== "uninitialized") hook(d); } catch { /* another site's frame */ } };
    if (!f.__kgPdfWatch) { f.__kgPdfWatch = true; f.addEventListener("load", tryHook); }
    tryHook();
  }

  window.KGPdf = { open, report, close, _openHere: openHere, _reportHere: reportHere };
  if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", () => hook(document)); else hook(document);
})();
