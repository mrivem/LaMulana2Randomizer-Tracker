// LM2 Check Tracker - UI. Sin dependencias.
// Datos estaticos: /data/locations.json (posicion de cada check), fields.json (grilla), maps.json (imagenes)
// Datos vivos: WebSocket /ws -> {t:"state"} completo, {t:"pos"} posicion del jugador
"use strict";

const $ = (s) => document.querySelector(s);
const el = (tag, cls, text) => {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text != null) e.textContent = text;
  return e;
};
const STATUS_LABEL = { checked: "Checked", seen: "Seen, not bought", reachable: "Reachable", blocked: "Blocked" };
// prioridad para pintar un punto del mapa que agrupa varios checks
const DOT_PRIORITY = ["reachable", "seen", "blocked", "checked"];
const EYE_SVG = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12z"/><circle cx="12" cy="12" r="3"/></svg>';
const TYPE_LABEL = { Chest: "chest", FreeStanding: "item", Shop: "shop", Dialogue: "NPC", Mural: "mural" };

const S = {
  locs: new Map(),     // id -> {field,k,j,fx,fy,cell}
  fields: new Map(),   // field -> {name, rows, cols, order}
  maps: new Map(),     // field -> {file, x[], y[], w, h}
  server: null,        // ultimo {t:"state"}
  pos: null,           // {field, vx, vy, fx, fy}
  viewField: null,     // campo que muestra el mapa
  follow: true,        // siempre arranca siguiendo al jugador (no se persiste apagado)
  zoom: load("zoom", 1),
  hideBlocked: load("hideBlocked", false),
  hideCompleted: load("hideCompleted", true),
  why: new Map(),      // id -> promesa de /api/why (se vacia con cada state: el progreso cambio)
  ws: null,
  lastZoneField: null,
  lastPlayerKey: null, // field,vx,vy: el mapa recentra al jugador solo al cambiar de celda
};

function load(k, d) { try { const v = localStorage.getItem("lm2t." + k); return v == null ? d : JSON.parse(v); } catch { return d; } }
function save(k, v) { try { localStorage.setItem("lm2t." + k, JSON.stringify(v)); } catch { /* sin storage */ } }

async function boot() {
  let locs, fields, maps;
  try {
    [locs, fields, maps] = await Promise.all(
      ["locations", "fields", "maps"].map((n) => fetch(`/data/${n}.json`).then((r) => { if (!r.ok) throw new Error(r.status); return r.json(); })));
  } catch {
    setConn("bad", "Tracker not responding, retrying...");
    setTimeout(boot, 2000);
    return;
  }
  for (const l of locs) if (l.cell) S.locs.set(l.id, l);
  for (const f of fields) S.fields.set(f.field, f);
  setMaps(maps);
  setInterval(refreshMaps, 10000); // capture.py va sumando celdas a los mapas armados
  $("#hideBlocked").checked = S.hideBlocked;
  $("#hideCompleted").checked = S.hideCompleted;
  setFollow(S.follow);
  wire();
  connect();
}

// imagen real > armada con capturas > placeholder generado
const mapRank = (file) => file.startsWith("generated/") ? 0 : file.startsWith("captured/") ? 1 : 2;
function setMaps(maps) {
  S.maps.clear();
  for (const [file, m] of Object.entries(maps)) {
    const cur = S.maps.get(m.field);
    if (!cur || mapRank(file) > mapRank(cur.file)) S.maps.set(m.field, { file, ...m });
  }
}
async function refreshMaps() {
  try {
    const r = await fetch("/data/maps.json", { cache: "no-store" });
    if (!r.ok) return;
    const before = JSON.stringify([...S.maps.values()].map((m) => [m.file, m.v]));
    setMaps(await r.json());
    if (JSON.stringify([...S.maps.values()].map((m) => [m.file, m.v])) !== before) renderMap();
  } catch { /* el tracker se reinicia: el WebSocket ya lo avisa */ }
}

// ---------------------------------------------------------------- WebSocket

function connect() {
  setConn("wait", "Connecting to the tracker...");
  const ws = new WebSocket(`ws://${location.host}/ws`);
  S.ws = ws;
  ws.onmessage = (ev) => {
    const msg = JSON.parse(ev.data);
    if (msg.t === "state") { S.server = msg; S.pos = msg.pos; S.why.clear(); render(); }
    else if (msg.t === "pos") { S.pos = msg.pos; onPos(); }
    else if (msg.t === "retake") retakeAck(msg);
  };
  ws.onclose = () => { setConn("bad", "Lost connection to the tracker, retrying..."); setTimeout(connect, 2000); };
}
function send(obj) { if (S.ws && S.ws.readyState === 1) S.ws.send(JSON.stringify(obj)); }

function setConn(kind, text) {
  const c = $("#conn");
  c.className = "conn " + kind;
  c.querySelector(".txt").textContent = text;
}

// ---------------------------------------------------------------- estado derivado

function checks() {
  return (S.server?.checks || []).map((c) => ({ ...c, pos: S.locs.get(c.id) }));
}
function zonesOf(list) {
  const by = new Map();
  for (const c of list) {
    const f = c.pos ? c.pos.field : -1;
    if (!by.has(f)) by.set(f, []);
    by.get(f).push(c);
  }
  const order = (f) => S.fields.get(f)?.order ?? 999;
  return [...by.entries()].sort((a, b) => order(a[0]) - order(b[0]))
    .map(([field, items]) => ({
      field,
      name: S.fields.get(field)?.name || "Unplaced",
      items: items.sort((a, b) => (a.pos?.j - b.pos?.j) || (a.pos?.k - b.pos?.k) || (a.pos?.fy - b.pos?.fy) || (a.pos?.fx - b.pos?.fx) || a.name.localeCompare(b.name)),
    }));
}
const count = (items, st) => items.filter((c) => c.status === st).length;
const inCell = (c) => S.pos && c.pos && c.pos.field === S.pos.field && c.pos.k === S.pos.vx && c.pos.j === S.pos.vy;

// ---------------------------------------------------------------- render

function render() {
  const st = S.server;
  if (!st) return;
  const g = st.game || {};
  if (!g.connected) setConn("wait", "Waiting for the game (start La-Mulana 2 with the mod)");
  else if (!g.inGame) setConn("wait", "Game open, in menu");
  else setConn("ok", "In game" + (S.pos ? " - " + (S.fields.get(S.pos.field)?.name || "area " + S.pos.field) : ""));

  if (st.error) {
    $("#list").replaceChildren(el("p", "empty", "Could not load the seed: " + st.error));
    return;
  }
  $("#seedinfo").textContent = `Seed ${st.seed.hash} - starts in ${st.seed.startArea} with ${st.seed.startWeapon}` +
    (st.seed.warnings.length ? ` - ${st.seed.warnings.length} replay warnings` : "");

  const all = checks();
  const stats = $("#stats");
  stats.replaceChildren(
    stat("c", "Checked", `${count(all, "checked")}/${all.length}`),
    stat("r", "Reachable", count(all, "reachable")),
    stat("s", "To buy", count(all, "seen")),
    stat("b", "Blocked", count(all, "blocked")));

  renderList(all);
  renderTabs(all);
  renderMap();
}
function stat(cls, label, value) {
  const d = el("div", cls);
  d.append(el("dt", null, label), el("dd", null, String(value)));
  return d;
}

function renderList(all) {
  const list = $("#list");
  const keep = list.scrollTop;
  const frag = document.createDocumentFragment();
  for (const z of zonesOf(all)) {
    const reach = count(z.items, "reachable"), done = count(z.items, "checked"), seen = count(z.items, "seen");
    const here = S.pos && z.field === S.pos.field;
    if (S.hideCompleted && done === z.items.length && !here) continue; // zona terminada: fuera de la lista
    const sec = el("section", "zone");
    sec.dataset.field = z.field;
    if (here) sec.classList.add("here");
    if (done === z.items.length) sec.classList.add("done");
    const h = el("h3", null, z.name);
    const cnt = el("span", "count");
    cnt.append(`${done}/${z.items.length}`);
    if (reach) { cnt.append(" - "); cnt.append(el("b", null, `${reach} reachable`)); }
    if (seen) { cnt.append(" - "); cnt.append(el("b", "seen", `${seen} to buy`)); }
    h.append(cnt);
    h.title = "Show on map";
    h.addEventListener("click", () => showField(z.field, true));
    sec.append(h);

    const ol = el("ol");
    for (const c of z.items) {
      if (S.hideCompleted && c.status === "checked") continue;
      if (S.hideBlocked && c.status === "blocked") continue;
      ol.append(row(c));
    }
    if (!ol.children.length) ol.append(el("li", "empty", done === z.items.length ? "Area complete" : "Nothing to show with these filters"));
    sec.append(ol);
    frag.append(sec);
  }
  list.replaceChildren(frag);
  list.scrollTop = keep;
  if (S.lastZoneField == null && S.pos) scrollToZone(S.pos.field, false);
}

function row(c) {
  const li = el("li", "check " + c.status);
  li.dataset.id = c.id;
  if (inCell(c)) li.classList.add("incell");
  const dot = el("i", "d " + c.status);
  dot.setAttribute("aria-hidden", "true");
  const name = el("span", "name", c.name);
  name.title = `${c.name} - ${STATUS_LABEL[c.status]}${c.reason ? " (" + reasonText(c.reason) + ")" : ""}`;
  const coord = el("button", "coord", c.pos ? c.pos.cell : "?");
  coord.type = "button";
  coord.title = "Show on map";
  coord.setAttribute("aria-label", `${c.name}: cell ${c.pos ? c.pos.cell : "unknown"}, show on map`);
  coord.addEventListener("click", () => { if (c.pos) { showField(c.pos.field, true); highlight(c.id, true); } });
  const mark = el("button", "mark" + (c.manual ? " manual" : ""), c.status === "checked" ? "✓" : "");
  mark.type = "button";
  mark.title = c.manual ? "Manual mark (click to go back to what the game reports)" :
    c.status === "checked" ? "Mark as not checked" : "Mark as checked";
  mark.setAttribute("aria-label", mark.title + ": " + c.name);
  mark.addEventListener("click", () => send({ t: "toggle", id: c.id }));
  name.append(" ", el("span", "type", TYPE_LABEL[c.type] || c.type));
  let eye = el("span");
  if (c.status === "blocked") {
    eye = el("button", "eye");
    eye.type = "button";
    eye.setAttribute("aria-label", `What is missing for ${c.name}`);
    eye.innerHTML = EYE_SVG;
    const show = (e) => showWhyTip(e, c);
    eye.addEventListener("mouseenter", show);
    eye.addEventListener("focus", show);
    eye.addEventListener("click", show);
    eye.addEventListener("mousemove", moveTip);
    eye.addEventListener("mouseleave", hideTip);
    eye.addEventListener("blur", hideTip);
  }
  li.append(dot, name, eye, coord, mark);
  if (c.item) {
    const it = el("span", "item", (c.status === "seen" ? "for sale: " : "had: ") + c.item);
    li.append(it);
    name.title += ` - ${c.status === "seen" ? "for sale" : "had"}: ${c.item}`;
  }
  li.addEventListener("mouseenter", () => highlight(c.id, false));
  li.addEventListener("mouseleave", () => highlight(null, false));
  return li;
}
function reasonText(r) {
  return { game: "reported by the game", shop: "shop opened", manual: "marked by hand", progressive: "progressive item attributed here" }[r] || r;
}

function renderTabs(all) {
  const tabs = $("#zoneTabs");
  const zones = zonesOf(all);
  const fields = zones.map((z) => z.field);
  if (S.pos && !fields.includes(S.pos.field) && S.fields.has(S.pos.field)) fields.push(S.pos.field);
  tabs.replaceChildren(...fields.map((f) => {
    const z = zones.find((x) => x.field === f);
    const b = el("button", null, S.fields.get(f)?.name || "area " + f);
    b.type = "button";
    b.setAttribute("role", "tab");
    b.setAttribute("aria-selected", String(f === currentMapField()));
    if (S.pos && f === S.pos.field) b.classList.add("here");
    const reach = z ? count(z.items, "reachable") : 0;
    if (reach) b.append(el("b", null, String(reach)));
    b.addEventListener("click", () => showField(f, true));
    return b;
  }));
}

// el mapa sigue al jugador si "Seguir jugador" esta activo o si no se eligio otra zona a mano;
// la lista usa el mismo criterio, asi cambian juntos
const following = () => S.follow || S.viewField == null;
function currentMapField() {
  if (following() && S.pos) return S.pos.field;
  if (S.viewField != null) return S.viewField;
  if (S.pos) return S.pos.field;
  const first = zonesOf(checks())[0];
  return first ? first.field : 1;
}

function renderMap() {
  const field = currentMapField();
  const f = S.fields.get(field);
  const m = S.maps.get(field);
  $("#mapTitle").textContent = f ? f.name : "area " + field;
  $("#mapNote").textContent = !m ? "" : m.file.startsWith("generated/") ? "generated placeholder map (no real image yet)"
    : m.file.startsWith("captured/") ? "built from game screenshots" + (m.cells != null && f ? `: ${m.cells} of ${f.cells.length} cells` : "") : "";
  const img = $("#mapImg");
  const stage = $("#mapStage");
  stage.style.width = `${100 * S.zoom}%`;
  if (!m) { img.removeAttribute("src"); $("#dots").replaceChildren(); placePlayer(); return; }
  const src = "/maps/" + m.file.split("/").map(encodeURIComponent).join("/") + (m.v ? "?v=" + m.v : "");
  if (img.getAttribute("src") !== src) {
    img.onload = () => { S.lastPlayerKey = null; placePlayer(); }; // con la imagen cargada ya hay alto para recentrar
    img.src = src;
    img.alt = "Map of " + (f ? f.name : field);
  }

  // agrupar checks que caen en el mismo punto (ej. los 3 slots de una tienda)
  const groups = new Map();
  for (const c of checks()) {
    if (!c.pos || c.pos.field !== field) continue;
    const key = `${c.pos.k},${c.pos.j},${c.pos.fx.toFixed(2)},${c.pos.fy.toFixed(2)}`;
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(c);
  }
  const dots = [];
  for (const items of groups.values()) {
    const p = items[0].pos;
    const status = DOT_PRIORITY.find((st) => items.some((c) => c.status === st)) || "checked";
    const d = el("button", "dot " + status);
    d.type = "button";
    const [left, top] = toPct(m, p.k, p.j, p.fx, p.fy);
    d.style.left = left + "%";
    d.style.top = top + "%";
    d.dataset.ids = items.map((c) => c.id).join(" ");
    d.setAttribute("aria-label", `${p.cell}: ` + items.map((c) => `${c.name} (${STATUS_LABEL[c.status]})`).join(", "));
    if (items.length > 1) d.append(el("span", "n", String(items.length)));
    d.addEventListener("mouseenter", (e) => showTip(e, p, items));
    d.addEventListener("mousemove", moveTip);
    d.addEventListener("mouseleave", hideTip);
    d.addEventListener("focus", (e) => showTip(e, p, items));
    d.addEventListener("blur", hideTip);
    d.addEventListener("click", () => { scrollToRow(items[0].id); items.forEach((c) => flashRow(c.id)); });
    dots.push(d);
  }
  $("#dots").replaceChildren(...dots);
  placePlayer();
}

function toPct(m, k, j, fx, fy) {
  const x0 = m.x[k], x1 = m.x[k + 1], y0 = m.y[j], y1 = m.y[j + 1];
  if (x1 == null || y1 == null) return [0, 0];
  return [((x0 + fx * (x1 - x0)) / m.w) * 100, ((y0 + fy * (y1 - y0)) / m.h) * 100];
}

function placePlayer() {
  const p = $("#player");
  const m = S.maps.get(currentMapField());
  if (!S.pos || !m || S.pos.field !== currentMapField() || !S.server?.game?.inGame) { p.hidden = true; return; }
  const [left, top] = toPct(m, S.pos.vx, S.pos.vy, S.pos.fx ?? 0.5, S.pos.fy ?? 0.5);
  p.style.left = left + "%";
  p.style.top = top + "%";
  p.hidden = false;
  keepPlayerVisible(p);
}

// Si el jugador cambio de celda y quedo fuera de la parte visible del mapa, scrollea hasta el.
// Solo al cambiar de celda: si el usuario scrollea para mirar otra parte, no se lo pisa cada tick.
function keepPlayerVisible(p) {
  if (!following()) return;
  const key = `${S.pos.field},${S.pos.vx},${S.pos.vy}`;
  if (key === S.lastPlayerKey) return;
  const sc = $("#mapScroll");
  const r = p.getBoundingClientRect(), v = sc.getBoundingClientRect();
  if (!v.height || !$("#mapImg").naturalHeight) return; // imagen sin cargar: reintenta en onload
  S.lastPlayerKey = key;
  const margin = 60;
  const out = r.top < v.top + margin || r.bottom > v.bottom - margin || r.left < v.left + margin || r.right > v.right - margin;
  if (!out) return;
  const reduce = matchMedia("(prefers-reduced-motion: reduce)").matches;
  sc.scrollTo({
    top: sc.scrollTop + (r.top + r.height / 2) - (v.top + v.height / 2),
    left: sc.scrollLeft + (r.left + r.width / 2) - (v.left + v.width / 2),
    behavior: reduce ? "auto" : "smooth",
  });
}

// ---------------------------------------------------------------- posicion

function onPos() {
  const field = S.pos?.field;
  const changedField = field !== S.lastZoneField;
  if (changedField && field != null) {
    S.lastZoneField = field;
    render();
    // despues del render (que restaura el scroll viejo) y sin animacion: un state que llegue
    // en medio de un scroll suave lo cortaria
    if (following()) scrollToZone(field, false);
    return;
  }
  document.querySelectorAll(".check").forEach((li) => {
    const c = S.server?.checks?.find((x) => x.id === li.dataset.id);
    li.classList.toggle("incell", !!c && inCell({ pos: S.locs.get(c.id) }));
  });
  placePlayer();
}

function scrollToZone(field, smooth) {
  const z = document.querySelector(`.zone[data-field="${field}"]`);
  if (!z) return;
  S.lastZoneField = field;
  const list = $("#list");
  list.scrollTo({ top: z.offsetTop - list.offsetTop, behavior: smooth ? "smooth" : "auto" });
}
function scrollToRow(id) {
  const r = document.querySelector(`.check[data-id="${id}"]`);
  if (r) r.scrollIntoView({ block: "center", behavior: "smooth" });
}
function flashRow(id) {
  const r = document.querySelector(`.check[data-id="${id}"]`);
  if (!r) return;
  r.classList.remove("flash");
  void r.offsetWidth;
  r.classList.add("flash");
}
function highlight(id, flash) {
  document.querySelectorAll(".dot.hl").forEach((d) => d.classList.remove("hl"));
  if (!id) return;
  const d = [...document.querySelectorAll(".dot")].find((x) => x.dataset.ids.split(" ").includes(id));
  if (d) {
    d.classList.add("hl");
    if (flash) d.scrollIntoView({ block: "center", inline: "center", behavior: "smooth" });
  }
}

function showField(field, manual) {
  if (manual && S.pos && field !== S.pos.field) setFollow(false);
  if (manual && S.pos && field === S.pos.field) setFollow(true);
  S.viewField = field;
  renderTabs(checks());
  renderMap();
}

// ---------------------------------------------------------------- retake de capturas (mapas armados)

// celda (k, j) bajo el puntero, o null si cae en el encabezado o en una celda que el campo no tiene
function cellAt(e) {
  const field = currentMapField();
  const m = S.maps.get(field), f = S.fields.get(field);
  if (!m || !f) return null;
  const r = $("#mapImg").getBoundingClientRect();
  if (!r.width) return null;
  const px = ((e.clientX - r.left) / r.width) * m.w, py = ((e.clientY - r.top) / r.height) * m.h;
  const k = m.x.findIndex((x, i) => i + 1 < m.x.length && px >= x && px < m.x[i + 1]);
  const j = m.y.findIndex((y, i) => i + 1 < m.y.length && py >= y && py < m.y[i + 1]);
  if (k < 0 || j < 0 || !f.cells.some((c) => c.k === k && c.j === j)) return null;
  return { field, k, j, name: `${String.fromCharCode(65 + k)}-${j + 1}` };
}

function openCellMenu(e) {
  const m = S.maps.get(currentMapField());
  if (!S.server?.capture) return; // sin el capturador de desarrollo no hay que retomar
  if (!m || !(m.file.startsWith("captured/") || m.file.startsWith("generated/"))) return; // solo mapas armados
  const cell = cellAt(e);
  if (!cell) return;
  e.preventDefault();
  hideTip();
  const menu = $("#cellMenu");
  $("#retakeBtn").textContent = `Retake screenshot (${cell.name})`;
  menu.dataset.cell = JSON.stringify(cell);
  $("#cellMenuNote").hidden = true;
  menu.hidden = false;
  menu.style.left = Math.min(e.clientX, innerWidth - menu.offsetWidth - 8) + "px";
  menu.style.top = Math.min(e.clientY, innerHeight - menu.offsetHeight - 8) + "px";
  $("#retakeBtn").focus();
}
function closeCellMenu() { $("#cellMenu").hidden = true; }
function retakeAck(msg) {
  const note = $("#cellMenuNote");
  const name = `${String.fromCharCode(65 + msg.k)}-${msg.j + 1}`;
  note.textContent = msg.existed
    ? `${name}: will be captured again next time you walk through it.`
    : `${name}: no screenshot yet; it is taken when you walk through it.`;
  note.hidden = false;
  $("#cellMenu").hidden = false;
  clearTimeout(retakeAck.t);
  retakeAck.t = setTimeout(closeCellMenu, 3500);
}

// ---------------------------------------------------------------- tooltip

function showTip(e, p, items) {
  const t = $("#tip");
  const b = el("b", null, `${p.cell} - ${S.fields.get(p.field)?.name || ""}`);
  t.replaceChildren(b, ...items.map((c) => {
    const d = el("div");
    d.append(el("i", "d " + c.status), `${c.name} - ${STATUS_LABEL[c.status]}` + (c.item ? ` (${c.item})` : ""));
    return d;
  }));
  t.dataset.token = String(Math.random());
  t.hidden = false;
  moveTip(e);
  appendWhy(t, items, t.dataset.token);
}
// ---- explicacion de bloqueados (/api/why): regla con cada condicion evaluada + items minimos
function fetchWhy(id) {
  if (!S.why.has(id)) S.why.set(id, fetch("/api/why/" + encodeURIComponent(id)).then((r) => r.ok ? r.json() : null).catch(() => null));
  return S.why.get(id);
}
function ruleView(n) {
  if (n.op === "leaf") return el("span", n.ok ? "ok" : "no", (n.ok ? "✓ " : "✗ ") + n.text);
  const box = el("span");
  box.append(el("span", "op", n.op === "and" ? "all of:" : "one of:"));
  const ul = el("ul");
  for (const k of n.items) { const li = el("li"); li.append(ruleView(k)); ul.append(li); }
  box.append(ul);
  return box;
}
function whyView(w) {
  const box = el("div", "why");
  if (!w) { box.append("No logic data."); return box; }
  if (w.tree) { const ul = el("ul"), li = el("li"); li.append(ruleView(w.tree)); ul.append(li); box.append(ul); }
  if (w.unreachable) box.append(el("div", "need", "Not reachable even with every item: check your manual marks."));
  else if (w.needed?.length) {
    const d = el("div", "need");
    const names = w.needed.map((n) => n.count > 1 ? `${n.item} x${n.count}` : n.item);
    d.append("Missing items (minimum): ", el("b", null, names.slice(0, 10).join(", ")));
    if (names.length > 10) d.append(` and ${names.length - 10} more`);
    box.append(d);
  }
  return box;
}
async function appendWhy(t, list, token) {
  const blocked = list.filter((c) => c.status === "blocked");
  if (!blocked.length) return;
  const wait = el("div", "why", "Working out what is missing...");
  t.append(wait);
  const ws = await Promise.all(blocked.map((c) => fetchWhy(c.id)));
  if (t.dataset.token !== token) return; // el tooltip ya muestra otra cosa
  const seen = new Set();
  const views = [];
  ws.forEach((w, i) => {
    const key = JSON.stringify(w && [w.tree, w.needed]);
    if (seen.has(key)) return;
    seen.add(key);
    const v = whyView(w);
    if (blocked.length > 1) v.prepend(el("div", "op", blocked[i].name));
    views.push(v);
  });
  wait.replaceWith(...views);
  if (S.lastTipEvent) moveTip(S.lastTipEvent);
}
function showWhyTip(e, c) {
  const t = $("#tip");
  t.replaceChildren(el("b", null, `${c.name} - ${c.pos ? c.pos.cell : "?"}`));
  t.dataset.token = String(Math.random());
  t.hidden = false;
  moveTip(e);
  appendWhy(t, [c], t.dataset.token);
}

function moveTip(e) {
  S.lastTipEvent = { clientX: e.clientX, clientY: e.clientY, target: e.target };
  const t = $("#tip");
  const r = e.target.getBoundingClientRect();
  const x = e.clientX || r.right, y = e.clientY || r.bottom;
  t.style.left = Math.min(x + 14, innerWidth - t.offsetWidth - 8) + "px";
  t.style.top = Math.min(y + 14, innerHeight - t.offsetHeight - 8) + "px";
}
function hideTip() { const t = $("#tip"); t.hidden = true; t.dataset.token = ""; }

// ---------------------------------------------------------------- controles

function setFollow(v) {
  // apagar deja el mapa fijo en la zona que se esta mostrando
  if (!v && S.viewField == null) S.viewField = S.pos ? S.pos.field : currentMapField();
  S.follow = v;
  const b = $("#follow");
  b.classList.toggle("on", v);
  b.setAttribute("aria-pressed", String(v));
  if (v) S.viewField = null;
}

function wire() {
  $("#hideBlocked").addEventListener("change", (e) => { S.hideBlocked = e.target.checked; save("hideBlocked", S.hideBlocked); render(); });
  $("#hideCompleted").addEventListener("change", (e) => { S.hideCompleted = e.target.checked; save("hideCompleted", S.hideCompleted); render(); });
  $("#follow").addEventListener("click", () => { setFollow(!S.follow); S.lastPlayerKey = null; render(); if (S.follow && S.pos) scrollToZone(S.pos.field, false); });
  const stage = $("#mapStage");
  stage.addEventListener("contextmenu", openCellMenu);
  stage.addEventListener("click", (e) => { if (!e.target.closest(".dot")) openCellMenu(e); });
  $("#retakeBtn").addEventListener("click", () => {
    const c = JSON.parse($("#cellMenu").dataset.cell || "null");
    if (c) send({ t: "retake", field: c.field, k: c.k, j: c.j });
  });
  document.addEventListener("click", (e) => { if (!$("#cellMenu").contains(e.target) && !e.target.closest("#mapStage")) closeCellMenu(); });
  document.addEventListener("keydown", (e) => { if (e.key === "Escape") closeCellMenu(); });
  $("#mapScroll").addEventListener("scroll", closeCellMenu, { passive: true });
  $("#zoomIn").addEventListener("click", () => zoom(1.25));
  $("#zoomOut").addEventListener("click", () => zoom(1 / 1.25));
  const menu = $("#menu"), menuBtn = $("#menuBtn");
  menuBtn.addEventListener("click", () => { menu.hidden = !menu.hidden; menuBtn.setAttribute("aria-expanded", String(!menu.hidden)); });
  document.addEventListener("click", (e) => { if (!menu.hidden && !menu.contains(e.target) && e.target !== menuBtn) { menu.hidden = true; menuBtn.setAttribute("aria-expanded", "false"); } });
  $("#resetBtn").addEventListener("click", () => { $("#resetConfirm").hidden = false; });
  $("#resetNo").addEventListener("click", () => { $("#resetConfirm").hidden = true; });
  $("#resetYes").addEventListener("click", () => { send({ t: "reset" }); $("#resetConfirm").hidden = true; menu.hidden = true; });
  document.querySelectorAll(".mobile-tabs button").forEach((b) => b.addEventListener("click", () => {
    document.querySelectorAll(".mobile-tabs button").forEach((x) => x.classList.toggle("on", x === b));
    $("#layout").dataset.view = b.dataset.view;
  }));
}
function zoom(f) {
  S.zoom = Math.min(4, Math.max(1, S.zoom * f));
  save("zoom", S.zoom);
  $("#mapStage").style.width = `${100 * S.zoom}%`;
  S.lastPlayerKey = null;
  placePlayer();
}

boot();
