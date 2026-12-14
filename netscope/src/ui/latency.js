"use strict";

function selectedLatencyIp(){
  const exits = state.scan?.exits || [];
  return exits.find(exit => exit.ip === state.profileIp)?.ip || exits[0]?.ip || "";
}

function latencyActive(mode){
  return Object.values(state.cityTests?.[mode] || {}).some(run => run.status === "working");
}

function latencyValue(data){
  if (!data) return "—";
  if (data.status === "working") return "测量中";
  if (data.status === "stopped") return "已停止";
  if (!Number.isFinite(data.median_ms)) return data.status === "done" ? "无回包" : "未测得";
  const value = data.median_ms;
  const places = value < 1 ? 3 : 1;
  const scale = 10 ** places;
  const number = data.upper_bound ? Math.ceil(value * scale) / scale : Number(value.toFixed(places));
  if (value > 0 && number === 0) return "<0.001 ms";
  return (data.upper_bound ? "<" : "") + number + " ms";
}

function latencyCount(data){
  return data && Number.isInteger(data.attempts) ? data.received + "/" + data.attempts + " 成功" : "";
}

const CITY_CODES = {shanghai:"SHA", tokyo:"TYO", washington:"WAS", "san-francisco":"SFO", london:"LON"};
const grownBars = new Set();
function latencyTier(ms){
  return ms <= 80 ? "t-good" : ms <= 180 ? "t-mid" : "t-high";
}
function latencyBar(data, key){
  const bar = node("span", undefined, "lat-bar");
  const fill = node("i");
  bar.append(fill);
  if (Number.isFinite(data?.median_ms)) {
    // A square-root scale keeps 5 ms and 230 ms both readable on one track.
    const width = Math.max(4, Math.min(100, Math.sqrt(data.median_ms / 300) * 100));
    bar.classList.add(latencyTier(data.median_ms));
    try { fill.style.setProperty("--w", width.toFixed(1) + "%"); } catch (_) { /* rendering only */ }
    if (key && !grownBars.has(key)) {grownBars.add(key);bar.classList.add("grow");}
  }
  return bar;
}

function latencyCell(data, extra, proto, key){
  const cell = node("td");
  if (data?.status === "working") cell.classList.add("working");
  const headline = data?.status === "done" && !data.received && proto === "tcp" ? "未建连" : latencyValue(data);
  const measured = Number.isFinite(data?.median_ms);
  const main = node("strong", headline, measured ? "latency-value measured " + latencyTier(data.median_ms) : "latency-value");
  cell.append(main);
  if (measured || data?.status === "working") cell.append(latencyBar(data, measured ? key : ""));
  if (data?.attempts) {
    const loss = proto === "icmp" ? " · 丢包 " + Math.round((1 - data.received / data.attempts) * 100) + "%" : "";
    cell.append(node("small", latencyCount(data) + loss));
  }
  if (data?.note) cell.append(node("small", data.note));
  if (data?.tls) {
    const tls = data.tls;
    const value = tls.received ? latencyValue(tls) : (tls.note || "未完成");
    cell.append(node("small", "TLS 握手 " + value + " · " + latencyCount(tls)));
  }
  if (extra) cell.append(node("small", extra));
  return cell;
}

function drawLatency(){
  const scan = state.scan;
  const tests = state.cityTests;
  const ip = selectedLatencyIp();
  const family = el("latency-family").value || "4";
  const local = tests?.local?.[family];
  const remote = tests?.scan_id === scan?.id ? tests?.remote?.[ip] : null;
  const exits = scan?.exits || [];
  const select = el("latency-ip");
  const optionsKey = exits.map(x => x.ip).join("|");
  if (select.dataset.addresses !== optionsKey) {
    select.dataset.addresses = optionsKey;
    select.replaceChildren();
    if (!exits.length) select.append(node("option", "先检测出口 IP"));
    for (const exit of exits) {
      const option = node("option", exit.ip);
      option.value = exit.ip;select.append(option);
    }
  }
  if (ip) for (const option of select.options) option.selected = option.value === ip;
  const runningLocal = latencyActive("local");
  const runningRemote = latencyActive("remote");
  el("latency-family").disabled = !state.online || runningLocal || state.cityBusy.local;
  select.disabled = !state.online || !exits.length || state.cityBusy.remote;
  for (const [mode, active, hasResult] of [["local", runningLocal, local], ["remote", runningRemote, remote]]) {
    const start = el("latency-" + mode);
    start.disabled = !state.online || active || state.cityBusy[mode] || (mode === "remote" && !ip);
    start.textContent = mode === "local" ? (active ? "本机测量中" : hasResult ? "重测本机延迟" : "测本机延迟") :
      (active ? "探针回测中" : hasResult ? "重新回测此 IP" : "回测所选 IP");
    const stop = el("stop-" + mode);
    stop.hidden = !active;
    stop.disabled = !state.online || state.cityBusy[mode];
  }
  const body = el("latency-rows");
  const rows = [];
  for (const [key, city] of Object.entries(state.cities || {})) {
    const endpoint = local?.rows?.[key];
    const probe = remote?.rows?.[key];
    const tr = node("tr");
    const heading = node("th");
    const title = node("div", undefined, "city");
    title.append(node("strong", city.name));
    if (CITY_CODES[key]) title.append(node("span", CITY_CODES[key], "code"));
    heading.scope = "row";heading.append(title, sourceLink(city.site, city.source));
    const peer = node("small", endpoint?.address || city.host, "city-address");
    if (endpoint?.resolver) peer.title = endpoint.resolver;
    heading.append(peer);
    const run = "local/" + family + "/" + (local?.started || "") + "/" + key;
    const back = "remote/" + ip + "/" + (remote?.started || "") + "/" + key;
    tr.append(heading, latencyCell(endpoint?.icmp, "", "icmp", run + "/icmp"), latencyCell(endpoint?.tcp, "", "tcp", run + "/tcp"),
      latencyCell(probe?.icmp, probe?.probe, "icmp", back));
    rows.push(tr);
  }
  body.replaceChildren(...rows);
  const runs = [local, remote].filter(Boolean);
  const finished = runs.filter(run => run.ended);
  const status = el("latency-state");
  status.textContent = runningLocal || runningRemote ? "测量中" : runs.length ? "本轮结果" : "待测量";
  status.className = "tag " + (runningLocal || runningRemote ? "working" : runs.length ? "ok" : "neutral");
  const times = finished.map(run => (run === local ? "本机" : "回测") + " " +
    new Date(run.ended * 1000).toLocaleTimeString("zh-CN", {hour12:false}));
  el("latency-note").textContent = [state.cityError || "", ...times,
    "两组测点和发包方向各自独立。回测需要出口响应 ICMP。"].filter(Boolean).join(" · ");
}

async function cityAction(mode, stop){
  if (state.cityBusy[mode]) return;
  // Reverse measurements publish the selected exit IP, so they always ask first.
  if (mode === "remote" && !stop && !(await UI.confirm(selectedLatencyIp()))) return;
  if (state.cityBusy[mode]) return;
  state.cityBusy[mode] = true;state.cityError = "";drawLatency();
  try {
    const args = mode === "local" ? {family:Number(el("latency-family").value || 4)} :
      {id:state.scan?.id, ip:selectedLatencyIp()};
    await api(stop ? "stop-city-ping" : "city-ping", {mode, ...args});
    schedule(350);
  } catch (error) {
    state.cityError = error.message;
  } finally {
    state.cityBusy[mode] = false;render();
  }
}

function latencyReportLines(report){
  const lines = [];
  for (const mode of ["local", "remote"]) {
    for (const run of Object.values(report.city_latency?.[mode] || {})) {
      const direction = mode === "local" ? "本机 IPv" + run.target + " → 城市" : "城市探针 → " + run.target;
      lines.push(direction + " · " + new Date(run.started * 1000).toLocaleString("zh-CN"));
      for (const [key, row] of Object.entries(run.rows)) {
        const fields = [report.city_targets[key]?.name || key, row.address || row.probe];
        for (const proto of ["icmp", "tcp"]) {
          if (!row[proto]) continue;
          const value = proto === "tcp" && row.tcp.status === "done" && !row.tcp.received ? "未建连" : latencyValue(row[proto]);
          fields.push([proto.toUpperCase(), value, latencyCount(row[proto]), row[proto].note].filter(Boolean).join(" "));
          const tls = row[proto].tls;
          if (tls) fields.push("TLS 握手 " + (tls.received ? latencyValue(tls) : tls.note || "未完成") + " " + latencyCount(tls));
        }
        lines.push(fields.filter(Boolean).join(" · "));
      }
    }
  }
  return lines;
}
