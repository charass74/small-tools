// Browser-facing run lifecycle without contacting public diagnostic sites.
// Usage: LINKEDOM_PATH=/path/to/linkedom node tests/check_ui.cjs
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const {execFileSync} = require("node:child_process");
const {parseHTML} = require(process.env.LINKEDOM_PATH || "linkedom");
const root = path.resolve(__dirname,"../src");
const sites = JSON.parse(execFileSync("python3",["-B","-c","import probes,json;print(json.dumps(probes.SITES))"],{cwd:root,encoding:"utf8"}));
const cities = JSON.parse(execFileSync("python3",["-B","-c","import latency,json;print(json.dumps(latency.CITIES))"],{cwd:root,encoding:"utf8"}));
const cityTests = {version:0,scan_id:null,local:{},remote:{}};
const {window} = parseHTML(fs.readFileSync(path.join(root,"ui","index.html"),"utf8"));
const requests = [];
const reported = new Set();
let scan = null;
let copied = "";
let failLocalUpload=true;
let timerId = 0;
const timers = new Map();
function clock(fn,ms){timers.set(++timerId,{fn,ms});if(ms===650)setImmediate(fn);return timerId;}
const pending = () => ({status:"working",value:"检测中",detail:"",addresses:[]});
const fixtureProfile = (ip,partial=false) => ({
  ip,status:"done",checked:1700000005,score:{low:partial?25:30,high:partial?70:30,value:partial?null:30,known:partial?55:100,
    parts:[{label:"Spamhaus DROP",maximum:45,points:partial?null:0,detail:"地址段"},{label:"blocklist.de",maximum:25,points:0,detail:"具体地址"}]},
  network:{label:"可能为住宅宽带",detail:"宽带 AS 与 IP 级证据",tags:[]},hits:partial?["blocklist.de"]:["Spamhaus DROP","blocklist.de"],advice:["核对名单的命中范围。"],
  sources:{IPQuery:{ok:true,country:"Japan",code:"JP",city:"Tokyo",asn:2497,isp:"Example",url:"https://ipquery.io/"},
    IPWhois:{ok:true,country:"Japan",code:"JP",city:"Yokohama",asn:2497,org:"Example",url:"https://ipwhois.io/"},
    RIPEstat:{ok:true,asns:[2497],prefix:"1.1.1.0/24",url:"https://stat.ripe.net/"},PeeringDB:{ok:true,asn:2497,types:["Cable/DSL/ISP"],url:"https://www.peeringdb.com/"},
    "Spamhaus DROP":{ok:!partial,state:partial?"unknown":"hit",scope:"地址段",match:"1.1.1.0/24",published:1700000000,url:"https://www.spamhaus.org/"},
    "blocklist.de":{ok:true,state:"hit",scope:"单个地址",match:ip,published:1700000000,url:"https://www.blocklist.de/"}}
});
const dns = {state:"empty",addresses:[],outside:[]};
const fresh = () => ({id:"test-run",started:1700000000,version:1,ownsBrowser:true,browser:"Chrome",ended:null,cancelled:false,ticket:"fixtureticket",ranges:[],dns,exits:[],profiles:{},
  rows:Object.fromEntries(sites.map(([key])=>[key,pending()]))});
const reply = (obj,ok=true) => ({ok,status:ok?200:400,json:async()=>JSON.parse(JSON.stringify(obj))});
async function fetch(url,options={}){
  // Fetch's cross-origin no-cors branch fails here, before contacting the target.
  if (!url.startsWith("/") && options.mode==="no-cors" && (options.redirect || "follow") !== "follow") {
    throw new TypeError("Cross-origin no-cors requires follow");
  }
  requests.push(url);
  if (!url.startsWith("/")) {
    if (["https://x.com/","https://www.tiktok.com/"].includes(url)) {assert.equal(options.credentials,"omit");assert.equal(options.mode,"no-cors");return {type:"opaque",status:0};}
    if (url.includes(".bash.ws/")) return {ok:false};
    if (url.includes("api.ip.sb") && requests.filter(u=>u===url).length===1) return {ok:false,status:503};
    if (url.includes("api6.")) throw new Error("optional IPv6 unavailable");
    return reply({ip:"1.1.1.1",country_code:"AU",asn_org:"fixture"});
  }
  const op=url.split("/").pop(),body=JSON.parse(options.body);
  assert.equal(options.headers["X-NetScope"],"fixture");
  if (op==="state") return reply({sites,scan,cities,latency:cityTests});
  if (op==="start") {scan=fresh();cityTests.scan_id=scan.id;cityTests.version++;return reply({scan,latency:cityTests});}
  if (op==="city-ping") {
    const remote=body.mode==="remote";
    if (remote) assert.ok(scan.exits.some(e=>e.ip===body.ip));
    const target=remote?body.ip:body.family;
    const run={target,status:"working",started:1700000000,ended:null,rows:{}};
    for(const k of Object.keys(cities)) {
      run.rows[k]={icmp:{status:"working"}};
      if(!remote) run.rows[k].tcp={status:"working"};
    }
    cityTests[body.mode][target]=run;cityTests.version++;
    return reply({latency:cityTests});
  }
  if (op==="retry-ip") {
    assert.equal(body.id,scan.id);
    scan.ended=null;scan.ip_round=(scan.ip_round || 0)+1;
    for(const [key,group] of sites)
      if(group==="ip" && key.startsWith("web-") && scan.rows[key].status==="unknown") scan.rows[key]=pending();
    scan.version++;
    return reply({scan});
  }
  if (op==="browser") {
    if (body.key==="web-ipleak" && failLocalUpload) throw new Error("local response interrupted");
    reported.add(body.key);
    scan.rows[body.key] = body.reach==="response" ? {status:"partial",value:"浏览器收到入口响应",phase:"opaque",addresses:[]} : body.ip ? {status:"ok",value:body.ip,detail:"IPv4",addresses:[body.ip]}
      : {status:"unknown",value:"未取得 IPv6",detail:"仅检测 IPv6 专站",addresses:[]};
    if(body.ip) {
      const existing=scan.exits.find(x=>x.ip===body.ip);
      if(existing && !existing.keys.includes(body.key)) existing.keys.push(body.key);
      else if(!existing) scan.exits.push({ip:body.ip,keys:[body.key]});
    }
    if (scan.ip_round && !Object.values(scan.rows).some(r=>r.status==="working")) scan.ended=scan.started+10;
    scan.version++;
  } else if (op==="dns-fired") {assert.equal(body.ticket,"fixtureticket");scan.ticket=null;scan.version++;}
  else if (op==="policy") {
    scan.ranges=["9.9.9.0/24"];scan.dns={state:"outside",addresses:["8.8.8.8"],outside:["8.8.8.8"]};scan.version++;
  } else if (op==="profile") {scan.profiles[body.ip]=fixtureProfile(body.ip,true);scan.version++;
  } else if (op==="cancel") {
    scan.ended=scan.started+5;scan.cancelled=true;scan.version++;
    for (const [k,r] of Object.entries(scan.rows))
      if (r.status==="working") scan.rows[k]={status:"skipped",value:"已停止",addresses:[]};
  } else if (op==="quit") return reply({});
  return reply({scan});
}
const document=window.document;
const context=vm.createContext({document,URL,Blob,fetch,crypto:require("node:crypto").webcrypto,AbortController,Promise,Array,Set,Map,Number,Date,console,
 sessionStorage:{getItem:()=>null,setItem:()=>{}},location:{hash:"#fixture"},history:{replaceState:()=>{}},
 navigator:{clipboard:{writeText:async txt=>{copied=txt;}}},setTimeout:clock,clearTimeout:id=>timers.delete(id)});
// Load the scripts in the order the page declares them.
const pageScripts = [...fs.readFileSync(path.join(root,"ui","index.html"),"utf8").matchAll(/<script src="\/([a-z]+\.js)"/g)].map(m => m[1]);
assert.deepEqual(pageScripts, ["motion.js","profile.js","latency.js","app.js"]);
for (const file of pageScripts) vm.runInContext(fs.readFileSync(path.join(root,"ui",file),"utf8"),context);
const byId = id=>document.getElementById(id);
const tick = ()=>new Promise(resolve=>setImmediate(resolve));
(async()=>{
  await tick();
  assert.equal(byId("start").disabled,false);
  assert.equal(byId("rows").querySelectorAll(".row").length,8);
  assert.deepEqual(requests,["/api/state"]);
  assert.equal(byId("latency-rows").querySelectorAll("tr").length,5);
  assert.equal(byId("latency-remote").disabled,true);
  assert.equal(byId("latency-local").disabled,false);
  byId("latency-local").click();await tick();
  assert.equal(byId("latency-local").disabled,true);
  assert.equal(byId("stop-local").hidden,false);
  cityTests.local[4].status="done";cityTests.local[4].ended=1700000005;cityTests.version++;
  for(const row of Object.values(cityTests.local[4].rows)){
    row.icmp={status:"done",median_ms:null,received:0,attempts:3,note:"未收到回包"};
    row.tcp={status:"done",median_ms:24.4,received:3,attempts:3,tls:{status:"done",median_ms:48.1,received:2,attempts:3}};
  }
  await vm.runInContext("poll()",context);
  assert.match(byId("latency-rows").textContent,/丢包 100%/);
  assert.match(byId("latency-rows").textContent,/TLS 握手 48.1 ms/);
  assert.equal(byId("copy").disabled,false);
  byId("copy").click();await tick();assert.match(copied,/本机 IPv4 → 城市/);
  assert.equal(vm.runInContext("buildReport().city_latency.local[4].rows.london.tcp.median_ms",context),24.4);
  const fallback=fresh();
  fallback.ended=fallback.started+3;
  for (const key of Object.keys(fallback.rows)) fallback.rows[key]={status:"unknown",value:"未确认",addresses:[]};
  fallback.rows["app-cf"]={status:"ok",value:"8.8.4.4",addresses:["8.8.4.4"]};
  fallback.exits=[{ip:"8.8.4.4",keys:["app-cf"]}];
  context.fallback=fallback;
  vm.runInContext("state.scan=fallback;render()",context);
  assert.equal(byId("metric-ip").textContent,"8.8.4.4","native HTTPS address must stay visible when browser checks fail");
  assert.match(byId("sub-ip").textContent,/HTTPS/);
  assert.equal(byId("retry-ip").hidden,false);
  fallback.exits=[{ip:"9.9.9.9",keys:["udp-cf"]}];
  vm.runInContext("render()",context);
  assert.equal(byId("metric-ip").textContent,"9.9.9.9");
  assert.match(byId("sub-ip").textContent,/UDP/);
  fallback.exits=[];
  vm.runInContext("render()",context);
  assert.equal(byId("metric-ip").textContent,"—");
  assert.match(byId("sub-ip").textContent,/未取得/);
  vm.runInContext("state.scan=null;render()",context);
  byId("start").click();await tick();await tick();
  assert.ok(!reported.has("web-ipleak"));
  failLocalUpload=false;await vm.runInContext("poll()",context);await tick();await tick();
  assert.equal(reported.size,7);
  assert.equal(requests.filter(u=>u.includes("ipv4.ipleak.net")).length,1,"local delivery failure must not repeat external IP lookup");
  assert.equal(requests.filter(u=>u.includes("api.ip.sb")).length,2,"retry transient IP lookup once");
  for (const service of ["x","tiktok"]) assert.equal(scan.rows["browser-"+service].phase,"opaque",service+" browser probe never reached the fixture");
  assert.equal(new Set(requests.filter(v=>v.endsWith(".bash.ws/"))).size,4);
  assert.equal(byId("metric-ip").textContent,"1.1.1.1");
  assert.equal(byId("start").disabled,true);
  byId("tab-dns").click();assert.equal(byId("rows").querySelectorAll(".row").length,3);
  scan.rows["dns-system"]={status:"ok",value:"1 个解析器出口",detail:"权威记录",addresses:["8.8.8.8"],records:{"8.8.8.8":"fixture DNS"}};
  scan.rows["tcp-baidu"]={status:"partial",value:"TCP 已连通",phase:"tls_failed",detail:"TLS 证书校验失败",addresses:[],ms:15};
  scan.rows["udp-cf"]={status:"ok",value:"9.9.9.9",phase:"binding",addresses:["9.9.9.9"],ms:31};
  scan.exits=[{ip:"1.1.1.1",keys:["web-ipify"]},{ip:"9.9.9.9",keys:["udp-cf"]}];
  scan.profiles["1.1.1.1"]=fixtureProfile("1.1.1.1");
  scan.rows["site-x"]={status:"partial",phase:"denied",value:"探测请求被拒绝",http:403,addresses:[]};
  scan.rows["site-tiktok"]={status:"ok",phase:"page",value:"网页入口有响应",http:200,addresses:[]};
  byId("apply").click();await tick();
  assert.equal(byId("grade").textContent,"30");assert.match(byId("ip-as").textContent,/AS2497/);
  assert.match(byId("ip-kind").textContent,/可能为住宅/);assert.match(byId("ip-place").textContent,/Yokohama/);
  assert.match(byId("profile-alert").textContent,/2 家/);assert.match(byId("ip-evidence").textContent,/1.1.1.0/);
  assert.match(byId("platform-cards").textContent,/HTTP 403/);assert.match(byId("platform-cards").textContent,/网页版试用/);
  assert.match(byId("dns-state").textContent,/范围外/);
  assert.match(byId("rows").textContent,/8\.8\.8\.8/);
  assert.match(byId("path-note").textContent,/9\.9\.9\.9/);
  assert.equal(byId("metric-tcp").textContent,"1 / 3");
  assert.equal(byId("metric-udp").textContent,"1 / 2");
  byId("latency-remote").click();await tick();
  assert.equal(byId("confirm").hidden,false,"reverse measurement must ask before publishing the exit IP");
  assert.match(byId("confirm-ip").textContent,/1\.1\.1\.1/);
  byId("confirm-cancel").click();await tick();await tick();
  assert.equal(cityTests.remote["1.1.1.1"],undefined,"cancelled confirmation must not submit the IP");
  assert.equal(byId("confirm").hidden,true);
  byId("latency-remote").click();await tick();
  byId("confirm-ok").click();await tick();await tick();
  const incoming=cityTests.remote["1.1.1.1"];
  assert.ok(incoming);incoming.status="done";incoming.ended=1700000006;
  for (const row of Object.values(incoming.rows)) row.icmp={status:"unavailable",note:"没有匹配探针"};
  incoming.rows.tokyo={icmp:{status:"done",median_ms:1,upper_bound:true,received:3,attempts:3},probe:"Tokyo · JP · Test Network"};
  cityTests.version++;await vm.runInContext("poll()",context);
  assert.match(byId("latency-rows").textContent,/<1 ms/);
  assert.match(byId("latency-rows").textContent,/Tokyo · JP · Test Network/);
  byId("tab-tcp").click();assert.match(byId("rows").textContent,/15 ms/);
  byId("tab-udp").click();assert.equal(byId("rows").querySelectorAll(".row").length,2);
  byId("cancel").click();await tick();
  assert.match(byId("stage").textContent,/已停止/);
  assert.equal(byId("start").disabled,false);
  const select=byId("profile-ip");
  select.querySelectorAll("option").forEach(opt=>{if (opt.value==="9.9.9.9") opt.selected=true;else opt.selected=false;});
  select.dispatchEvent(new window.Event("change"));await tick();
  assert.doesNotMatch(byId("latency-rows").textContent,/Tokyo · JP · Test Network/);
  assert.match(byId("latency-rows").textContent,/24.4 ms/);
  assert.match(byId("grade-label").textContent,/区间/);assert.equal(byId("grade").textContent,"25–70");
  byId("tab-platform").click();assert.equal(byId("rows").querySelectorAll(".row").length,4);
  byId("copy").click();await tick();assert.match(copied,/DNS：发现预期范围外/);
  const report=vm.runInContext("buildReport()",context);
  assert.equal(report.checks.length,20);assert.equal(Object.keys(report.ip_profiles).length,2);assert.match(copied,/AS2497/);assert.equal(report.status,"stopped");
  assert.ok(!JSON.stringify(report).includes("fixtureticket"));
  const old=fresh();
  old.id="failed-before-retry";old.started+=100;old.ended=old.started+5;old.ticket=null;
  for (const [key,group] of sites) old.rows[key]={status:group==="ip"?"unknown":"ok",value:"原结果",addresses:[]};
  scan=old;await vm.runInContext("poll()",context);
  assert.equal(byId("retry-ip").hidden,false);
  const offset=requests.length;
  byId("retry-ip").click();await tick();await tick();
  assert.equal(scan.ip_round,1);
  assert.ok(scan.ended);
  assert.equal(byId("metric-ip").textContent,"1.1.1.1");
  assert.match(byId("sub-ip").textContent,/浏览器 HTTPS/);
  assert.equal(scan.rows["tcp-baidu"].value,"原结果");
  assert.ok(requests.slice(offset).includes("/api/retry-ip"));
  assert.ok(!requests.slice(offset).some(url=>url.includes(".bash.ws/") || url==="https://x.com/" || url==="/api/start"));
  byId("quit").click();await tick();
  assert.match(byId("service").textContent,/已退出/);
  console.log("UI passed: IP recovery, scoring, five-city local and reverse measurements, route selection and exports.");
})().catch(err=>{console.error(err);process.exitCode=1;});
