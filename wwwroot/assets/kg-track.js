// Visitor activity for Admin › Partners (Services/PartnerTracking.cs). The pages load this for everyone but an owner. A signed-in
// partner is known by their login; a public visitor only by an anonymous id in the kg_v cookie set here (no name, email or IP –
// owner 2026-10-23, "Partners + anonymous, linked"), so robots that don't run script are never counted. It sends short labels of
// what they do – a layer switched on, a tour, a view, a file opened – and, while the page is in front and the visitor has moved,
// clicked, typed or scrolled in the last 5 minutes, a heartbeat each minute: a tab left open adds no time (owner 2026-10-23,
// "1,2,3 … 4,5 yes"). Page views are logged by the server. kgTrack("label") records anything else; the pages send "view: 3D",
// "line: …", "project: …", "pick: …" and "file: …"; the Offer page's "offer: …" steps are sent from here.
// Added 2026-11-01 (owner: "Build 1–7", Knowledge Base\tracking-audit-2026-11-01.md): clicks and ticks inside the /map views'
// frames ("3D: Measure"), "search: …" (and "search (no result): …"), "video: <name> 25 %", "read: <page> 50 %" on long pages,
// "time: 3D view 4 min" / "time: Layers open 2 min" on /map, and "error: …" for script errors, failed /api calls and missing
// scripts. The tours send "tour: …" from map-viewer.js; the server adds "error: 404 …".
(function () {
  if (window.kgTrack) return;
  var lastH = null, last = "", lastAt = 0, first = null, active = Date.now(), srcSent = false;
  try {
    if (!/(^|;\s*)kg_v=[a-z0-9]{12,32}(;|$)/i.test(document.cookie)) {
      var id = "", r = new Uint8Array(8); (window.crypto || window.msCrypto).getRandomValues(r);
      for (var i = 0; i < r.length; i++) id += ("0" + r[i].toString(16)).slice(-2);
      document.cookie = "kg_v=" + id + "; max-age=34560000; path=/; samesite=lax" + (location.protocol === "https:" ? "; secure" : "");
    }
    // every page says which it is, with its full address (owner 2026-11-29, "track the map and the website"): the server's own page
    // log missed many – phones' back button and cached pages never reach it – so Admin › Activity showed reads of pages that weren't
    // in the trail. The server merges this with its own entry for the same page (PartnerTracking.Add), so a page counts once.
    if (window.top === window) first = (location.pathname + location.search).slice(0, 190);
  } catch (e) { /* no cookie, no tracking */ }
  // where this page came from, once per page (the server keeps it only for a visit's first page): the other site's name, a utm_source tag
  function source(o) {
    if (srcSent || window.top !== window) return; srcSent = true;
    try {
      var h = document.referrer ? new URL(document.referrer).hostname : "";
      if (h && h !== location.hostname) o.r = h;
      var u = new URLSearchParams(location.search).get("utm_source"); if (u) o.u = u.slice(0, 40);
      // the window's size (2026-12-07): Admin › Partners › Summary takes its pictures of their screens at this size
      if (innerWidth > 0 && innerHeight > 0) o.s = Math.round(innerWidth) + "x" + Math.round(innerHeight);
    } catch (e) { }
  }
  function send(a, p) {
    try {
      var o = {}; if (a) { o.a = a; o.h = lastH = here(); } if (p) o.p = p; source(o);
      // (2026-12-07: a heartbeat or leaving the page carries the address when it changed since the last step – the map moved or the 3D
      // camera turned without a click – so the investor summary's picture shows where they ended up)
      if (!a && !p && window.top === window && /^\/map\/?$/i.test(location.pathname)) { var hh = here(); if (hh !== lastH) { o.h = lastH = hh; } }
      var body = JSON.stringify(o);
      if (navigator.sendBeacon) navigator.sendBeacon("/api/track", new Blob([body], { type: "application/json" }));
      else fetch("/api/track", { method: "POST", body: body, headers: { "Content-Type": "application/json" }, keepalive: true });
    } catch (e) { /* tracking never gets in the way */ }
  }
  // the address the action happened at, sent with it so Admin › Activity's chip can open the same place (owner 2026-11-03): the
  // top page's (/map keeps its view, line and layers in it), or this page's when the top is another site
  function here() {
    var L = location; try { if (window.top.location.host === location.host) L = window.top.location; } catch (e) { }
    return (L.pathname + L.search + L.hash).slice(0, 1500);   // (300 until 2026-12-07: 16 % of /map addresses lost their layer list)
  }
  if (first) send(null, first);
  // a page shown again from the browser's back/forward memory loads nothing from the server: say it was opened again
  addEventListener("pageshow", function (e) { if (e.persisted && window.top === window) send(null, (location.pathname + location.search).slice(0, 190)); });
  // (sent 0.6 s later: /map writes its new view into the address 0.4 s after a change; leaving the page sends what is waiting)
  var waiting = [];
  function flush() { var w = waiting; waiting = []; w.forEach(function (x) { clearTimeout(x.t); send(x.a); }); }
  window.addEventListener("pagehide", function () { flush(); send(null); });
  window.kgTrack = function (label) {
    try {
      label = String(label || "").replace(/\s+/g, " ").trim();
      if (label.length < 2) return;
      var now = Date.now(); active = now;
      if (label === last && now - lastAt < 5000) return;   // a double click is one action
      last = label; lastAt = now;
      var x = { a: label.slice(0, 70) };
      x.t = setTimeout(function () { var i = waiting.indexOf(x); if (i >= 0) { waiting.splice(i, 1); send(x.a); } }, 600);
      waiting.push(x);
    } catch (e) { }
  };
  function text(el) { return (el.getAttribute("aria-label") || el.getAttribute("title") || el.textContent || "").replace(/\s+/g, " ").trim(); }
  function fileOf(h) { try { var p = new URL(h, location.href).pathname; return decodeURIComponent(p.slice(p.lastIndexOf("/") + 1)); } catch (e) { return ""; } }

  // layer switches and other ticks: "on: 2022 IP survey"; inside a /map view's frame "3D: on: …"
  function onChange(e, pre) {
    var t = e.target;
    if (!t || t.type !== "checkbox") return;
    var row = t.closest("label, summary");
    var name = row ? text(row) : "";
    if (name.length >= 2) kgTrack(pre + (t.checked ? "on: " : "off: ") + name);
  }

  // buttons (tours, tools) and files; links to other pages are logged as pages by the server
  function onClick(e, pre) {
    var el = e.target && e.target.closest && e.target.closest("button, a, [role=button], [data-play], [data-go], [data-tab], [data-v]");
    if (!el || el.closest("label, summary") || el.closest(".seg")) return;   // (the 1D/2D/3D switch sends "view: …" itself)
    if (el.closest("form.offer-form")) return;   // (the Offer form: its own steps below)
    if (el.tagName === "A") {
      var h = el.getAttribute("href") || "";
      // a .pdf (or other document) link: "file: name" – the pop-up viewer (kg-pdfview.js) sends the same label when it takes the click
      if (/\.(pdf|docx?|xlsx?|csv|zip|dxf|kmz)($|[?#])/i.test(h) || el.hasAttribute("data-pdf")) return kgTrack("file: " + (fileOf(h) || text(el)));
      if (!/^(#|javascript:)/.test(h)) return;
    }
    if (el.closest("[data-notrack]")) return;
    var n = text(el);
    if (el.querySelector(".m-d")) {   // (phone-to-feature distances in /m lists are never sent)
      var c = el.cloneNode(true), ds = c.querySelectorAll(".m-d");
      for (var i = 0; i < ds.length; i++) ds[i].parentNode.removeChild(ds[i]);
      n = text(c);
    }
    if (n.length < 2 || n.length > 50) return;
    kgTrack(pre + n);
  }

  // what someone types in a search box (the rail's "Find a layer or tool…", the tables' filters), once they stop typing; a list
  // with role=listbox next to the box that ends up with no options means nothing was found
  var searchT = null, searchLast = "";
  function onInput(e) {
    var t = e.target;
    if (!t || t.type !== "search") return;
    clearTimeout(searchT);
    searchT = setTimeout(function () {
      var q = (t.value || "").replace(/\s+/g, " ").trim().slice(0, 50);
      if (q.length < 2 || q === searchLast) return;
      searchLast = q;
      var box = t.closest("label") ? t.closest("label").parentElement : t.parentElement;
      var list = box && box.querySelector("[role=listbox]");
      var none = list && !list.hidden && !list.querySelector("[role=option]");
      kgTrack((none ? "search (no result): " : "search: ") + q);
    }, 1500);
  }

  // problems a visitor runs into (a stuck investor looks like a bored one otherwise): script errors, an /api call that failed, a
  // script or style sheet that didn't load – at most 3 a page, so a broken loop can't flood the visit
  var errs = 0;
  function err(label) { if (errs < 3 && label) { errs++; kgTrack("error: " + label); } }
  function watchErrors(w, pre) {
    try {
      w.addEventListener("error", function (e) {
        var t = e.target;
        if (t && t !== w && t.tagName) {   // a resource: only scripts and style sheets (map tiles off the edge are normal)
          if (t.tagName === "SCRIPT" || (t.tagName === "LINK" && /stylesheet/i.test(t.rel))) err(pre + "missing " + fileOf(t.src || t.href));
          return;
        }
        // (the file and line first: the server keeps 70 characters, and "Cannot read properties of unde…" with no place couldn't be traced –
        // visit logs 2026-11-04; map audit 2026-12-08)
        if (e.message && !/^Script error\.?$/.test(e.message)) err(pre + "script" + (e.filename ? " @" + fileOf(e.filename) + ":" + (e.lineno || 0) : "") + " – " + String(e.message).slice(0, 50));
      }, true);
      var f = w.fetch;
      if (f && !f.__kg) {
        var wrapped = function (u) {
          var url = String((u && u.url) || u || "");
          var p = f.apply(this, arguments);
          if (/\/api\//.test(url) && !/\/api\/(track|chat\/live)/.test(url)) {
            var path = url.replace(/^https?:\/\/[^/]+/, "").split("?")[0].slice(0, 45);
            p.then(function (r) { if (r.status >= 500) err(pre + path + " " + r.status); }, function (x) { if (!x || x.name !== "AbortError") err(pre + path + " failed"); });
          }
          return p;
        };
        wrapped.__kg = true; w.fetch = wrapped;
      }
    } catch (e) { }
  }

  // activity: here and in the same-site frames (the 2D map, 3D and 1D views are frames on /map); a frame's new page is hooked again.
  // A frame that loads this script itself (the 1D line page) labels its own clicks; the others are labelled from here, named by the frame
  var FRAME = { f2d: "2D", f3d: "3D", fgeo: "Geology", f1d: "1D" };
  function mark() { active = Date.now(); }
  function hook(doc, pre) {
    if (!doc || doc.__kgAct) return; doc.__kgAct = true;
    ["pointerdown", "pointermove", "keydown", "wheel", "scroll", "touchstart"].forEach(function (t) {
      doc.addEventListener(t, mark, { capture: true, passive: true });
    });
    if (pre == null) return;
    // (in the frames only the visitor's own clicks and ticks: the views tick their own boxes in code as they load and sync)
    var own = pre === "" ? function () { return true; } : function (e) { return e.isTrusted; };
    doc.addEventListener("change", function (e) { if (own(e)) onChange(e, pre); }, true);
    doc.addEventListener("click", function (e) { if (own(e)) onClick(e, pre); }, true);
    doc.addEventListener("input", onInput, true);
    var w = doc.defaultView; if (w && w !== window) watchErrors(w, pre);
  }
  function frames() {
    try {
      document.querySelectorAll("iframe").forEach(function (f) {
        try {
          var w = f.contentWindow, d = f.contentDocument;
          if (!d || !d.body) return;   // (about:blank while it loads: hooked on the next round)
          if (w && w.kgTrack) { hook(d); return; }
          hook(d, (FRAME[f.id] || (f.title || "Frame").split(" ")[0]) + ": ");
        } catch (e) { }
      });
    } catch (e) { }
  }
  hook(document, ""); watchErrors(window, "");
  frames(); setInterval(frames, 10000);

  // a search sent as a page (?q= on Documents and the like)
  try {
    var sq = new URLSearchParams(location.search), q0 = (sq.get("q") || sq.get("feature") || "").replace(/\s+/g, " ").trim();
    if (window.top === window && q0.length >= 2) { searchLast = q0.slice(0, 50); kgTrack("search: " + searchLast); }
  } catch (e) { }

  // videos: our own <video> files, and YouTube players (their iframe API's messages – enablejsapi=1 on the embed): started, then
  // 25 / 50 / 75 / 100 % watched
  function videoName(el) {
    var fig = el.closest("figure, .video16x9"), cap = fig && (fig.querySelector("figcaption") || (fig.nextElementSibling && fig.nextElementSibling.matches("p, figcaption, h3") ? fig.nextElementSibling : null));
    var n = (el.getAttribute("title") || el.getAttribute("aria-label") || "").replace(/\s+/g, " ").trim();
    if (!n && cap) n = cap.textContent.replace(/\s+/g, " ").trim();
    if (!n && el.tagName === "VIDEO") n = fileOf(el.currentSrc || (el.querySelector("source") || {}).src || "");
    return (n || "video").slice(0, 45);
  }
  var seen = {};
  function progress(name, t, d) {
    if (!(d > 0)) return;
    var r = t / d, pct = r >= 0.97 ? 100 : r >= 0.75 ? 75 : r >= 0.5 ? 50 : r >= 0.25 ? 25 : 0;
    var k = name in seen ? seen[name] : -1;
    if (pct > k) { seen[name] = pct; kgTrack("video: " + name + (pct ? " " + pct + " %" : " started")); }
  }
  document.addEventListener("play", function (e) { if (e.target.tagName === "VIDEO") progress(videoName(e.target), 0, 1); }, true);
  document.addEventListener("timeupdate", function (e) { var v = e.target; if (v.tagName === "VIDEO") progress(videoName(v), v.currentTime, v.duration); }, true);
  var yt = [];
  function ytHook() {
    document.querySelectorAll("iframe[src*='youtube']").forEach(function (f) {
      if (f.__kgYt || !/enablejsapi=1/.test(f.src)) return;
      f.__kgYt = true; var id = yt.push(f) - 1;
      var hello = function () { try { f.contentWindow.postMessage(JSON.stringify({ event: "listening", id: id, channel: "widget" }), "*"); } catch (e) { } };
      f.addEventListener("load", hello); hello(); setTimeout(hello, 1500);
    });
  }
  addEventListener("message", function (e) {
    if (!/^https:\/\/www\.youtube(-nocookie)?\.com$/.test(e.origin) || typeof e.data !== "string") return;
    try {
      var m = JSON.parse(e.data), f = yt.filter(function (x) { return x.contentWindow === e.source; })[0];
      if (!f || !m.info) return;
      if (m.info.duration) f.__kgDur = m.info.duration;
      if (m.info.playerState === 1 || m.info.currentTime > 0) progress(videoName(f), m.info.currentTime || 0, f.__kgDur || 0);
    } catch (x) { }
  });
  ytHook(); setTimeout(ytHook, 3000);

  // how far down a long page they read (the page is at least twice the window): 50 % and 100 %
  var readMax = 0;
  function readName() { return decodeURIComponent(location.pathname).replace(/\/$/, "").slice(0, 50) || "/"; }   // (titles are too long for a label)
  if (window.top === window && !/^\/map(\/|$)/i.test(location.pathname)) addEventListener("scroll", function () {
    var h = document.documentElement.scrollHeight, wh = innerHeight;
    if (h < wh * 2) return;
    var r = (scrollY + wh) / h, pct = r >= 0.95 ? 100 : r >= 0.5 ? 50 : 0;
    if (pct > readMax) { readMax = pct; kgTrack("read: " + readName() + " " + pct + " %"); }
  }, { passive: true });

  // time in each /map view and the rail panel or tool that's open, counted only while the visitor is active (like the heartbeat);
  // sent when the page is hidden or left: "time: 3D view 4 min", "time: Layers open 2 min"
  if (window.top === window && /^\/map\/?$/i.test(location.pathname)) {
    var spent = {};
    setInterval(function () {
      if (document.visibilityState !== "visible" || Date.now() - active > 300000) return;
      var b = document.body.classList, v = b.contains("v3d") ? "3D" : b.contains("v1d") ? "1D" : b.contains("vgeol") ? "Geology" : "2D";
      spent[v + " view"] = (spent[v + " view"] || 0) + 15;
      var p = document.querySelector("#rail .ri[aria-pressed='true'], #rail .ri.on");
      if (p) {
        var ic = p.querySelector(".ic"), n = (p.textContent || "").replace(ic ? ic.textContent : "", "").replace(/\s+/g, " ").trim().slice(0, 30);
        if (n) spent[n + " open"] = (spent[n + " open"] || 0) + 15;
      }
    }, 15000);
    var flush = function () {
      Object.keys(spent).forEach(function (k) { var m = Math.floor(spent[k] / 60); if (m >= 1) { send("time: " + k + " " + m + " min"); spent[k] -= m * 60; } });
    };
    addEventListener("pagehide", flush);
    document.addEventListener("visibilitychange", function () { if (document.visibilityState === "hidden") flush(); });
  }

  // the Offer page (/DataRoom/Offer, owner 2026-10-23 suggestion 2 – shown on Admin › Partners, never emailed): started, sent or
  // saved as a draft, left without sending, and the minutes on the page
  var offer = document.querySelector("form.offer-form");
  if (offer) {
    var opened = Date.now(), started = false, done = false, ended = false;
    offer.addEventListener("input", function () { if (!started) { started = true; kgTrack("offer: started"); } }, true);
    offer.addEventListener("submit", function (e) {
      var s = e.submitter, how = s && /draft/i.test((s.getAttribute("formaction") || "") + " " + (s.textContent || "")) ? "draft saved" : "sent";
      done = true; kgTrack("offer: " + how);
    });
    addEventListener("pagehide", function () {
      if (ended) return; ended = true;
      if (started && !done) send("offer: left without sending");
      var m = Math.round((Date.now() - opened) / 60000); if (m >= 1) send("offer: " + m + " min on the page");
    });
  }

  setInterval(function () { if (document.visibilityState === "visible" && Date.now() - active < 300000) send(null); }, 60000);
})();
