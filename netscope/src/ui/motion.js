"use strict";
/* NetScope motion layer: appearance, the startup sequence, the scope dial and small transitions.
   Loaded synchronously in <head>; DOM work waits for DOMContentLoaded. Every helper falls back to an
   instant update where the page cannot animate (reduced motion, or a test document without a renderer). */
const UI = (() => {
  const doc = typeof document !== "undefined" ? document : null;
  const root = doc ? doc.documentElement : null;
  const win = typeof window !== "undefined" ? window : null;
  const frame = typeof requestAnimationFrame === "function" ? requestAnimationFrame : null;
  const clock = () => (typeof performance !== "undefined" && performance.now ? performance.now() : Date.now());
  const query = q => { try { return Boolean(win && win.matchMedia && win.matchMedia(q).matches); } catch (_) { return false; } };
  const reduced = query("(prefers-reduced-motion: reduce)");
  const live = Boolean(win && frame) && !reduced;
  const byId = id => (doc ? doc.getElementById(id) : null);
  const later = (fn, ms) => setTimeout(fn, ms);
  const store = {
    get: key => { try { return sessionStorage.getItem(key); } catch (_) { return null; } },
    set: (key, value) => { try { sessionStorage.setItem(key, value); } catch (_) { /* private mode */ } }
  };
  const SVG = "http://www.w3.org/2000/svg";

  /* Appearance: the choice made in this tab, otherwise the system setting. */
  let chosen = store.get("netscope-theme");
  function applyTheme(name) {
    if (root) root.setAttribute("data-theme", name);
    const toggle = byId("theme-toggle");
    if (toggle) toggle.setAttribute("aria-pressed", String(name === "dark"));
  }
  applyTheme(chosen || (query("(prefers-color-scheme: dark)") ? "dark" : "light"));

  /* The startup sequence plays once per tab; reloads and reduced motion skip it. */
  const intro = Boolean(root) && live && !store.get("netscope-intro");
  if (root) {
    root.classList.add("js");
    root.classList.add(intro ? "splash-on" : "no-splash");
  }
  if (intro) store.set("netscope-intro", "1");

  function toggleTheme() {
    const next = root.getAttribute("data-theme") === "dark" ? "light" : "dark";
    chosen = next;
    store.set("netscope-theme", next);
    if (!live || typeof doc.startViewTransition !== "function") { applyTheme(next); return; }
    const box = byId("theme-toggle").getBoundingClientRect();
    const x = box.left + box.width / 2, y = box.top + box.height / 2;
    const radius = Math.hypot(Math.max(x, win.innerWidth - x), Math.max(y, win.innerHeight - y));
    const change = doc.startViewTransition(() => applyTheme(next));
    change.ready.then(() => {
      root.animate({clipPath: ["circle(0px at " + x + "px " + y + "px)", "circle(" + radius + "px at " + x + "px " + y + "px)"]},
        {duration: 680, easing: "cubic-bezier(.3,.75,.2,1)", pseudoElement: "::view-transition-new(root)"});
    }).catch(() => {});
  }

  let introDone = !intro;
  function finishIntro(quick) {
    if (introDone || !doc) return;
    introDone = true;
    const body = doc.body, splash = byId("splash"), tile = byId("splash-tile"), mark = byId("brand-mark");
    const settle = () => {
      if (splash && splash.parentNode) splash.parentNode.removeChild(splash);
      body.classList.add("ready");
      body.classList.add("landed");
    };
    try {
      if (!splash) { settle(); return; }
      splash.classList.add("managed");
      aimIris(splash, tile);
      splash.classList.add("leaving");
      body.classList.add("ready");
      const from = tile && tile.getBoundingClientRect(), to = mark && mark.getBoundingClientRect();
      if (!from || !to || !to.width || typeof tile.animate !== "function") { later(settle, 1000); return; }
      const scale = to.width / from.width;
      const dx = to.left + to.width / 2 - (from.left + from.width / 2);
      const dy = to.top + to.height / 2 - (from.top + from.height / 2);
      const flight = tile.animate([
        {transform: "translate(0px,0px) scale(1)", borderRadius: "31px"},
        {transform: "translate(" + dx + "px," + dy + "px) scale(" + scale + ")", borderRadius: (10 / scale) + "px"}
      ], {duration: quick ? 520 : 860, easing: "cubic-bezier(.62,0,.22,1)", fill: "forwards"});
      // The cover keeps opening after the tile lands, so the splash leaves once both are done.
      later(settle, quick ? 760 : 1080);
    } catch (_) { settle(); }
  }

  // The iris and the converging light both centre on the tile.
  function aimIris(splash, tile) {
    if (!splash || !tile || !win) return;
    const box = tile.getBoundingClientRect();
    if (!box.width) return;
    splash.style.setProperty("--ix", (box.left + box.width / 2) + "px");
    splash.style.setProperty("--iy", (box.top + box.height / 2) + "px");
  }

  /* A short burst of light when a run completes: dial flash, segment wave, headline sheen. */
  let bloomTimer = null;
  function bloom() {
    if (!live || !doc.body) return;
    doc.body.classList.remove("bloom");
    void doc.body.offsetWidth;
    doc.body.classList.add("bloom");
    clearTimeout(bloomTimer);
    bloomTimer = later(() => doc.body.classList.remove("bloom"), 2300);
  }

  /* Glass follows the pointer with a soft specular light; only the surface under the pointer is touched. */
  function setupLight() {
    if (!live) return;
    let lit = null, queued = null;
    const apply = () => {
      const event = queued; queued = null;
      if (!event) return;
      const target = event.target && event.target.closest ? event.target.closest(".glass,.metric") : null;
      if (target !== lit) {
        if (lit) lit.classList.remove("lit");
        lit = target;
        if (lit) lit.classList.add("lit");
      }
      if (lit) {
        const box = lit.getBoundingClientRect();
        lit.style.setProperty("--mx", (event.clientX - box.left) + "px");
        lit.style.setProperty("--my", (event.clientY - box.top) + "px");
      }
    };
    doc.addEventListener("pointermove", event => { if (!queued) frame(apply); queued = event; }, {passive: true});
    doc.addEventListener("pointerleave", () => { if (lit) lit.classList.remove("lit"); lit = null; });
  }

  /* Numbers count toward their new value; text without numbers simply swaps in. */
  const shown = new WeakMap();
  function pop(node) {
    if (live && node && typeof node.animate === "function") {
      node.animate([{transform: "scale(.86)", opacity: .3}, {transform: "scale(1)", opacity: 1}],
        {duration: 520, easing: "cubic-bezier(.3,1.5,.5,1)"});
    }
  }
  function count(node, text) {
    if (!node) return;
    const tile = node.closest ? node.closest(".metric") : null;
    if (tile && tile.classList) tile.classList.toggle("live", text !== "—");
    const before = shown.has(node) ? shown.get(node) : node.textContent;
    shown.set(node, text);
    if (!live || before === text) { node.textContent = text; return; }
    const to = (text.match(/\d+/g) || []).map(Number);
    const old = (String(before).match(/\d+/g) || []).map(Number);
    const sameShape = String(before).replace(/\d+/g, "#") === text.replace(/\d+/g, "#");
    if (!to.length || (old.length && !sameShape)) { node.textContent = text; pop(node); return; }
    const from = old.length ? old : to.map(() => 0);
    const start = clock(), span = 760;
    if (!old.length) pop(node);
    const step = () => {
      if (shown.get(node) !== text) return;
      const t = Math.min(1, (clock() - start) / span), eased = 1 - Math.pow(1 - t, 3);
      let index = 0;
      node.textContent = text.replace(/\d+/g, () => {
        const value = Math.round(from[index] + (to[index] - from[index]) * eased);
        index++;
        return String(value);
      });
      if (t < 1) frame(step);
    };
    frame(step);
  }

  /* An address resolves like a receiver locking onto a signal. */
  function decode(node, text) {
    if (!node) return;
    const before = shown.has(node) ? shown.get(node) : node.textContent;
    shown.set(node, text);
    if (!live || before === text || !/[0-9a-f]/i.test(text) || text.length > 45) { node.textContent = text; return; }
    const glyphs = "0123456789abcdef", chars = Array.from(text), start = clock(), span = 620;
    const step = () => {
      if (shown.get(node) !== text) return;
      const t = Math.min(1, (clock() - start) / span), locked = Math.floor(t * t * chars.length);
      node.textContent = chars.map((c, i) => i < locked || c === "." || c === ":" ? c
        : glyphs[Math.floor(Math.random() * (/\d/.test(c) ? 10 : 16))]).join("");
      if (t < 1) frame(step); else node.textContent = text;
    };
    frame(step);
  }

  /* The scope dial: one arc per check, grouped by kind, lit as each result arrives. */
  const GROUPS = [["ip", "出口 IP"], ["dns", "DNS"], ["tcp", "TCP"], ["udp", "UDP"], ["platform", "平台"]];
  const FINAL = {ok: "ok", partial: "partial", fail: "fail", unknown: "unknown", skipped: "unknown", unavailable: "unknown"};
  const dial = {key: "", segs: new Map(), status: new Map(), running: false};
  const R = 120, C = 160;
  function point(radius, degrees) {
    const a = (degrees - 90) * Math.PI / 180;
    return [C + radius * Math.cos(a), C + radius * Math.sin(a)];
  }
  function shape(tag, attrs, parent) {
    const node = doc.createElementNS(SVG, tag);
    for (const name of Object.keys(attrs)) node.setAttribute(name, String(attrs[name]));
    if (parent) parent.appendChild(node);
    return node;
  }
  function buildDial(sites) {
    const svg = byId("scope-svg");
    if (!svg || !win) return false;
    const key = sites.map(s => s[0]).join("|");
    if (dial.key === key) return true;
    dial.key = key; dial.segs.clear(); dial.status.clear();
    while (svg.firstChild) svg.removeChild(svg.firstChild);
    const defs = shape("defs", {}, svg);
    const grad = shape("linearGradient", {id: "ring-ok", gradientUnits: "userSpaceOnUse", x1: 50, y1: 30, x2: 270, y2: 290}, defs);
    shape("stop", {offset: 0, class: "rg0"}, grad);
    shape("stop", {offset: 1, class: "rg1"}, grad);
    const glow = shape("filter", {id: "seg-glow", x: "-40%", y: "-40%", width: "180%", height: "180%"}, defs);
    shape("feGaussianBlur", {stdDeviation: 3.4, result: "soft"}, glow);
    const merge = shape("feMerge", {}, glow);
    shape("feMergeNode", {in: "soft"}, merge);
    shape("feMergeNode", {in: "SourceGraphic"}, merge);
    for (let d = 0; d < 360; d += 6) {
      const major = d % 30 === 0, inner = point(major ? 95 : 98, d), outer = point(102, d);
      shape("line", {x1: inner[0].toFixed(2), y1: inner[1].toFixed(2), x2: outer[0].toFixed(2), y2: outer[1].toFixed(2), class: major ? "tick major" : "tick"}, svg);
    }
    shape("circle", {cx: C, cy: C, r: 107, class: "lens-edge"}, svg);
    const groups = GROUPS.map(([id, label]) => [label, sites.filter(s => s[1] === id)]).filter(g => g[1].length);
    const total = groups.reduce((n, g) => n + g[1].length, 0);
    const cap = 4.5 / R * 180 / Math.PI, gap = 4.6, groupGap = 13;
    const span = (360 - groups.length * groupGap - (total - groups.length) * gap) / total;
    let angle = groupGap / 2, order = 0;
    const lit = shape("g", {filter: "url(#seg-glow)"}, svg);
    for (const [label, items] of groups) {
      const first = angle;
      items.forEach((site, i) => {
        const a = point(R, angle + cap), b = point(R, angle + span - cap);
        const path = shape("path", {d: "M" + a[0].toFixed(2) + " " + a[1].toFixed(2) + "A" + R + " " + R + " 0 0 1 " + b[0].toFixed(2) + " " + b[1].toFixed(2), class: "seg idle"}, lit);
        try { path.style.setProperty("--d", (order * 60) + "ms"); } catch (_) { /* optional stagger */ }
        const title = shape("title", {}, path);
        const name = site[2] + "（" + site[3] + "）";
        title.textContent = name;
        dial.segs.set(site[0], {path, title, name, mid: angle + span / 2});
        angle += span + (i < items.length - 1 ? gap : 0);
        order++;
      });
      const at = point(R + 22, (first + angle) / 2);
      const text = shape("text", {x: at[0].toFixed(1), y: at[1].toFixed(1), class: "glabel", "text-anchor": "middle", "dominant-baseline": "middle"}, svg);
      text.textContent = label;
      angle += groupGap;
    }
    return true;
  }
  function burst(seg, status) {
    const at = point(R, seg.mid);
    const ring = shape("circle", {cx: at[0].toFixed(2), cy: at[1].toFixed(2), r: 7, class: "ping " + status}, byId("scope-svg"));
    later(() => ring.remove(), 1000);
  }
  function orbit() {
    const ring = shape("circle", {cx: C, cy: C, r: R + 9, class: "orbit", pathLength: 1, transform: "rotate(-90 " + C + " " + C + ")"}, byId("scope-svg"));
    later(() => ring.remove(), 1600);
  }
  function updateDial(sites, rows, opts) {
    const scope = byId("scope");
    if (scope && scope.classList) scope.classList.toggle("running", Boolean(opts.running));
    if (!buildDial(sites)) return;
    for (const [key, seg] of dial.segs) {
      const row = rows ? rows[key] : null;
      const status = !row ? "idle" : row.status === "working" ? "working" : (FINAL[row.status] || "unknown");
      const before = dial.status.get(key);
      if (before === status) continue;
      dial.status.set(key, status);
      seg.path.setAttribute("class", "seg " + status);
      seg.title.textContent = seg.name + "：" + ((row && opts.labels[row.status]) || "待检测");
      if (live && before === "working" && status !== "working") burst(seg, status);
    }
    if (live && dial.running && !opts.running && opts.complete) { orbit(); bloom(); }
    dial.running = Boolean(opts.running);
  }

  /* Small status lights on the metric tiles, one per check. */
  function dots(sites, rows, labels) {
    if (!win || !doc.querySelectorAll) return;
    for (const box of Array.from(doc.querySelectorAll(".dots[data-group]"))) {
      const items = sites.filter(s => s[1] === box.getAttribute("data-group"));
      if (box.children.length !== items.length) {
        box.textContent = "";
        for (let i = 0; i < items.length; i++) box.appendChild(doc.createElement("i"));
      }
      items.forEach((site, i) => {
        const dot = box.children[i], row = rows ? rows[site[0]] : null;
        const status = !row ? "" : row.status === "working" ? "working" : (FINAL[row.status] || "unknown");
        if (dot.className.replace(" landed", "") !== status) {
          const was = dot.className;
          dot.className = status;
          if (live && was.indexOf("working") === 0 && status) {
            dot.classList.add("landed");
            later(() => dot.classList.remove("landed"), 380);
          }
        }
        dot.setAttribute("title", site[2] + "：" + ((row && labels[row.status]) || "待检测"));
      });
    }
  }

  function moveTabs() {
    const indicator = byId("tab-indicator");
    if (!indicator || !win) return;
    const tab = doc.querySelector('[role="tab"][aria-selected="true"]');
    if (!tab) return;
    indicator.style.width = tab.offsetWidth + "px";
    indicator.style.transform = "translateX(" + tab.offsetLeft + "px)";
  }

  /* Toasts replace the old inline notice line. Errors stay until cleared. */
  let toastTimer = null;
  function toast(text, sticky) {
    const box = byId("notice");
    if (!box) return;
    box.textContent = text;
    if (box.classList) box.classList.toggle("show", Boolean(text));
    clearTimeout(toastTimer);
    if (text && !sticky) toastTimer = later(() => { if (box.textContent === text) box.classList.remove("show"); }, 4200);
  }

  /* Submitting an exit IP to a public measurement service always asks first. */
  let dialog = 0;
  function confirmIp(ip) {
    return new Promise(resolve => {
      const box = byId("confirm"), ok = byId("confirm-ok"), cancel = byId("confirm-cancel"), scrim = byId("confirm-scrim");
      if (!box || !ok || !cancel) { resolve(true); return; }
      const session = ++dialog;
      const back = doc.activeElement;
      byId("confirm-ip").textContent = ip;
      if (box.classList) box.classList.remove("closing");
      box.hidden = false;
      const close = answer => {
        ok.removeEventListener("click", yes);
        cancel.removeEventListener("click", no);
        if (scrim) scrim.removeEventListener("click", no);
        doc.removeEventListener("keydown", keys, true);
        const hide = () => { if (session === dialog) { box.hidden = true; box.classList.remove("closing"); } };
        if (live) { box.classList.add("closing"); later(hide, 230); } else hide();
        if (back && typeof back.focus === "function") back.focus();
        resolve(answer);
      };
      const yes = () => close(true), no = () => close(false);
      const keys = event => {
        if (event.key === "Escape") { event.preventDefault(); no(); }
        else if (event.key === "Tab") { event.preventDefault(); (doc.activeElement === ok ? cancel : ok).focus(); }
      };
      ok.addEventListener("click", yes);
      cancel.addEventListener("click", no);
      if (scrim) scrim.addEventListener("click", no);
      doc.addEventListener("keydown", keys, true);
      if (typeof ok.focus === "function") ok.focus();
    });
  }

  function phase(name) {
    const orb = byId("orb");
    if (orb) orb.setAttribute("class", "orb " + name);
    if (doc && doc.body && doc.body.classList) doc.body.classList.toggle("scanning", name === "running");
  }
  function online(on) {
    const line = byId("splash-status");
    if (line) line.textContent = on ? "本机服务已连接" : "正在连接本机服务";
  }

  function setupRail() {
    const rail = doc.querySelector(".rail");
    if (!rail || !win) return;
    const buttons = Array.from(rail.querySelectorAll("[data-jump]"));
    const glow = byId("rail-glow");
    let current = buttons[0];
    const mark = button => {
      if (!button) return;
      current = button;
      buttons.forEach(b => b.classList.toggle("on", b === button));
      if (glow) glow.style.transform = "translate(" + (button.offsetLeft - 8) + "px," + (button.offsetTop - 8) + "px)";
    };
    const sections = buttons.map(b => byId(b.getAttribute("data-jump"))).filter(Boolean);
    if ("IntersectionObserver" in win) {
      const watch = new IntersectionObserver(entries => {
        for (const entry of entries) {
          if (entry.isIntersecting) mark(buttons.find(b => b.getAttribute("data-jump") === entry.target.id));
        }
      }, {rootMargin: "-38% 0px -56% 0px"});
      sections.forEach(section => watch.observe(section));
    }
    win.addEventListener("scroll", () => {
      if (win.innerHeight + win.scrollY >= doc.documentElement.scrollHeight - 4) mark(buttons[buttons.length - 1]);
    }, {passive: true});
    buttons.forEach(button => button.addEventListener("click", () => {
      const target = byId(button.getAttribute("data-jump"));
      if (target) target.scrollIntoView({behavior: reduced ? "auto" : "smooth", block: "start"});
      mark(button);
    }));
    win.addEventListener("resize", () => mark(current));
    mark(current);
  }


  function ready() {
    const toggle = byId("theme-toggle");
    if (toggle) toggle.addEventListener("click", toggleTheme);
    applyTheme(root.getAttribute("data-theme") || "light");
    if (win && !chosen && win.matchMedia) {
      try {
        win.matchMedia("(prefers-color-scheme: dark)").addEventListener("change", event => {
          if (!chosen) applyTheme(event.matches ? "dark" : "light");
        });
      } catch (_) { /* older engines */ }
    }
    setupRail();
    setupLight();
    moveTabs();
    if (win) win.addEventListener("resize", moveTabs);
    if (doc.fonts && doc.fonts.ready) doc.fonts.ready.then(moveTabs).catch(() => {});
    if (intro) {
      const splash = byId("splash");
      later(() => finishIntro(false), Math.max(0, 2300 - clock()));
      if (splash) {
        if (win.CSS && typeof CSS.registerProperty === "function") splash.classList.add("iris");
        aimIris(splash, byId("splash-tile"));
        splash.classList.add("managed");
        splash.addEventListener("click", () => finishIntro(true));
      }
      doc.addEventListener("keydown", () => finishIntro(true), {once: true});
    } else if (doc.body) {
      doc.body.classList.add("ready");
      doc.body.classList.add("landed");
    }
  }
  if (doc) {
    if (doc.readyState === "loading") doc.addEventListener("DOMContentLoaded", ready);
    else ready();
  }

  return {live, count, decode, pop, bloom, dial: updateDial, dots, tabs: moveTabs, toast, confirm: confirmIp, phase, online};
})();
