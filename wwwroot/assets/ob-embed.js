// Pages framed in a CMS page (/embed/..., _EmbedLayout): tell the page around us how tall we are, so its frame fits with no scroll bar.
// The message is fixed and versioned (Web Management\Apps\NEW-APP-CHECKLIST.md): { type: "ncs-app", v: 1, height }. The CMS's
// snippet only takes it from this app's own address.
(function () {
  if (window.parent === window) return;
  var last = 0;
  function send() {
    var h = Math.ceil(document.documentElement.scrollHeight);
    if (Math.abs(h - last) < 2) return;
    last = h;
    window.parent.postMessage({ type: "ncs-app", v: 1, height: h }, "*");
  }
  window.addEventListener("load", send);
  if (window.ResizeObserver) new ResizeObserver(send).observe(document.body);
  else setInterval(send, 1000);
  send();
})();
