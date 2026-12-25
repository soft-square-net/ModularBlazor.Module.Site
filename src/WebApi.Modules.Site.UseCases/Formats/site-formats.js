/* Module.Site: chooses a post's format for this reader (Personalized Formatter F3). The page as served is the post's
   own (Standard) page; this may swap in another allowed format from /{post path}?format={key}. Settings and post
   features come from <script type="application/json" id="site-formats">. Modes: contextual (device, language, post;
   nothing stored or sent), personalized (asks; with consent a profile in localStorage), measure (also one anonymous
   beacon a view, with consent).
   The profile keeps what the reader agreed to: c ("y" or "n": the local profile) and m (1 or 0: the anonymous counts,
   absent when never asked). A reader who agreed before the site measured is asked about the counts alone, and nothing
   is sent until the answer. */
(function () {
  "use strict";
  var d = document, w = window, c;
  try { c = JSON.parse(d.getElementById("site-formats").textContent); } catch (e) { return; }
  var K = "site-formats", personal = c.mode === "personalized" || c.mode === "measure", ls = null;
  try { ls = w.localStorage; } catch (e) { /* blocked */ }
  function load() { try { return JSON.parse(ls.getItem(K)) || {}; } catch (e) { return {}; } }
  function save(v) { try { ls.setItem(K, JSON.stringify(v)); } catch (e) { /* full or blocked */ } }
  /* Contextual reads and writes nothing. */
  var st = personal ? load() : {}, agreed = personal && st.c === "y";
  var ar = /^ar\b/i.test(c.culture || ""), measure = c.mode === "measure" && !!c.beacon;
  var T = ar
    ? { q: "هل نختار لك طريقة عرض المقالات بحسب ما تقرؤه؟ تبقى تفضيلاتك في متصفحك" + (measure ? "، ونرسل إحصاءات مجهولة الهوية." : "."),
        m: "هل نرسل أيضًا إحصاءات مجهولة الهوية عن طرق العرض؟",
        y: "موافق", n: "لا، شكرًا", r: "امسح تفضيلاتي", p: "تفضيلات القراءة" }
    : { q: "May we lay out articles to suit how you read? Your preferences stay in your browser" + (measure ? "; we send anonymous counts." : "."),
        m: "May we also send anonymous layout counts?",
        y: "Yes", n: "No thanks", r: "Clear my preferences", p: "Reading preferences" };
  var width = w.innerWidth || d.documentElement.clientWidth || 1024;
  var device = width < 768 ? "mobile" : width < 1024 ? "tablet" : "desktop";
  var f = c.features || {}, words = (f.words || 0) * (ar ? 1.2 : 1); /* Arabic says as much in fewer words */

  function score(k) {
    var s = k === "full" ? 0.5 : 0.2, p;
    if (k === "full-visual") s += (f.images >= 6 || f.galleries > 0 ? 0.4 : 0) + (f.videos > 0 ? 0.2 : 0);
    else if (k === "full-skim") s += (device === "mobile" && words > 600 ? 0.4 : 0) + (words > 1200 ? 0.1 : 0);
    else if (k === "full-long-read") s += device !== "mobile" && words > 1500 ? 0.45 : 0;
    else if (k === "full-listen") s += f.audios > 0 ? 0.5 : 0;
    if (agreed) {
      p = (st.p || {})[k];
      if (p && p.v >= 3) s += 0.3 * (p.c / p.v - 0.5);
      if (k === "full-skim" && st.n >= 5 && st.dp / st.n < 0.4) s += 0.2;
    }
    return s;
  }

  function choose() {
    var keys = ["full"].concat((c.allowed || []).filter(function (k) { return k !== "full"; }));
    keys.sort(function (a, b) { return score(b) - score(a); });
    if (agreed && keys.length > 1 && Math.random() * 100 < (c.exploration || 0))
      return keys[1 + Math.floor(Math.random() * (keys.length - 1))];
    return keys[0];
  }

  var format = "full", depth = 0;

  function each(list, fn) { Array.prototype.slice.call(list).forEach(fn); }

  /* The variant holds the post alone; the page also has a trail, ads and the related posts, which stay. A designed page's
     post is an <article> right in the body: it is replaced where it is, and what is around it is not touched (an ad's frame
     that moves loads again). In the site's own page the post is laid out with the rest by that page's styles: the body is
     replaced, and the staging note, the trail and the related posts are put back. */
  function place(v) {
    var old = d.body, kids = old.children, post = null, i;
    for (i = 0; i < kids.length && !post; i++) if (/^article$/i.test(kids[i].tagName)) post = kids[i];
    var related = old.querySelector(".mud-widget-related"), above = old.querySelectorAll(".site-staging,.site-crumbs");
    var sheets = v.head.querySelectorAll("link[rel=stylesheet],style"), have = {};
    if (post) {
      each(d.head.querySelectorAll("link[rel=stylesheet]"), function (n) { have[n.href] = 1; });
      each(sheets, function (n) { if (!n.href || !have[n.href]) d.head.appendChild(d.importNode(n, true)); });
      var after = post.nextSibling;
      each(v.body.childNodes, function (n) { old.insertBefore(d.importNode(n, true), post); });
      post.remove();
      if (related && !old.contains(related)) old.insertBefore(related, after); /* the design had placed it in the post */
      return;
    }
    each(d.head.querySelectorAll("link[rel=stylesheet],style"), function (n) { n.remove(); });
    each(sheets, function (n) { d.head.appendChild(d.importNode(n, true)); });
    var body = d.importNode(v.body, true), first = body.firstChild;
    d.documentElement.replaceChild(body, old);
    each(above, function (n) { body.insertBefore(n, first); });
    if (related) body.appendChild(related);
  }

  function swap(k) {
    var lang = /[?&]lang=([^&#]*)/.exec(location.search);
    var url = location.pathname + "?format=" + encodeURIComponent(k) + (lang ? "&lang=" + lang[1] : "");
    fetch(url, { credentials: "omit" }).then(function (r) { return r.ok ? r.text() : null; }).then(function (html) {
      if (!html) return;
      var v = new DOMParser().parseFromString(html, "text/html");
      place(v);
      d.documentElement.setAttribute("data-format", k);
      format = k; depth = 0;
      footer();
      askMore(); /* the new body has no bar */
    }).catch(function () { /* the post's own page stays */ });
  }

  function el(tag, text, css) { var e = d.createElement(tag); if (text) e.textContent = text; if (css) e.style.cssText = css; return e; }
  var btn = "margin:4px;padding:6px 14px;border-radius:6px;border:1px solid currentColor;background:transparent;color:inherit;font:inherit;cursor:pointer";

  /* Agreed to the local profile before the site measured: the counts were never asked about. */
  function askMore() { if (measure && agreed && st.m == null) banner(true); }

  /* more: asks about the counts alone, so "No" keeps the local profile. */
  function banner(more) {
    var old = d.getElementById(K + "-ask"); if (old) old.remove();
    var b = el("div", "", "position:fixed;inset-inline:0;inset-block-end:0;z-index:2147483000;padding:12px 16px;background:#1b1b1b;color:#fff;font:15px/1.5 system-ui,Tahoma,sans-serif;text-align:start");
    b.id = K + "-ask"; b.setAttribute("role", "dialog"); b.setAttribute("dir", ar ? "rtl" : "ltr"); b.setAttribute("lang", ar ? "ar" : "en");
    b.appendChild(el("p", more ? T.m : T.q, "margin:0 0 6px"));
    function act(label, fn) { var a = el("button", label, btn); a.type = "button"; a.onclick = function () { fn(); b.remove(); }; b.appendChild(a); }
    act(T.y, function () {
      if (more) { st.m = 1; return save(st); }
      st = { c: "y", p: st.p || {}, n: st.n || 0, dp: st.dp || 0 };
      if (measure) st.m = 1; /* the question named the counts */
      save(st); agreed = true;
      var k = choose(); if (k !== format && k !== "full") swap(k);
    });
    act(T.n, function () {
      if (more) { st.m = 0; return save(st); }
      st = { c: "n" }; save(st); agreed = false;
    });
    if (st.c && !more) act(T.r, function () { try { ls.removeItem(K); } catch (e) { /* ignore */ } st = {}; agreed = false; });
    d.body.appendChild(b);
  }

  function footer() {
    if (!personal || d.getElementById(K + "-link")) return;
    var a = el("button", T.p, btn + ";display:block;margin:16px auto;font-size:14px;opacity:.8");
    a.type = "button"; a.id = K + "-link"; a.setAttribute("dir", ar ? "rtl" : "ltr"); a.onclick = function () { banner(); };
    d.body.appendChild(a);
  }

  function track() {
    var h = d.documentElement, r = (w.scrollY + w.innerHeight) / Math.max(1, h.scrollHeight);
    if (r > depth) depth = Math.min(1, r);
  }

  function leave() {
    w.removeEventListener("pagehide", leave);
    if (!agreed) return;
    track();
    var bucket = depth >= 0.98 ? 4 : depth >= 0.75 ? 3 : depth >= 0.5 ? 2 : depth >= 0.25 ? 1 : 0, done = depth >= 0.75;
    var p = st.p = st.p || {}, e = p[format] = p[format] || { v: 0, c: 0 };
    e.v++; if (done) e.c++;
    st.n = (st.n || 0) + 1; st.dp = (st.dp || 0) + depth;
    save(st);
    if (measure && st.m === 1 && navigator.sendBeacon)
      navigator.sendBeacon(c.beacon, JSON.stringify({ publicId: c.publicId, format: format, device: device, depthBucket: bucket, completed: done }));
  }

  function start() {
    footer();
    w.addEventListener("scroll", track, { passive: true });
    w.addEventListener("pagehide", leave);
    if (personal && !st.c) { banner(); return; } /* until asked: the post's own page */
    askMore();
    var k = choose();
    if (k !== "full") swap(k);
  }

  if (d.readyState === "loading") d.addEventListener("DOMContentLoaded", start); else start();
})();
