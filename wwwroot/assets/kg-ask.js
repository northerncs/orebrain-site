/* "? Ask" – questions, feature requests and problem reports to the owners (Services/UserRequests.cs, Knowledge Base\93, owner
   2026-10-22). Loaded by _Layout (a floating button bottom-right) and by /map (its rail button #rask – no floating button there).
   The panel opens in place; nothing about the page changes.
   On /map it sends the address (the whole view: layers, place, selection, 1D line, depth…) plus KGShell.snapshot() – the
   parts of the view the address doesn't hold.
   Phase 2 (owner 2026-10-22, "now do phase 2"): everyone can ask – signed-in partners and owners are known from the sign-in
   (data-signed="1" on this script tag), anyone else gives a name and an email (and a phone, owner 2026-10-30); up to 3 pictures, pasted (Ctrl+V – e.g. after
   Windows' Win+Shift+S) or chosen from files; big ones are shrunk here first.
   Owner 2026-10-23: "upload a file not just image" – up to 3 attachments: pictures, or PDF, Word, Excel, PowerPoint, CSV, text and
   zip files (8 MB each, 20 MB together; the server checks each by its first bytes). Pictures show as thumbnails, files as chips.
   And "screen capture of just one section": ✂ Snip takes the page (the browser asks which tab or screen), the user drags a box
   round the part they want, and it is attached – no other program needed. Paste (Ctrl+V) and drag-and-drop take files too.
   Owner 2026-12-06, "auto screen capture as well for all ticket requests": opening the panel takes a picture of the page as the
   visitor sees it (html2canvas, wwwroot/lib, loaded only then; the panel itself left out) and sends it as `screenshot`, apart from
   the 3 attachments (Services/UserRequests.cs stores it as 0-page-screenshot.jpg; the owners' email shows it). The map's frames
   (2D / 3D / 1D) are pictured one by one and laid under the page, so chips and panels over them stay on top; the 3D view is drawn
   afresh and read in the same moment (WebGL keeps no picture between frames). The panel shows it, with "Leave it out". */
(function () {
  "use strict";
  if (window.KGAsk) return;
  const me = document.currentScript, signed = !!me && me.dataset.signed === "1";
  const onMap = /^\/map(\/|$)/i.test(location.pathname);
  const SHOT_LIB = "/lib/html2canvas/html2canvas.min.js?v=1.4.1", SHOT_SIDE = 1600;   // (the page's picture: longest side, px)
  const MAX_PICS = 3, MAX_SIDE = 2400, MAX_BYTES = 4.5 * 1024 * 1024, MAX_FILE = 8 * 1024 * 1024, MAX_TOTAL = 20 * 1024 * 1024;
  // the types the server takes (Services/UserRequests.cs AllowedExt) – keep the two lists the same
  const EXTS = [".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".csv", ".txt", ".zip", ".png", ".jpg", ".jpeg", ".webp", ".gif"];
  const ICON = { pdf: "📕", doc: "📝", docx: "📝", xls: "📊", xlsx: "📊", csv: "📊", ppt: "📽", pptx: "📽", txt: "📄", zip: "🗜" };
  const extOf = n => { const m = /\.[^.]+$/.exec(n || ""); return m ? m[0].toLowerCase() : ""; };
  const sizeText = b => b < 1048576 ? Math.max(1, Math.round(b / 1024)) + " KB" : (b / 1048576).toFixed(1) + " MB";
  const css = `
  .kga-fab{position:fixed;right:16px;bottom:16px;z-index:9000;border:0;border-radius:22px;padding:9px 15px;font:600 14px system-ui,sans-serif;
    background:#1d2a33;color:#f2c14e;box-shadow:0 2px 10px rgba(0,0,0,.3);cursor:pointer}
  .kga-fab:hover{background:#26384a}
  .kga-dlg{border:0;border-radius:10px;padding:0;max-width:min(520px,calc(100vw - 32px));width:100%;max-height:calc(100vh - 32px);overflow:auto;
    box-shadow:0 8px 40px rgba(0,0,0,.4);font:14px/1.45 system-ui,sans-serif;color:#1b1b1b;background:#fff}
  .kga-dlg::backdrop{background:rgba(0,0,0,.35)}
  .kga-dlg form{padding:16px 18px}
  .kga-dlg h2{margin:0 0 4px;font-size:18px}
  .kga-dlg .kga-sub{margin:0 0 12px;color:#555;font-size:13px}
  .kga-dlg label{display:block;margin:10px 0 3px;font-weight:600;font-size:13px}
  .kga-dlg input,.kga-dlg textarea,.kga-dlg select{width:100%;box-sizing:border-box;font:inherit;padding:7px 8px;border:1px solid #bbb;border-radius:6px}
  .kga-dlg textarea{min-height:110px;resize:vertical}
  .kga-two{display:flex;flex-wrap:wrap;gap:0 8px}.kga-two>div{flex:1 1 140px;min-width:0}
  .kga-two label i{color:#b42318;font-style:normal}
  .kga-kinds{display:flex;gap:6px;flex-wrap:wrap}
  .kga-kinds label{display:inline-flex;align-items:center;gap:5px;margin:0;font-weight:500;border:1px solid #ccc;border-radius:16px;padding:4px 10px;cursor:pointer}
  .kga-kinds input{width:auto}
  .kga-kinds label:has(input:checked){border-color:#b8860b;background:#fff6dc}
  .kga-hp{position:absolute;left:-9999px;width:1px;height:1px;overflow:hidden}
  .kga-pics{display:flex;gap:6px;flex-wrap:wrap;align-items:center;margin-top:6px}
  .kga-pic{position:relative}.kga-pic img{display:block;height:64px;max-width:120px;object-fit:cover;border-radius:5px;border:1px solid #ccc}
  .kga-pic button{position:absolute;top:-6px;right:-6px;width:20px;height:20px;border-radius:50%;border:0;background:#333;color:#fff;font:13px/20px sans-serif;padding:0;cursor:pointer}
  .kga-file{display:inline-flex;align-items:center;gap:6px;height:64px;box-sizing:border-box;width:170px;padding:6px 10px;border:1px solid #ccc;border-radius:5px;background:#f7f7f7}
  .kga-file i{font-style:normal;font-size:24px}.kga-file span{display:flex;flex-direction:column;flex:1;min-width:0;font-size:12px;line-height:1.3}
  .kga-file b{font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;color:#1b1b1b}.kga-file small{color:#666}
  .kga-add{font:500 13px system-ui,sans-serif;border:1px dashed #999;border-radius:6px;padding:6px 10px;background:none;cursor:pointer;color:inherit}
  .kga-dlg.kga-over form{outline:2px dashed #b8860b;outline-offset:-6px}
  .kga-snip{position:fixed;inset:0;z-index:2147483000;background:#000;cursor:crosshair;user-select:none;touch-action:none}
  .kga-snip img{position:absolute;pointer-events:none}
  .kga-snip .kga-box{position:absolute;border:2px solid #f2c14e;box-shadow:0 0 0 9999px rgba(0,0,0,.45);pointer-events:none}
  .kga-snip .kga-bar{position:absolute;left:50%;top:12px;transform:translateX(-50%);display:flex;gap:8px;align-items:center;padding:8px 12px;border-radius:8px;
    background:#1d2a33;color:#fff;font:13px system-ui,sans-serif;box-shadow:0 2px 12px rgba(0,0,0,.5);cursor:default}
  .kga-snip .kga-bar button{font:600 13px system-ui,sans-serif;border-radius:6px;padding:5px 10px;cursor:pointer;border:1px solid #888;background:#2b3036;color:#fff}
  .kga-tip{font-size:12px;color:#666;margin:4px 0 0}
  .kga-shot{display:flex;align-items:center;gap:10px;margin:10px 0 0;font-size:12px;color:#555;background:#f4f4f4;border-radius:6px;padding:6px 8px}
  .kga-shot[hidden]{display:none}.kga-shot span{flex:1;min-width:0}
  .kga-shimg{flex:none !important;display:block;width:72px;height:44px;border-radius:4px;border:1px solid #ccc;overflow:hidden;background:#e8e8e8}
  .kga-shimg img{width:100%;height:100%;object-fit:cover;object-position:top left;display:block}
  .kga-wait{background:linear-gradient(90deg,#e4e4e4,#f7f7f7,#e4e4e4);background-size:200% 100%;animation:kgaw 1.2s linear infinite}
  @keyframes kgaw{to{background-position:-200% 0}}
  .kga-lnk{border:0;background:none;padding:0;font:inherit;color:#8a6400;text-decoration:underline;cursor:pointer;white-space:nowrap}
  .kga-ctx{margin:10px 0 0;font-size:12px;color:#555;background:#f4f4f4;border-radius:6px;padding:6px 8px}
  .kga-row{display:flex;gap:8px;justify-content:flex-end;margin-top:14px}
  .kga-row button{font:600 14px system-ui,sans-serif;border-radius:6px;padding:7px 14px;cursor:pointer;border:1px solid #888;background:#fff;color:inherit}
  .kga-row .kga-go{background:#1d2a33;color:#f2c14e;border-color:#1d2a33}
  .kga-msg{margin:10px 0 0;font-size:13px}
  .kga-msg.err{color:#a40000}
  .kga-thanks{padding:34px 24px 26px;text-align:center}.kga-thanks .kga-tick{font-size:40px;line-height:1;color:#2e7d32}
  .kga-dlg .kga-thanks h2,.kga-dlg .kga-thanks b{color:inherit}.kga-thanks h2{margin:10px 0 6px;font-size:20px}.kga-thanks p{margin:0 0 6px}.kga-thanks small{color:#777}
  @media (prefers-color-scheme:dark){.kga-dlg{background:#1f2328;color:#eee}.kga-dlg .kga-sub,.kga-ctx,.kga-tip{color:#bbb}.kga-ctx{background:#2b3036}.kga-file{background:#2b3036;border-color:#555}.kga-file b{color:#eee}.kga-file small{color:#bbb}
    .kga-shot{background:#2b3036;color:#bbb}.kga-lnk{color:#f2c14e}
    .kga-dlg input,.kga-dlg textarea,.kga-dlg select{background:#15181c;color:#eee;border-color:#555}.kga-row button{background:#2b3036}
    .kga-kinds label:has(input:checked){background:#3a3120}.kga-msg.err{color:#ff8a80}}`;
  const st = document.createElement("style"); st.textContent = css; document.head.appendChild(st);

  let dlg = null, pics = [], thanksTimer = 0;   // pics: the attachments, ready to send – { name, size, url (a data: URL), img }
  // the item this open is about, and the subject we filled for it (owner 2026-11-01: "I clicked the pond, then this rock" – an
  // untouched "About Pond: " stayed in the box; now each "Ask about this" replaces our own untouched subject)
  let about = "", autoSubject = "";
  const esc = s => String(s).replace(/[&<>"]/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" }[c]));
  const $ = sel => dlg.querySelector(sel);
  // what the request will carry, in plain words (shown under the form so the user knows what is sent)
  function context() {
    const q = new URLSearchParams(location.search);
    const c = { pageUrl: location.pathname + location.search, pageTitle: document.title, view: "page", mapUrl: null, mapState: null, selected: null };
    if (onMap) {
      const v = q.get("v") || (location.hash || "").replace("#", "") || "2d";
      c.view = ["2d", "3d", "1d", "geol"].includes(v) ? v : "2d";
      c.mapUrl = location.pathname + location.search;
      c.selected = q.get("sel");
      try { if (window.KGShell && KGShell.snapshot) c.mapState = KGShell.snapshot(); } catch (_) { }
      if (!q.get("v")) { const u = new URLSearchParams(location.search); u.set("v", c.view); c.mapUrl = location.pathname + "?" + u.toString(); }
    }
    // the item clicked: the button's own item wins over the address's selection (same "E,N,name" shape; no place when unknown)
    if (about && !(c.selected && c.selected.split(",").slice(2).join(",") === about)) c.selected = ",," + about.replace(/,/g, " ");
    return c;
  }
  function describe(c) {
    const who = signed ? "who you are (you're signed in), " : "";
    const item = c.selected ? c.selected.split(",").slice(2).join(",") || "the selected item" : null;
    if (!onMap) return `Sent with it: ${who}this page's address (${esc(c.pageTitle || c.pageUrl)})` + (item ? ` and ${esc(item)}` : "") + `.`;
    return `Sent with it: ${who}` + (item ? `the item you clicked (<b>${esc(item)}</b>), ` : "") +
           `and your map view (${esc(c.view.toUpperCase())}, the layers on, where you are) – the owners can open it exactly as you see it.`;
  }
  function build() {
    dlg = document.createElement("dialog"); dlg.className = "kga-dlg"; dlg.setAttribute("aria-labelledby", "kgaH");
    dlg.innerHTML = `<form method="dialog" novalidate>
      <h2 id="kgaH">Ask the owners</h2>
      <p class="kga-sub">A question, an idea for the site, or something that isn't working. It goes to the owners` +
      (signed ? `; you'll see their reply on <a href="/DataRoom/Requests">My requests</a>.</p>` : ` – they'll answer you by email.</p>`) + `
      <div class="kga-kinds" role="radiogroup" aria-label="Type">
        <label><input type="radio" name="kind" value="question" checked> Question</label>
        <label><input type="radio" name="kind" value="feature"> Feature request</label>
        <label><input type="radio" name="kind" value="problem"> Report a problem</label>
      </div>` +
      (signed ? "" : `<div class="kga-two">
        <div><label for="kgaN">Your name <i aria-hidden="true">*</i></label><input id="kgaN" maxlength="100" autocomplete="name" required></div>
        <div><label for="kgaP">Phone <i aria-hidden="true">*</i></label><input id="kgaP" type="tel" maxlength="40" autocomplete="tel" required></div>
        <div><label for="kgaE">Email <i aria-hidden="true">*</i></label><input id="kgaE" type="email" maxlength="200" autocomplete="email" required></div></div>
        <div class="kga-hp" aria-hidden="true"><label for="kgaW">Website</label><input id="kgaW" tabindex="-1" autocomplete="off"></div>`) + `
      <label for="kgaS">Subject</label><input id="kgaS" maxlength="200" required autocomplete="off">
      <label for="kgaB">Description</label><textarea id="kgaB" maxlength="4000" required></textarea>
      <label>Attachments <span style="font-weight:400">(optional, up to ${MAX_PICS})</span></label>
      <div class="kga-pics" id="kgaP"><span id="kgaA" style="display:contents"><button type="button" class="kga-add" id="kgaAF">+ Add a file</button>` +
      (navigator.mediaDevices && navigator.mediaDevices.getDisplayMedia ? ` <button type="button" class="kga-add" id="kgaSn" title="Take a picture of part of the screen">✂ Snip part of the screen</button>` : "") + `</span></div>
      <input type="file" id="kgaF" accept="${EXTS.join(",")}" multiple hidden>
      <p class="kga-tip">PDF, Word, Excel, PowerPoint, CSV, text, zip or pictures – up to 8 MB each. Screenshot: use ✂ Snip, or press
        Win+Shift+S, drag round the part you want, then Ctrl+V here. You can also drag files onto this box.</p>
      <div class="kga-shot" id="kgaSh" hidden></div>
      <p class="kga-ctx" id="kgaC"></p>
      <p class="kga-msg" id="kgaM" role="status" hidden></p>
      <div class="kga-row"><button type="button" class="kga-x">Cancel</button><button type="submit" class="kga-go">Send</button></div>
    </form>`;
    document.body.appendChild(dlg);
    $(".kga-x").onclick = () => dlg.close();
    // after a send the panel shows a thank-you, then closes by itself; the next open shows the empty form again
    const ty = document.createElement("div"); ty.className = "kga-thanks"; ty.hidden = true; ty.setAttribute("role", "status"); dlg.appendChild(ty);
    dlg.addEventListener("close", () => { clearTimeout(thanksTimer); ty.hidden = true; $("form").hidden = false; });
    $("form").addEventListener("submit", send);
    $("#kgaAF").onclick = () => $("#kgaF").click();
    if ($("#kgaSn")) $("#kgaSn").onclick = snip;
    $("#kgaSh").onclick = e => {
      const b = e.target.closest("[data-a]"); if (!b) return;
      shotOff = b.dataset.a === "off";
      if (shotOff || shot) drawShot(); else takeShot();
    };
    $("#kgaF").onchange = e => { addFiles([...e.target.files]); e.target.value = ""; };
    dlg.addEventListener("paste", e => {
      const files = [...(e.clipboardData ? e.clipboardData.items : [])].filter(i => i.kind === "file").map(i => i.getAsFile()).filter(Boolean);
      if (files.length) { e.preventDefault(); addFiles(files); return; }
      // (Doug Robinson 2026-11-03, "The question box is not accepting pictures with text": a picture copied together with text – from
      // Word, Outlook or a web page – comes as HTML, not as a file, so only its words were pasted and the picture was lost without a word.
      // Pictures carried inside the HTML are attached; ones it only points to can't be read here, so say so and how to send them.)
      const html = e.clipboardData ? e.clipboardData.getData("text/html") : "";
      if (!/<img\b/i.test(html)) return;
      const inl = [...html.matchAll(/<img\b[^>]*?\bsrc\s*=\s*["']?(data:image\/(?:png|jpeg|gif|webp);base64,[^"'\s>]+)/gi)].map(m => m[1]);
      if (inl.length) Promise.all(inl.map((u, i) => fetch(u).then(r => r.blob()).then(b => new File([b], `pasted-${i + 1}.${b.type.slice(6).replace("jpeg", "jpg")}`, { type: b.type }))))
        .then(addFiles).catch(() => say("The picture in what you pasted couldn't be read – use ✂ Snip, or save the picture and attach it.", true));
      else say("Only the words came across – the picture in what you pasted didn't. Use ✂ Snip to take it off the screen, or save the picture and attach it.", true);
    });
    dlg.addEventListener("dragover", e => { if ([...e.dataTransfer.types].includes("Files")) { e.preventDefault(); dlg.classList.add("kga-over"); } });
    dlg.addEventListener("dragleave", e => { if (e.target === dlg || !dlg.contains(e.relatedTarget)) dlg.classList.remove("kga-over"); });
    dlg.addEventListener("drop", e => { if (e.dataTransfer.files.length) { e.preventDefault(); dlg.classList.remove("kga-over"); addFiles([...e.dataTransfer.files]); } });
  }
  // ✂ Snip: the browser's own "share your screen" picker (this tab is offered first), one frame of it, then the user drags a box
  // round the part they want (Enter or "Whole screen" takes it all, Esc cancels). The panel steps aside while the frame is taken.
  async function snip() {
    if (pics.length >= MAX_PICS) { say(`Up to ${MAX_PICS} attachments, please.`, true); return; }
    dlg.close();
    let frame = null;
    try {
      const stream = await navigator.mediaDevices.getDisplayMedia({ video: { displaySurface: "browser" }, audio: false,
        preferCurrentTab: true, selfBrowserSurface: "include", surfaceSwitching: "exclude" });
      try {
        const v = document.createElement("video"); v.muted = true; v.playsInline = true; v.srcObject = stream; await v.play();
        await new Promise(r => setTimeout(r, 350));   // (the browser's "sharing" bar settles and the page repaints without the panel)
        frame = document.createElement("canvas"); frame.width = v.videoWidth; frame.height = v.videoHeight;
        frame.getContext("2d").drawImage(v, 0, 0);
      } finally { stream.getTracks().forEach(t => t.stop()); }
    } catch (_) { frame = null; }   // (the user said no in the picker)
    const blob = frame && frame.width ? await cropBox(frame) : null;
    showDlg();
    if (blob) await addFiles([new File([blob], "screenshot.png", { type: "image/png" })]);
    else if (frame === null) say("No screenshot taken. You can also press Win+Shift+S, drag round the part you want, then Ctrl+V here.");
  }
  function cropBox(frame) {
    return new Promise(done => {
      const ov = document.createElement("div"); ov.className = "kga-snip";
      ov.innerHTML = `<img alt=""><div class="kga-box" hidden></div><div class="kga-bar">Drag a box round the part you want
        <button type="button" data-a="all">Whole screen</button><button type="button" data-a="x">Cancel</button></div>`;
      const im = ov.querySelector("img"), box = ov.querySelector(".kga-box");
      im.src = frame.toDataURL("image/png");
      // the frame fitted to the window
      const k = Math.min(innerWidth / frame.width, innerHeight / frame.height), w = frame.width * k, h = frame.height * k;
      const ox = (innerWidth - w) / 2, oy = (innerHeight - h) / 2;
      Object.assign(im.style, { left: ox + "px", top: oy + "px", width: w + "px", height: h + "px" });
      let a = null, sel = null;
      const clampX = x => Math.max(ox, Math.min(ox + w, x)), clampY = y => Math.max(oy, Math.min(oy + h, y));
      function finish(r) {
        removeEventListener("keydown", key, true); ov.remove();
        if (!r) return done(null);
        const sx = Math.round((r.x - ox) / k), sy = Math.round((r.y - oy) / k), sw = Math.round(r.w / k), sh = Math.round(r.h / k);
        if (sw < 2 || sh < 2) return done(null);
        const cv = document.createElement("canvas"); cv.width = sw; cv.height = sh;
        cv.getContext("2d").drawImage(frame, sx, sy, sw, sh, 0, 0, sw, sh);
        cv.toBlob(b => done(b), "image/png");
      }
      const whole = () => finish({ x: ox, y: oy, w, h });
      function key(e) { if (e.key === "Escape") { e.preventDefault(); e.stopPropagation(); finish(null); } else if (e.key === "Enter") { e.preventDefault(); sel ? finish(sel) : whole(); } }
      addEventListener("keydown", key, true);
      ov.querySelector("[data-a=all]").onclick = whole;
      ov.querySelector("[data-a=x]").onclick = () => finish(null);
      ov.addEventListener("pointerdown", e => {
        if (e.target.closest(".kga-bar")) return;
        a = { x: clampX(e.clientX), y: clampY(e.clientY) }; ov.setPointerCapture(e.pointerId);
      });
      ov.addEventListener("pointermove", e => {
        if (!a) return;
        const x = clampX(e.clientX), y = clampY(e.clientY);
        sel = { x: Math.min(a.x, x), y: Math.min(a.y, y), w: Math.abs(x - a.x), h: Math.abs(y - a.y) };
        Object.assign(box.style, { left: sel.x + "px", top: sel.y + "px", width: sel.w + "px", height: sel.h + "px" }); box.hidden = false;
      });
      ov.addEventListener("pointerup", () => { if (!a) return; a = null; if (sel && sel.w > 6 && sel.h > 6) finish(sel); else { sel = null; box.hidden = true; } });
      document.body.appendChild(ov);
    });
  }
  // ---------- the page's picture (owner 2026-12-06): taken when the panel opens, sent with the request unless "Leave it out"
  let shot = null, shotJob = null, shotOff = false, shotSeq = 0, libJob = null;   // shot: { url (a JPEG data: URL), size }
  const loadLib = () => libJob || (libJob = new Promise((ok, fail) => {
    if (window.html2canvas) return ok();
    const t = document.createElement("script"); t.src = SHOT_LIB;
    t.onload = () => ok(); t.onerror = () => { libJob = null; fail(new Error("html2canvas")); };
    document.head.appendChild(t);
  }));
  const visibleIn = (el, w) => {
    const r = el.getBoundingClientRect(), cs = w.getComputedStyle(el);
    return r.width > 1 && r.height > 1 && r.right > 0 && r.bottom > 0 && r.left < w.innerWidth && r.top < w.innerHeight && cs.visibility !== "hidden" && +cs.opacity !== 0;
  };
  const bgOf = w => {
    for (const el of [w.document.documentElement, w.document.body]) {
      const c = el && w.getComputedStyle(el).backgroundColor;
      if (c && c !== "transparent" && !/^rgba\(.*,\s*0\)$/.test(c)) return c;
    }
    return "#fff";
  };
  const copyOf = cv => { const k = document.createElement("canvas"); k.width = cv.width; k.height = cv.height; k.getContext("2d").drawImage(cv, 0, 0); return k; };
  const isBlank = cv => {
    try { const t = document.createElement("canvas"); t.width = t.height = 8; const g = t.getContext("2d"); g.drawImage(cv, 0, 0, 8, 8);
          const d = g.getImageData(0, 0, 8, 8).data; for (let i = 0; i < d.length; i += 4) if (d[i] || d[i + 1] || d[i + 2]) return false; } catch (_) { }
    return true;
  };
  // a window's WebGL canvases, pictured now: the 3D view's own renderer (window.tour, as the line report uses) draws first and is read
  // at once; other three.js canvases are read just after the page's next frame, and kept only when that gave a picture
  async function glShots(w) {
    const out = []; let t = null;
    try { t = w.tour && w.tour.renderer && w.tour.scene && w.tour.camera ? w.tour : null; } catch (_) { }
    const own = t && t.renderer.domElement;
    const cvs = [...w.document.querySelectorAll("canvas")].filter(cv => cv.width && cv.height && (cv === own || /^three/i.test(cv.dataset.engine || "")) && visibleIn(cv, w));
    if (own && cvs.includes(own)) try { t.renderer.render(t.scene, t.camera); out.push([own, copyOf(own)]); } catch (_) { }
    const rest = cvs.filter(cv => cv !== own);
    if (rest.length) await new Promise(ok => {
      let once = false;
      const go = () => { if (once) return; once = true; rest.forEach(cv => { try { const k = copyOf(cv); if (!isBlank(k)) out.push([cv, k]); } catch (_) { } }); ok(); };
      w.requestAnimationFrame(go); setTimeout(go, 300);
    });
    return out;
  }
  // the box an iframe takes, for the empty stand-in the copy gets in its place (so nothing moves)
  const BOX = ["display", "position", "top", "right", "bottom", "left", "width", "height", "margin-top", "margin-right", "margin-bottom", "margin-left",
    "float", "flex-grow", "flex-shrink", "flex-basis", "align-self", "grid-area", "order", "z-index", "box-sizing", "vertical-align",
    "border-top-width", "border-right-width", "border-bottom-width", "border-left-width"];
  // one window as its visitor sees it: its frames first (each pictured the same way, two deep at most), then the page over them
  async function snapWin(w, s, depth) {
    const d = w.document, W = w.innerWidth, H = w.innerHeight;
    const out = document.createElement("canvas"); out.width = Math.max(1, Math.round(W * s)); out.height = Math.max(1, Math.round(H * s));
    const c = out.getContext("2d"); c.fillStyle = bgOf(w); c.fillRect(0, 0, out.width, out.height);
    const all = [...d.querySelectorAll("iframe")];
    const frames = depth < 2 ? all.filter(f => { try { const fd = f.contentDocument; return visibleIn(f, w) && fd && fd.documentElement && fd.readyState !== "loading" && f.contentWindow.location.href !== "about:blank"; } catch (_) { return false; } }) : [];
    // (the boxes that hold a frame lose their colour in the copy below, so it is painted here first, outermost first)
    const holders = [];
    frames.forEach(f => { for (let a = f.parentElement; a && a !== d.body && a !== d.documentElement; a = a.parentElement) if (!holders.includes(a)) holders.push(a); });
    holders.sort((a, b) => a.contains(b) ? -1 : b.contains(a) ? 1 : 0).forEach(a => {
      const bc = w.getComputedStyle(a).backgroundColor, r = a.getBoundingClientRect();
      if (bc && bc !== "transparent" && !/^rgba\(.*,\s*0\)$/.test(bc)) { c.fillStyle = bc; c.fillRect(r.left * s, r.top * s, r.width * s, r.height * s); }
    });
    for (const f of frames) {
      try {
        const r = f.getBoundingClientRect(), fc = await snapWin(f.contentWindow, s, depth + 1);
        c.drawImage(fc, (r.left + f.clientLeft) * s, (r.top + f.clientTop) * s, f.clientWidth * s, f.clientHeight * s);
      } catch (_) { }
    }
    const tags = [], tag = (el, a, v = "") => { el.setAttribute(a, v); tags.push([el, a]); };
    try {
      // where each iframe sits (its parent and the next element after it), for the stand-ins
      const boxes = all.map((f, i) => {
        if (!f.parentElement) return null;
        tag(f.parentElement, "data-kga-fp" + i);
        let n = f.nextElementSibling; while (n && n.tagName === "IFRAME") n = n.nextElementSibling;
        if (n) tag(n, "data-kga-fn" + i);
        const cs = w.getComputedStyle(f);
        return BOX.map(p => `${p}:${cs.getPropertyValue(p)}`).join(";") + ";border-style:solid;border-color:transparent;background:transparent";
      });
      const gl = await glShots(w);
      gl.forEach(([cv], i) => tag(cv, "data-kga-gl", String(i)));
      const skip = el => el.nodeType === 1 && (el === dlg || el.tagName === "IFRAME" || (el.classList && (el.classList.contains("kga-fab") || el.classList.contains("kga-snip"))));
      const pic = await window.html2canvas(d.documentElement, {
        x: w.scrollX, y: w.scrollY, width: W, height: H, windowWidth: W, windowHeight: H, scale: s,
        useCORS: true, logging: false, imageTimeout: 5000, backgroundColor: null, ignoreElements: skip,
        onclone: cd => {
          all.forEach((f, i) => {
            const p = boxes[i] && cd.querySelector(`[data-kga-fp${i}]`); if (!p) return;
            const ph = cd.createElement("div"), n = cd.querySelector(`[data-kga-fn${i}]`);
            ph.style.cssText = boxes[i]; p.insertBefore(ph, n && n.parentNode === p ? n : null);
            // (a frame shows through: whatever holds it is made see-through, the page's own colour is already under it)
            if (frames.includes(f)) for (let a = p; a; a = a.parentElement) a.style.setProperty("background", "transparent", "important");
          });
          gl.forEach(([, k], i) => { const cv = cd.querySelector(`canvas[data-kga-gl="${i}"]`), g = cv && cv.getContext("2d"); if (g) { g.clearRect(0, 0, cv.width, cv.height); g.drawImage(k, 0, 0, cv.width, cv.height); } });
        },
      });
      c.drawImage(pic, 0, 0, out.width, out.height);
    } finally { tags.forEach(([el, a]) => el.removeAttribute(a)); }
    return out;
  }
  async function capture() {
    await loadLib();
    const s = Math.min(window.devicePixelRatio || 1, SHOT_SIDE / Math.max(innerWidth, innerHeight, 1));
    const cv = await snapWin(window, s, 0);
    let url = cv.toDataURL("image/jpeg", 0.82);
    if (bytesOf(url) > 1.5 * 1048576) url = cv.toDataURL("image/jpeg", 0.6);   // (the server takes up to 2 MB)
    return { url, size: bytesOf(url) };
  }
  function takeShot() {
    const seq = ++shotSeq; shot = null; drawShot("busy");
    shotJob = capture().then(r => { if (seq === shotSeq) { shot = r; drawShot(); } return r; },
                              () => { if (seq === shotSeq) { shot = null; drawShot(); } return null; });
  }
  function drawShot(busy) {
    const el = $("#kgaSh");
    if (shotOff) el.innerHTML = `<span>The picture of this page won't be sent.</span><button type="button" class="kga-lnk" data-a="on">Send it after all</button>`;
    else if (busy) el.innerHTML = `<i class="kga-shimg kga-wait" aria-hidden="true"></i><span>Taking a picture of this page to send with it…</span>`;
    else if (shot) {
      el.innerHTML = `<i class="kga-shimg"><img alt="Picture of this page"></i><span>A picture of this page, as you see it, goes with your request` +
        ` – so the owners see what you saw.</span><button type="button" class="kga-lnk" data-a="off">Leave it out</button>`;
      el.querySelector("img").src = shot.url; el.querySelector(".kga-shimg").title = `Picture of this page (${sizeText(shot.size)})`;
    }
    el.hidden = !shotOff && !busy && !shot;   // (no picture could be taken: nothing to show, the request goes without it)
  }
  const say = (t, err) => { const m = $("#kgaM"); m.hidden = false; m.className = "kga-msg" + (err ? " err" : ""); m.innerHTML = t; };
  // a picture → a data: URL, shrunk (longest side ≤ 2400 px, JPEG) when it is big, so it fits the server's 5 MB a picture
  function toDataUrl(file) {
    return new Promise((ok, fail) => {
      const rd = new FileReader();
      rd.onerror = fail;
      rd.onload = () => {
        const url = rd.result;
        if (file.size <= MAX_BYTES && /^data:image\/(png|jpeg|webp);/.test(url)) {
          const im = new Image(); im.onload = () => (Math.max(im.width, im.height) <= MAX_SIDE ? ok(url) : shrink(im)); im.onerror = fail; im.src = url;
        } else { const im = new Image(); im.onload = () => shrink(im); im.onerror = fail; im.src = url; }
      };
      function shrink(im) {
        const k = Math.min(1, MAX_SIDE / Math.max(im.width, im.height)), cv = document.createElement("canvas");
        cv.width = Math.round(im.width * k); cv.height = Math.round(im.height * k);
        const g = cv.getContext("2d"); g.fillStyle = "#fff"; g.fillRect(0, 0, cv.width, cv.height); g.drawImage(im, 0, 0, cv.width, cv.height);
        ok(cv.toDataURL("image/jpeg", 0.85));
      }
      rd.readAsDataURL(file);
    });
  }
  const readRaw = f => new Promise((ok, fail) => { const rd = new FileReader(); rd.onerror = fail; rd.onload = () => ok(rd.result); rd.readAsDataURL(f); });
  const bytesOf = u => Math.floor((u.length - u.indexOf(",") - 1) * 3 / 4);
  async function addFiles(files) {
    for (const f of files) {
      if (pics.length >= MAX_PICS) { say(`Up to ${MAX_PICS} attachments, please.`, true); break; }
      let name = f.name || "screenshot.png", ext = extOf(name);
      if (!ext && /^image\/(png|jpeg|webp|gif)$/.test(f.type)) { ext = "." + f.type.slice(6).replace("jpeg", "jpg"); name += ext; }
      if (!EXTS.includes(ext)) { say(`"${esc(name)}" can't be sent – attachments must be PDF, Word, Excel, PowerPoint, CSV, text, zip or a picture.`, true); continue; }
      const shrinkable = /^\.(png|jpe?g|webp)$/.test(ext);   // (pictures are shrunk to fit; a GIF is kept as it is)
      if (!shrinkable && f.size > MAX_FILE) { say(`"${esc(name)}" is ${sizeText(f.size)} – up to 8 MB a file, please.`, true); continue; }
      try {
        const url = shrinkable ? await toDataUrl(f) : await readRaw(f);
        if (/^data:image\/jpeg/.test(url) && !/\.jpe?g$/.test(ext)) name = name.replace(/\.[^.]+$/, ".jpg");   // (shrunk to a JPEG)
        const size = bytesOf(url);
        if (pics.reduce((s, p) => s + p.size, 0) + size > MAX_TOTAL) { say("That's over 20 MB together – please send fewer or smaller files.", true); continue; }
        pics.push({ name, size, url, img: /^\.(png|jpe?g|webp|gif)$/.test(extOf(name)) });
      } catch (_) { say(`"${esc(name)}" couldn't be read.`, true); }
    }
    drawPics();
  }
  function drawPics() {
    const box = $("#kgaP"); box.querySelectorAll(".kga-pic").forEach(n => n.remove());
    pics.forEach((p, i) => {
      const d = document.createElement("span"); d.className = "kga-pic"; d.title = `${p.name} (${sizeText(p.size)})`;
      d.innerHTML = (p.img ? `<img alt="">` : `<span class="kga-file"><i>${ICON[extOf(p.name).slice(1)] || "📄"}</i><span><b></b><small>${sizeText(p.size)}</small></span></span>`) +
        `<button type="button">×</button>`;
      if (p.img) { d.querySelector("img").src = p.url; d.querySelector("img").alt = p.name; } else d.querySelector("b").textContent = p.name;
      d.querySelector("button").setAttribute("aria-label", "Remove " + p.name);
      d.querySelector("button").onclick = () => { pics.splice(i, 1); drawPics(); };
      box.insertBefore(d, $("#kgaA"));
    });
    $("#kgaA").hidden = pics.length >= MAX_PICS;
    $("#kgaA").style.display = pics.length >= MAX_PICS ? "none" : "contents";
  }
  async function send(e) {
    e.preventDefault();
    const go = $(".kga-go");
    const subject = $("#kgaS").value.trim(), body = $("#kgaB").value.trim();
    const name = signed ? null : $("#kgaN").value.trim(), email = signed ? null : $("#kgaE").value.trim(), phone = signed ? null : $("#kgaP").value.trim();
    const digits = (phone || "").replace(/\D/g, "").length;
    if (!signed && (!name || !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(email) || digits < 7 || digits > 15)) {
      say("Please give your name, phone number and email address, so the owners can answer you.", true); return;
    }
    if (!subject || !body) { say("Please give a subject and a description.", true); return; }
    const c = context();
    go.disabled = true; say("Sending…");
    // the page's picture: waited for (up to 10 s) if it is still being taken; the request goes without it otherwise
    const sh = shotOff || !shotJob ? null : await Promise.race([shotJob, new Promise(ok => setTimeout(() => ok(null), 10000))]);
    const screenshot = sh && !shotOff ? sh.url : null;
    try {
      const r = await fetch("/api/requests", {
        method: "POST", credentials: "same-origin", headers: { "Content-Type": "application/json", "X-KG-Ask": "1" },
        body: JSON.stringify({ kind: $("input[name=kind]:checked").value, subject, body, pageUrl: c.pageUrl, pageTitle: c.pageTitle,
          view: c.view, mapUrl: c.mapUrl, mapState: c.mapState, selected: c.selected, name, email, phone,
          website: signed ? null : $("#kgaW").value, files: pics.map(p => ({ name: p.name, data: p.url })), screenshot })
      });
      const j = await r.json().catch(() => ({}));
      if (!r.ok) { say(esc(j.error || (r.status === 413 ? "The attachments are too big – please send fewer or smaller ones." : "That didn't send – please try again.")), true); go.disabled = false; return; }
      $("#kgaS").value = ""; $("#kgaB").value = ""; pics = []; drawPics();
      shotSeq++; shot = null; shotJob = null; shotOff = false; drawShot();
      go.disabled = false; $("#kgaM").hidden = true;
      const ty = $(".kga-thanks");
      ty.innerHTML = `<div class="kga-tick" aria-hidden="true">✓</div><h2>Thank you!</h2>` +
        (signed ? `<p>Request <b>#${j.id}</b> is with the owners.</p><p>You can follow it on <a href="/DataRoom/Requests">My requests</a>.</p>`
                : `<p>Your request is with the owners.</p><p>They'll answer you at <b>${esc(email)}</b>.</p>`) +
        `<small>This closes by itself.</small>`;
      $("form").hidden = true; ty.hidden = false;
      clearTimeout(thanksTimer); thanksTimer = setTimeout(() => dlg.close(), 4000);
    } catch (_) { say("That didn't send – please check the connection and try again.", true); go.disabled = false; }
  }
  // opts.about: the item the question is about (the map's selection chip) – named in the subject, ready to finish
  // (owner 2026-11-21, "the button to finish demo is not clickable. Dont grey it out": while the demo card (kg-welcome.js #kgwel)
  // is up, the form opens non-modal at the right – no shade, the demo's Back / Start exploring stay clickable)
  function showDlg() {
    const demo = document.getElementById("kgwel");
    const side = { position: "fixed", top: "50%", left: "auto", right: "24px", margin: "0", zIndex: "100001", transform: "translateY(-50%)" };
    Object.keys(side).forEach(k => dlg.style[k] = demo ? side[k] : "");
    if (demo) dlg.show(); else dlg.showModal();
  }
  function open(opts) {
    if (!dlg) build();
    about = opts && typeof opts.about === "string" ? opts.about.trim() : "";
    const s = $("#kgaS"), untouched = !s.value.trim() || s.value === autoSubject;
    if (untouched) { autoSubject = about ? `About ${about}: ` : ""; s.value = autoSubject; }
    $("#kgaC").innerHTML = describe(context());
    $("#kgaM").hidden = true;
    clearTimeout(thanksTimer); $(".kga-thanks").hidden = true; $("form").hidden = false;   // (the form again, even straight after a thank-you)
    if (shotOff) drawShot(); else takeShot();   // (each open pictures the page as it is now; the panel is left out of it)
    if (!dlg.open) showDlg();
    const f = !signed && !$("#kgaN").value ? $("#kgaN") : $("#kgaS"); f.focus(); if (f === $("#kgaS")) f.setSelectionRange(f.value.length, f.value.length);
  }
  window.KGAsk = { open };
  if (onMap) { const b = document.getElementById("rask"); if (b) b.addEventListener("click", () => open()); }
  else {
    const b = document.createElement("button"); b.type = "button"; b.className = "kga-fab"; b.textContent = "? Ask";
    b.title = "Ask the owners – a question, an idea or a problem"; b.onclick = () => open(); document.body.appendChild(b);
  }
})();
