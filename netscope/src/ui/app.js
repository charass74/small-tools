"use strict";
const VERSION = "1.4.0";
const el = id => document.getElementById(id);
const webSites = {
  "web-ipify": ["https://api.ipify.org/?format=json", j => ({ip: j.ip})],
  "web-ipleak": ["https://ipv4.ipleak.net/json/", j => ({ip: j.ip, country: j.country_code, org: j.isp_name || j.as_number})],
  "web-ifconfig": ["https://ifconfig.co/json", j => ({ip: j.ip, country: j.country_iso, org: j.asn_org || j.asn})],
  "web-ipsb": ["https://api.ip.sb/jsonip", j => ({ip: j.ip})],
  "web-v6": ["https://api6.ipify.org/?format=json", j => ({ip: j.ip})]
};
const notes = {
  platform: "HTTP 状态来自本机 HTTPS 探测。浏览器收到跨站响应时无法读取状态码。登录、播放和账号限制需在平台内实测。",
  ip: "浏览器 HTTPS 使用当前浏览器的网络配置。应用 HTTPS 使用本机应用可用的代理配置。两条路径可能不同。",
  dns: "bash.ws 按本轮专用域名记录查询来源。Akamai 用系统 A 记录独立抽样。展开右侧“设置预期 DNS 范围”可以比对结果。",
  tcp: "向三个站点的 443 端口实际建立 TCP 连接，再验证 TLS 证书。耗时为成功的 TCP 建连时间。",
  udp: "通过系统 UDP 套接字发送 STUN 请求并校验回包，显示服务端观察到的映射地址。超时仅适用于本次目标和端口。耗时从最近一次发送计起。"
};
const labels = {idle:"待检测",working:"检测中",ok:"已验证",partial:"部分通过",fail:"未通过",unknown:"未确认",skipped:"已停止"};
const messages = {
  empty: ["未取得 DNS 样本", "本轮没有可验证的解析器出口，可以重新检测并查看两个检查站的明细。"],
  observed: ["已观察到解析器", "填写预期递归出口范围后，可以标出范围外的 DNS 样本。"],
  inside: ["已测样本符合预期", "本轮取得的解析器出口都在你填写的范围内。"],
  outside: ["发现预期范围外的解析器", "若允许范围完整，这提示 DNS 可能经过了预期以外的服务。请结合对应的浏览器或系统路径核对。"]
};
const browserPlatforms = {"browser-x":"https://x.com/","browser-tiktok":"https://www.tiktok.com/"};
const state = {token:"", client:"", sites:[], scan:null, tab:"ip", profileIp:null, online:false, closed:false, busy:false, nextPoll:null, policyTouched:false};
Object.assign(state, {cities:{}, cityTests:null, cityBusy:{local:false,remote:false}, cityError:""});
const launched = new Set();
const pendingSamples = new Map();
const dnsSent = new Set();
const controllers = new Set();
let failures = 0;
function unique(items){return [...new Set(items)];}
function node(tag, text, css){
  const element = document.createElement(tag);
  if (text !== undefined) element.textContent = text;
  if (css) element.className = css;
  return element;
}
function say(message, sticky){UI.toast(message, sticky);}
async function api(action, body = {}){
  if (!state.token) throw new Error("请从应用重新打开面板。");
  const control = new AbortController();
  const timer = setTimeout(() => control.abort(), 4500);
  try {
    const response = await fetch("/api/" + action,{method:"POST",headers:{"Content-Type":"application/json","X-NetScope":state.token},
      body:JSON.stringify({...body,client:state.client}),cache:"no-store",credentials:"omit",signal:control.signal});
    if (response.status === 403) throw new Error("面板凭据已失效，请从应用重新打开。");
    let data;
    try {data = await response.json();}
    catch (_) {throw new Error(response.ok ? "本机服务返回了无法识别的数据。" : "本机服务没有完成请求（HTTP " + response.status + "）。");}
    if (!response.ok) throw new Error(data.error || "本机服务没有完成请求。");
    if (data.cities) state.cities = data.cities;
    if (data.latency && (!state.cityTests || data.latency.version >= state.cityTests.version)) state.cityTests = data.latency;
    return data;
  } finally {clearTimeout(timer);}
}
function setOnline(on){
  state.online = on;
  UI.online(on);
  el("live-dot").classList.toggle("active",on);
  el("service").textContent = on ? "本机服务在线" : (state.closed ? "本机服务已退出" : "本机服务未连接");
}
function stopRequests(){
  for (const controller of controllers) controller.abort();
  controllers.clear();
}
function activeRound(id,round){
  return !state.closed && state.scan?.id === id && !state.scan.ended && (state.scan.ip_round || 0) === round;
}
function sampleTag(id,round,key){return id+"/"+round+"/"+key;}
async function sendSample(tag){
  const sample=pendingSamples.get(tag);
  if (!sample || sample.sending) return;
  sample.sending=true;
  try {
    const response=await api("browser",sample.body);
    if (pendingSamples.get(tag)===sample) pendingSamples.delete(tag);
    accept(response.scan);
  } catch (_) {
    // Keep an observed address until the local service acknowledges it.
  } finally {sample.sending=false;}
}
async function readSite(key,timeout){
  const isPlatform=key in browserPlatforms;
  const [url,parse]=isPlatform ? [browserPlatforms[key],null] : webSites[key];
  const controller=new AbortController();
  controllers.add(controller);
  let expired=false;
  const timer=setTimeout(()=>{expired=true;controller.abort();},timeout);
  try {
    const response=await fetch(url,{mode:isPlatform?"no-cors":"cors",redirect:"follow",credentials:"omit",cache:"no-store",
      referrerPolicy:"no-referrer",signal:controller.signal});
    if (isPlatform) return {reach:"response"};
    if (!response.ok) return {error:"http",http:response.status};
    const raw=await response.json();
    if (!raw || typeof raw!=="object") return {error:"format"};
    const data=parse(raw);
    return data && typeof data.ip === "string" && data.ip.trim() ? data : {error:"format"};
  } catch (err) {
    if (isPlatform) return {reach:expired?"timeout":"unknown"};
    return {error:expired?"timeout":err instanceof SyntaxError?"format":"cors"};
  } finally {clearTimeout(timer);controllers.delete(controller);}
}
async function webRead(key,id,round){
  let output=await readSite(key,6500);
  if (!activeRound(id,round)) return;
  const canRetry=key==="web-ipify" || key==="web-ipsb";
  const transient=output.error==="cors" || output.error==="timeout" || [408,500,502,503,504].includes(output.http);
  if (canRetry && transient){
    await new Promise(resolve=>setTimeout(resolve,650));
    if (!activeRound(id,round)) return;
    output=await readSite(key,10000);
    output.attempts=2;
  }
  if (!activeRound(id,round)) return;
  const tag=sampleTag(id,round,key);
  pendingSamples.set(tag,{body:{...output,id,key,ip_round:round},sending:false});
  await sendSample(tag);
}
async function fireDns(ticket, id){
  const key = id + ticket;
  if (dnsSent.has(key)) return;
  dnsSent.add(key);
  const controller = new AbortController();
  controllers.add(controller);
  const timer = setTimeout(() => controller.abort(),2600);
  try {
    await Promise.allSettled([1,2,3,4].map(index => fetch("https://" + index + "." + ticket + ".bash.ws/",{
      mode:"no-cors",credentials:"omit",cache:"no-store",redirect:"follow",referrerPolicy:"no-referrer",signal:controller.signal
    })));
    if (state.scan?.id === id && !state.scan.ended && !state.closed) await api("dns-fired",{id,ticket});
  } catch (_) {dnsSent.delete(key);}
  finally {clearTimeout(timer);controllers.delete(controller);}
}
function accept(scan){
  if (!scan || state.closed) return;
  const prior = state.scan;
  if (prior && (scan.started < prior.started || (scan.id === prior.id && scan.version < prior.version))) return;
  if (prior?.id !== scan.id) {
    stopRequests();launched.clear();pendingSamples.clear();dnsSent.clear();state.profileIp = null;
    if (!state.policyTouched && scan.ranges.length) el("policy").value = scan.ranges.join("\n");
  }
  if (prior?.id === scan.id && (prior.ip_round || 0) !== (scan.ip_round || 0)) {
    stopRequests();launched.clear();pendingSamples.clear();
  }
  state.scan = scan;
  render();
  if (scan.ended) {stopRequests();pendingSamples.clear();return;}
  if (!scan.ownsBrowser) return;
  const round=scan.ip_round || 0;
  for (const key of [...Object.keys(webSites),...Object.keys(browserPlatforms)]) {
    const tag=sampleTag(scan.id,round,key);
    if (scan.rows[key]?.status !== "working") {pendingSamples.delete(tag);continue;}
    if (pendingSamples.has(tag)) {sendSample(tag);continue;}
    if (!launched.has(tag)) {launched.add(tag);webRead(key,scan.id,round);}
  }
  if (scan.ticket) fireDns(scan.ticket,scan.id);
}
function pathText(rows){
  const groupIps = (keys, version) => unique(keys.flatMap(k => (rows[k]?.addresses || []).filter(ip => (ip.includes(":") ? 6 : 4) === version)));
  const lines = [];
  for (const version of [4,6]) {
    const browsers = groupIps(Object.keys(webSites), version);
    const apps = groupIps(["app-cf","app-cn","app-ipify"], version);
    const udp = groupIps(["udp-cf","udp-twilio"], version);
    if (browsers.length > 1) lines.push("浏览器的不同站点看到了多个 IPv" + version + " 出口。");
    if (browsers.length && apps.some(ip => !browsers.includes(ip))) lines.push("应用 HTTPS 与浏览器的 IPv" + version + " 样本有差异。");
    if (browsers.length && udp.length) {
      const extra = udp.filter(ip => !browsers.includes(ip));
      if (extra.length) lines.push("UDP 出现了网页未观察到的 IPv" + version + " 出口 " + extra.join("、") + "。");
      else lines.push("UDP 的 IPv" + version + " 出口也出现在浏览器样本中。");
    }
  }
  return lines.join(" ") || "还没有足够的同地址族样本可供对照。请在出口 IP 和 UDP 页查看各站结果。";
}
const seenStatus = new Map();
function drawRows(){
  const selected = state.sites.filter(s => s[1] === state.tab);
  const box = el("rows");
  box.replaceChildren();
  for (const [key,,name,path,link] of selected) {
    const row = state.scan?.rows[key] || {status:"idle",value:"等待检测"};
    const item = node("div",undefined,"row");
    const was = seenStatus.get(key);
    if (was === "working" && row.status !== "working") item.classList.add("fresh");
    const source = node("div");
    const anchor = node("a",name);
    anchor.href = link;anchor.rel = "noopener noreferrer";anchor.target = "_blank";
    anchor.append(node("span"," ↗","ext"));source.append(anchor,node("small",path));
    const evidence = node("div",undefined,"row-data");
    evidence.append(node("div",row.value,"value" + (row.addresses?.includes(row.value) ? " mono" : "")));
    if (row.records) for (const [ip,meta] of Object.entries(row.records)) {
      const entry = node("div",ip,"addr");
      if (meta) entry.append(node("small",meta));
      evidence.append(entry);
    }
    const detail = [row.detail,Number.isFinite(row.ms) ? row.ms + " ms" : ""].filter(Boolean).join(" · ");
    if (detail) evidence.append(node("small",detail));
    item.append(source,evidence,node("span",labels[row.status] || "未确认","tag " + row.status));
    box.append(item);
  }
  for (const [key] of state.sites) seenStatus.set(key, state.scan?.rows[key]?.status || "idle");
  el("tab-note").textContent = notes[state.tab];
  el("table-panel").setAttribute("aria-labelledby","tab-" + state.tab);
  document.querySelectorAll("[data-tab]").forEach(b => {
    const active = b.dataset.tab === state.tab;
    b.setAttribute("aria-selected",String(active));b.tabIndex = active ? 0 : -1;
  });
  UI.tabs();
}
function drawExit(scan){
  const exit=scan.exits?.[0];
  const ipRows=state.sites.filter(s=>s[1]==="ip").map(s=>scan.rows[s[0]]);
  const stillChecking=ipRows.some(r=>r?.status==="working");
  const browserSeen=exit?.keys.some(k=>k in webSites);
  const nativeSeen=exit?.keys.some(k=>k.startsWith("app-"));
  const ipBox=el("metric-ip");
  ipBox.classList.toggle("long",Boolean(exit?.ip?.includes(":")));
  ipBox.classList.toggle("empty",!exit);
  UI.decode(ipBox,exit?.ip || "—");
  if (browserSeen){
    const votes=exit.keys.filter(k=>k in webSites).length;
    el("sub-ip").textContent="浏览器 HTTPS · "+votes+" 个站点观察到此地址";
  } else if (exit) {
    const origin=nativeSeen ? "本机 HTTPS" : "系统 UDP / STUN";
    const browserPending=Object.keys(webSites).some(k=>scan.rows[k]?.status==="working");
    el("sub-ip").textContent=origin+(browserPending?" · 浏览器仍在查询":" · 浏览器出口未确认");
  } else {
    const udpPending=state.sites.some(s=>s[1]==="udp" && scan.rows[s[0]]?.status==="working");
    el("sub-ip").textContent=stillChecking?"正在向多个站点查询":udpPending?"HTTPS 暂无地址，正在等待 UDP 回包":"本轮各路径均未取得公网 IP";
  }
  const button=el("retry-ip");
  const failed=ipRows.some(r=>r && ["unknown","fail"].includes(r.status));
  button.hidden=!(scan.ended && !scan.cancelled && scan.ownsBrowser && !browserSeen && failed);
  button.disabled=!state.online || state.busy;
}
function render(){
  const scan = state.scan;
  const running = Boolean(scan && !scan.ended);
  const profiling = Object.values(scan?.profiles || {}).some(item => item.status === "working");
  const total = state.sites.length || 20;
  const done = scan ? Object.values(scan.rows).filter(r => r.status !== "working").length : 0;
  el("progress").max = total;el("progress").value = done;UI.count(el("count"), done + " / " + total);
  el("site-count").textContent = total + " 项";
  el("start").disabled = !state.online || running || state.busy;
  el("start-label").textContent = running ? "正在检测" : scan ? "重新检测" : "开始检测";
  el("cancel").hidden = (!running && !profiling) || !state.online;
  el("apply").disabled = !state.online;
  const hasReport = Boolean(scan || Object.keys(state.cityTests?.local || {}).length);
  el("copy").disabled = !hasReport;el("save").disabled = !hasReport;
  el("quit").disabled = !state.online;
  const endedTime = scan?.ended ? new Date(scan.ended * 1000).toLocaleTimeString("zh-CN",{hour:"2-digit",minute:"2-digit"}) : "";
  const runStatus = running ? (scan.ip_round ? "正在重试 IP" : "正在检测") : profiling ? "正在分析 IP" : scan ? (scan.cancelled ? "已停止" : "已完成") + " · " + endedTime : "等待开始";
  el("stage").textContent = !state.online ? "本机服务未连接" : runStatus + (scan ? " · " + scan.browser + (running && !scan.ownsBrowser ? "（其他标签页）" : "") : "");
  el("scope-state").textContent = !state.online ? "未连接" : running ? (scan.ip_round ? "重试 IP" : "检测中") : profiling ? "分析出口" : scan ? (scan.cancelled ? "已停止" : "已完成") : "待开始";
  const warned = Boolean(scan?.ended) && Object.values(scan.rows).some(r => r.status === "fail");
  UI.phase(!state.online ? "offline" : running || profiling ? "running" : !scan ? "idle" : warned ? "warn" : "done");
  UI.dial(state.sites, scan?.rows, {running, complete:Boolean(scan?.ended && !scan.cancelled), labels});
  UI.dots(state.sites, scan?.rows, labels);
  drawRows();
  drawProfile();drawPlatforms();drawLatency();
  if (!scan) {
    for (const [id,text] of [["metric-dns","—"],["metric-tcp","—"],["metric-udp","—"]]) UI.count(el(id),text);
    return;
  }
  drawExit(scan);
  UI.count(el("metric-dns"), scan.dns.addresses.length || running ? scan.dns.addresses.length + " 个" : "—");
  el("sub-dns").textContent = scan.dns.state === "outside" ? "存在预期范围外样本" : scan.dns.state === "inside" ? "已测样本在范围内" :
    scan.dns.addresses.length ? "独立递归出口地址" : running ? "正在等待解析器回报" : "未取得可验证的 DNS 样本";
  const tcp = state.sites.filter(s => s[1] === "tcp").map(s => scan.rows[s[0]]);
  const udp = state.sites.filter(s => s[1] === "udp").map(s => scan.rows[s[0]]);
  const tcpTried = tcp.some(r => ["connect","tls_ok","tls_failed"].includes(r.phase));
  const udpTried = udp.some(r => ["reply","binding"].includes(r.phase));
  UI.count(el("metric-tcp"), tcpTried ? tcp.filter(r => ["tls_ok","tls_failed"].includes(r.phase)).length + " / " + tcp.length : "—");
  el("sub-tcp").textContent = tcpTried ? tcp.filter(r => r.phase === "tls_ok").length + " 站完成 TLS 校验" : running ? "正在检查端口和证书" : "未取得可用的 TCP 样本";
  UI.count(el("metric-udp"), udpTried ? udp.filter(r => r.status === "ok").length + " / " + udp.length : "—");
  el("sub-udp").textContent = udpTried ? "已取得有效 STUN 回包的站点" : running ? "正在等待 STUN 回包" : "未取得可用的 UDP 样本";
  const text = scan.dns.state === "empty" && running ? ["正在采样","正在等待权威 DNS 检查站回报本轮记录。"] : messages[scan.dns.state];
  el("dns-state").textContent = text[0];el("dns-state").classList.toggle("warn",scan.dns.state === "outside");
  const sampled = state.sites.filter(s => s[1] === "dns" && scan.rows[s[0]].addresses.length).length;
  const coverage = scan.dns.addresses.length ? " 已取得 " + sampled + "/3 项 DNS 观测。" : "";
  const extra = scan.dns.outside.length ? " 范围外样本：" + scan.dns.outside.join("、") + "。" : "";
  el("dns-note").textContent = text[1] + extra + coverage;
  el("path-note").textContent = pathText(scan.rows);
}
function schedule(delay){clearTimeout(state.nextPoll);if (!state.closed) state.nextPoll = setTimeout(poll,delay);}
async function poll(){
  if (state.closed) return;
  try {
    const data = await api("state");
    if (state.closed) return;
    state.sites = data.sites;setOnline(true);
    if (failures) say("");
    failures = 0;
    if (data.scan) accept(data.scan); else render();
  } catch (err) {
    if (state.closed) return;
    failures++;
    if (failures >= 2 || !state.sites.length) {setOnline(false);render();say("无法连接本机服务。可重新打开 NetScope。",true);}
  } finally {
    const active = latencyActive("local") || latencyActive("remote") ||
      (state.scan && (!state.scan.ended || Object.values(state.scan.profiles || {}).some(p => p.status === "working")));
    schedule(failures ? 4000 : active ? 800 : 18000);
  }
}
function buildReport(){
  const scan = state.scan;
  const cities = {city_targets:state.cities,city_latency:state.cityTests};
  if (!scan) {
    const starts = Object.values(state.cityTests.local).map(run => run.started);
    return {app:"NetScope " + VERSION,started:new Date(Math.min(...starts)*1000).toISOString(),...cities};
  }
  return {app:"NetScope " + VERSION,...cities,browser:scan.browser,started:new Date(scan.started * 1000).toISOString(),
    ended:scan.ended ? new Date(scan.ended * 1000).toISOString() : null,status:scan.cancelled ? "stopped" : !scan.ended ? "running" : Object.values(scan.profiles || {}).some(p=>p.status==="working") ? "profiling" : "finished",
    expected_dns:scan.ranges,dns:scan.dns,path_comparison:pathText(scan.rows),
    ip_round:scan.ip_round || 0,observed_exits:scan.exits || [],ip_profiles:scan.profiles || {},
    platform_advice:Object.fromEntries(["x","tiktok"].map(id=>[id,platformAdvice(scan.rows["site-"+id],scan.rows["browser-"+id])])),
    checks:state.sites.map(([id,category,site,path,url]) => ({id,category,site,path,url,...scan.rows[id]}))};
}
function plainReport(report){
  if (!report.checks) return ["NetScope · 城市延迟", ...latencyReportLines(report)].join("\n");
  const lines = ["NetScope 网络体检 · " + new Date(report.started).toLocaleString("zh-CN") + " · " + report.browser,"状态：" + ({running:"进行中",profiling:"正在分析 IP",stopped:"已停止",finished:"已完成"}[report.status]),
    "DNS：" + el("dns-state").textContent,"预期 DNS：" + (report.expected_dns.join("、") || "未设置"),report.path_comparison];
  for (const check of report.checks) lines.push(check.site + "（" + check.path + "）· " + check.value +
    (check.category === "dns" && check.addresses.length ? " " + check.addresses.join("、") : "") +
    (check.detail ? " · " + check.detail : "") + (Number.isFinite(check.ms) ? " · " + check.ms + " ms" : ""));
  for (const profile of Object.values(report.ip_profiles)) {
    if (profile.status !== "done") {lines.push(profile.ip+" · 评分资料未就绪");continue;}
    lines.push(profile.ip+" · 参考分 "+gradeText(profile.score)+" / 100 · "+profile.network.label);
    for (const key of ["IPQuery","IPWhois"]) {
      const s=profile.sources[key];
      lines.push([key,place(s),s.asn ? "AS"+s.asn : "",s.org,s.error].filter(Boolean).join(" · "));
    }
    for (const part of profile.score.parts) lines.push(part.label+" · "+part.detail);
    lines.push(...profile.advice);
  }
  lines.push("X · "+report.platform_advice.x,"TikTok · "+report.platform_advice.tiktok);
  lines.push(...latencyReportLines(report));
  return lines.join("\n");
}
async function lookupSelected(){
  const ip=el("profile-ip").value;
  if (!ip || !state.scan) return;
  state.profileIp=ip;drawProfile();drawPlatforms();drawLatency();
  if (["working","done"].includes(state.scan.profiles?.[ip]?.status)) return;
  try {accept((await api("profile",{id:state.scan.id,ip})).scan);schedule(400);}
  catch (err) {say(err.message);}
}
el("profile-ip").addEventListener("change",lookupSelected);
el("load-profile").addEventListener("click",lookupSelected);
el("latency-family").addEventListener("change", drawLatency);
el("latency-ip").addEventListener("change", () => {state.profileIp=el("latency-ip").value;render();});
for (const mode of ["local","remote"]) {
  el("latency-"+mode).addEventListener("click", () => cityAction(mode, false));
  el("stop-"+mode).addEventListener("click", () => cityAction(mode, true));
}
el("start").addEventListener("click",async () => {
  state.busy = true;render();say("");el("policy-msg").textContent = "";
  try {
    const ua = navigator.userAgent || "";
    const browser = /Edg\//.test(ua) ? "Edge" : /Firefox\/|FxiOS\//.test(ua) ? "Firefox" : /Chrome\/|CriOS\//.test(ua) ? "Chrome" : /Safari\//.test(ua) ? "Safari" : "浏览器";
    const response = await api("start",{policy:el("policy").value,browser});
    accept(response.scan);schedule(350);
  } catch (err) {say(err.message);el("policy-box").open = true;}
  finally {state.busy = false;render();}
});
el("retry-ip").addEventListener("click",async () => {
  if (!state.scan) return;
  state.busy=true;render();say("");
  try {accept((await api("retry-ip",{id:state.scan.id})).scan);schedule(350);}
  catch (err) {say(err.message);}
  finally {state.busy=false;render();}
});
el("cancel").addEventListener("click",async () => {
  try {accept((await api("cancel",{id:state.scan.id})).scan);}
  catch (err) {say(err.message);}
});
el("policy").addEventListener("input",() => {state.policyTouched = true;el("policy-msg").textContent = "";});
el("apply").addEventListener("click",async () => {
  try {
    const response = await api("policy",{id:state.scan?.id,policy:el("policy").value});
    if (response.scan) accept(response.scan);
    el("policy-msg").textContent = state.scan ? "已重新比对本轮样本" : "开始检测时将使用此范围";
  } catch (err) {el("policy-msg").textContent = err.message;}
});
el("save").addEventListener("click",() => {
  const report = buildReport();
  const url = URL.createObjectURL(new Blob([JSON.stringify(report,null,2)],{type:"application/json"}));
  const link = node("a");link.href = url;link.download = "NetScope-" + report.started.replace(/:/g,"-").split(".")[0] + ".json";
  document.body.append(link);link.click();link.remove();setTimeout(() => URL.revokeObjectURL(url),1500);
});
el("copy").addEventListener("click",async () => {
  try {await navigator.clipboard.writeText(plainReport(buildReport()));say("本轮摘要已复制。");}
  catch (_) {say("浏览器未授权剪贴板，可使用“导出 JSON”。");}
});
el("quit").addEventListener("click",async () => {
  try {await api("quit");state.closed = true;stopRequests();clearTimeout(state.nextPoll);setOnline(false);render();say("本机服务已退出，可以关闭此标签页。",true);}
  catch (err) {say(err.message);}
});
const tabs = Array.from(document.querySelectorAll("[data-tab]"));
function activateTab(button){state.tab = button.dataset.tab;drawRows();}
tabs.forEach((button,index) => {
  button.addEventListener("click",() => activateTab(button));
  button.addEventListener("keydown",event => {
    const next = {ArrowRight:(index+1)%tabs.length,ArrowLeft:(index+tabs.length-1)%tabs.length,Home:0,End:tabs.length-1}[event.key];
    if (next === undefined) return;
    event.preventDefault();tabs[next].focus();activateTab(tabs[next]);
  });
});
function init(){
  const fragment = location.hash.slice(1);
  state.client = Array.from(crypto.getRandomValues(new Uint8Array(12)), n => n.toString(16).padStart(2,"0")).join("");
  try {
    state.token = fragment || sessionStorage.getItem("netscope") || "";
    state.client = sessionStorage.getItem("netscope-client") || state.client;
    sessionStorage.setItem("netscope-client",state.client);
    if (fragment) {sessionStorage.setItem("netscope",fragment);history.replaceState(null,"","/");}
  } catch (_) {state.token = fragment;}
  if (state.token) poll();
  else {setOnline(false);render();say("请双击 NetScope 应用启动，使用它打开的面板。",true);}
}
init();
