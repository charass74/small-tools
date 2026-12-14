"use strict";
function whenObserved(ts){
  return ts ? new Date(ts*1000).toLocaleString("zh-CN",{hour12:false}) : "";
}
function countryName(item){
  if (item.code) {
    try { return new Intl.DisplayNames(["zh-CN"],{type:"region"}).of(item.code) || item.country || item.code; }
    catch (_) { return item.country || item.code; }
  }
  return item.country || "";
}
function place(item){
  return unique([countryName(item),item.region,item.city].filter(Boolean)).join(" · ");
}
function sourceLink(title,url){
  const anchor = node("a",title);
  anchor.href=url;anchor.target="_blank";anchor.rel="noopener noreferrer";
  return anchor;
}
function gradeText(score){
  if (score.value !== null) return String(score.value);
  return score.known ? score.low + "–" + score.high : "—";
}
function setStyle(target, name, value){
  try { if (target && target.style) target.style[name] = value; } catch (_) { /* rendering only */ }
}
// The dial fills to the confirmed points; a faint arc shows the range still unverified.
function drawGauge(score){
  const box = el("score-box");
  const low = score ? (score.value !== null ? score.value : score.known ? score.low : 0) : 0;
  const high = score ? (score.value !== null ? score.value : score.known ? score.high : 0) : 0;
  setStyle(el("gauge-arc"), "strokeDashoffset", String(100 - low));
  setStyle(el("gauge-range"), "strokeDasharray", Math.max(0, high - low) + " 100");
  setStyle(el("gauge-range"), "strokeDashoffset", String(-low));
  if (box && box.classList) {
    box.classList.toggle("mid", Boolean(score) && low >= 50 && low < 80);
    box.classList.toggle("low", Boolean(score) && score.known > 0 && low < 50);
  }
}
let drawnProfile = "";
// Group observers by path so a long list reads as "浏览器 HTTPS：ipify、IPLeak；应用 HTTPS：…".
function observedBy(keys){
  const paths = new Map();
  for (const key of keys) {
    const site = state.sites.find(s => s[0] === key);
    const path = site ? site[3] : "其他";
    if (!paths.has(path)) paths.set(path, []);
    paths.get(path).push(site ? site[2] : key);
  }
  return [...paths].map(([path, names]) => path + "：" + names.join("、")).join("；");
}
function drawProfile(){
  const scan = state.scan;
  const exits = scan?.exits || [];
  const ip = exits.some(x => x.ip === state.profileIp) ? state.profileIp : exits[0]?.ip;
  const selected = exits.find(x => x.ip === ip);
  const data = scan?.profiles?.[ip];
  const select = el("profile-ip");
  const keys = exits.map(x => x.ip).join("|");
  if (select.dataset.addresses !== keys) {
    select.dataset.addresses = keys;
    select.replaceChildren();
    if (!exits.length) select.append(node("option","等待出口地址"));
    for (const exit of exits) {
      const option = node("option",(exit.ip.includes(":") ? "IPv6 · " : "IPv4 · ") + exit.ip);
      option.value=exit.ip;select.append(option);
    }
  }
  if (ip) for (const option of select.options) option.selected = option.value === ip;
  select.disabled = !state.online || !exits.length;
  const lookup = el("load-profile");
  lookup.hidden = !ip || ["working","done"].includes(data?.status) || !scan?.ended;
  lookup.disabled = !state.online;
  el("profile-path").textContent = selected ? "观察到此地址的站点 · " + observedBy(selected.keys) : "检测后可按出口地址分别查看。";
  el("profile-analysis").hidden = data?.status !== "done";
  if (data?.status !== "done") {
    drawGauge(null);drawnProfile = "";
    el("grade-label").textContent="出口参考分";UI.count(el("grade"),"—");
    el("grade-note").textContent = data?.status === "working" ? "正在核对名单与归属资料" : data?.error ? data.error :
      ip ? (scan.ended ? "可分析这个出口" : "首选出口确认后自动分析") : scan?.ended ? "本轮未取得公网地址" : "等待公网地址";
    for (const id of ["ip-place","ip-as","ip-kind"]) el(id).textContent="—";
    for (const id of ["ip-place-note","ip-as-note","ip-kind-note"]) el(id).textContent="";
    return;
  }
  const sources=data.sources, score=data.score, geo=[sources.IPQuery,sources.IPWhois];
  el("grade-label").textContent=score.value !== null ? "出口参考分" : score.known ? "参考分区间" : "资料不足";
  UI.count(el("grade"),gradeText(score));
  drawGauge(score);
  el("grade-note").textContent=score.value !== null ? "4 项依据均已取得" : "可核验权重 "+score.known+" / 100";
  const available = geo.filter(item => place(item));
  const countries = unique(available.map(countryName).filter(Boolean));
  const cityNames = unique(available.map(item => (item.city||"").toLowerCase()).filter(Boolean));
  el("ip-place").textContent = countries.length > 1 ? countries.join(" / ") : cityNames.length > 1 ? [countries[0],...unique(available.map(g=>g.city).filter(Boolean))].filter(Boolean).join(" · ") : place(available.find(g=>g.city) || available[0] || {}) || "未知";
  el("ip-place-note").textContent = countries.length>1 ? "地址库的国家或地区有分歧" : cityNames.length>1 ? "两个地址库的城市标注不同" : "公网出口的大致位置 · "+available.length+" 家资料";
  const routed=sources.RIPEstat.asns || [];
  const asns=routed.length ? routed : unique(geo.map(g=>g.asn).filter(Boolean));
  const operators=unique(geo.filter(g=>g.asn && asns.includes(g.asn)).map(g=>g.isp || g.org).filter(Boolean));
  el("ip-as").textContent=asns.length ? asns.map(n=>"AS"+n).join(" / ") : "未知";
  el("ip-as-note").textContent=[operators.join(" / "),sources.RIPEstat.prefix].filter(Boolean).join(" · ") || "暂无运营商或宣告前缀";
  el("ip-kind").textContent=data.network.label;
  el("ip-kind-note").textContent=data.network.detail+(data.network.tags.length ? " 来源标签 · "+data.network.tags.join("、") : "");
  const drawn = ip + "/" + data.checked;
  if (drawnProfile === drawn) return;
  drawnProfile = drawn;
  const count=[sources["Spamhaus DROP"],sources["blocklist.de"]].filter(f=>f.ok).length;
  const alert=el("profile-alert");
  alert.className="profile-alert"+(data.hits.length?" warn":"");
  alert.textContent=data.hits.length ? "命中 "+data.hits.length+" 家公开风险名单 · "+data.hits.join("、") : count ? "已核对 "+count+"/2 家公开风险名单，未见命中" : "两份公开风险名单均未能核验";
  el("ip-advice").replaceChildren(...data.advice.map(t=>node("li",t)));
  el("score-parts").replaceChildren(...score.parts.map(part=>{
    const box=node("div",undefined,"score-part");
    const meter=node("span",undefined,"meter"+(part.points === null ? " miss" : "")),fill=node("i");
    meter.append(fill);
    setStyle(fill,"width",(part.points === null ? 100 : Math.round(part.points / part.maximum * 100))+"%");
    box.append(node("b",part.label),node("span",(part.points === null ? "待查" : part.points)+" / "+part.maximum),meter,node("small",part.detail));
    return box;
  }));
  const details=[];
  for (const key of ["IPQuery","IPWhois","RIPEstat","PeeringDB","Spamhaus DROP","blocklist.de"]){
    const src=sources[key];
    const row=node("div",undefined,"ev-item");
    let info;
    if (!src.ok) info=src.error || "未取得记录";
    else if (key==="IPQuery" || key==="IPWhois") info=[place(src),src.asn ? "AS"+src.asn : "",src.org,src.isp !== src.org ? src.isp : ""].filter(Boolean).join(" · ") || "未提供位置或 AS";
    else if (key==="RIPEstat") info=[src.prefix,...src.asns.map(n=>"AS"+n)].join(" · ");
    else if (key==="PeeringDB") info="AS"+src.asn+" 的自报类型 · "+(src.types.join("、")||"未标注");
    else info=[src.state==="hit" ? "命中"+src.scope+" "+src.match : "未命中"+src.scope,"名单发布于 "+whenObserved(src.published),src.credit].filter(Boolean).join(" · ");
    row.append(sourceLink(key,src.url),node("span"," · "+info));
    details.push(row);
  }
  details.push(node("div","资料查询时间 · "+whenObserved(data.checked)+"。网络类型和平台响应单独呈现。","ev-item"));
  el("ip-evidence").replaceChildren(...details);
}
function platformAdvice(native,browser){
  if (native?.phase === "denied" || native?.phase === "challenge") return "本机探测遇到访问限制。可打开官方页面查看是否为人机验证。";
  if (native?.phase === "limited") return "本次请求被限流。稍后再试，并保留状态码和检测时间。";
  if (native?.phase === "policy") return "官方入口返回法律限制状态。请核对平台的地区说明。";
  if (["login","login_page"].includes(native?.phase)) return "可以到官方登录入口继续验证账号。";
  if (native?.phase === "page" && browser?.phase === "opaque") return "两条路径都取得了响应，可以打开网页版试用。";
  if (native?.phase === "page") return "本机 HTTPS 可访问网页入口，可以在常用浏览器中继续试用。";
  if (browser?.phase === "opaque") return "浏览器收到了跨站响应。打开官方页可确认能否加载内容。";
  if (native?.phase || browser?.phase) return "当前证据尚不足以确认页面可用。可查看站点明细和官方入口。";
  return "等待当前网络的入口测试。";
}
function platformTone(native,browser){
  if (["page","login","login_page"].includes(native?.phase)) return "ok";
  if (["denied","challenge","limited","policy","redirect","other_http"].includes(native?.phase)) return "partial";
  if (native?.status === "working" || browser?.status === "working") return "working";
  if (browser?.phase === "opaque") return "ok";
  return native || browser ? "unknown" : "";
}
function drawPlatforms(){
  const rows=state.scan?.rows || {};
  const exits=state.scan?.exits || [];
  const selected=exits.find(item=>item.ip===state.profileIp) || exits[0];
  el("platform-route").textContent=selected && selected.keys.every(k=>k.startsWith("udp-"))
    ? "所选地址仅由 UDP 站点观察到。以下是当前网页路径的结果，平台实际看到的出口尚未确认。"
    : "分别实测本机和浏览器的网页入口。分流时出口可能不同，账号登录和 App 功能需在平台内确认。";
  const cards=[["x","X","https://x.com/"],["tiktok","TikTok","https://www.tiktok.com/"]].map(([id,name,url])=>{
    const native=rows["site-"+id],browser=rows["browser-"+id];
    const card=node("article",undefined,"platform-item"),head=node("div",undefined,"platform-head");
    head.append(node("span",undefined,"pulse "+platformTone(native,browser)),node("b",name),sourceLink("打开官方入口",url));
    card.append(head,node("p",platformAdvice(native,browser)),node("small","本机 · "+(native?.value||"待测")+(native?.http ? "（HTTP "+native.http+"）" : "")),
      node("small","浏览器 · "+(browser?.value||"待测")));
    return card;
  });
  el("platform-cards").replaceChildren(...cards);
}
