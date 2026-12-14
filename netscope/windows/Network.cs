using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NetScope {
    internal static class Network {
        static readonly object TicketLock=new object();
        static readonly Dictionary<string,DateTime> Tickets=new Dictionary<string,DateTime>();
        internal static async Task<Sample> Test(Site site,CancellationToken token){
            try{
                switch(site.Group){
                    case "ip": return await Exit(site,token);
                    case "dns": return await DnsSample(site,token);
                    case "tcp":
                        var times=await Connection(site.Target,site.Target,token);
                        return new Sample(times.Item2.HasValue?"TCP 和 TLS 均通过":"TCP 已连通",
                            "TCP "+times.Item1.ToString("0.0")+" ms · "+(times.Item2.HasValue?"TLS "+times.Item2.Value.ToString("0.0")+" ms":"TLS 未完成证书校验或握手")).Is(times.Item2.HasValue?"ok":"partial");
                    case "udp": return await Stun(site.Target,token);
                    default: return await Platform(site.Target,token);
                }
            }catch(Exception e){
                token.ThrowIfCancellationRequested();
                return site.Group=="tcp"?new Sample("TCP 未连通",site.Target+":443 · "+Web.Reason(e)).Is("fail"):new Sample("未取得结果",Web.Reason(e));
            }
        }
        internal static string ParseExit(string key,string body){
            string result=body.Trim();
            if(key=="app-cf"){var match=Regex.Match(result,@"(?m)^ip=([^\r\n]+)");result=match.Success?match.Groups[1].Value:"";}
            else if(key.StartsWith("web-"))result=Json.S(Json.Parse(result),"ip");
            string ip=Addresses.Public(result);
            if(ip==null || (key=="web-v6" && !ip.Contains(":")) || ((key=="web-ipleak"||key=="web-ipify"||key=="app-cn")&&ip.Contains(":")))return null;
            return ip;
        }
        static async Task<Sample> Exit(Site s,CancellationToken token){
            for(int i=0;i<2;i++){
                try{
                    var r=await Web.Fetch(s.Target,token,i==0?5:9);
                    if(r.Status!=200){
                        if(i==0 && (r.Status==408 || r.Status>=500)){await Task.Delay(500,token);continue;}
                        return new Sample("未取得地址","HTTP "+r.Status);
                    }
                    string ip=ParseExit(s.Key,r.Body);
                    return ip==null?new Sample("未取得地址","站点未返回此地址族的有效公网 IP"):
                        new Sample(ip,(ip.Contains(":")?"IPv6":"IPv4")+(i==1?" · 重试成功":""),ip);
                }catch(Exception e){
                    token.ThrowIfCancellationRequested();
                    if(i==1 || !(e is WebException || e is TimeoutException || e is IOException))return new Sample("未取得地址",Web.Reason(e));
                }
                await Task.Delay(500,token);
            }
            return new Sample("未取得地址");
        }
        static async Task<Sample> Platform(string url,CancellationToken token){
            Uri target=new Uri(url);
            var allowed=new HashSet<string>(url.Contains("tiktok")?new[]{"www.tiktok.com","tiktok.com"}:new[]{"x.com","www.x.com"},StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<3;i++){
                var r=await Web.Fetch(target.AbsoluteUri,token,6,32768,null,true);
                if(r.Status>=300 && r.Status<400){
                    Uri next;if(i<2 && r.Location!="" && Uri.TryCreate(target,r.Location,out next) && next.Scheme=="https" && next.Port==443 && next.UserInfo=="" && allowed.Contains(next.Host)){target=next;continue;}
                    return new Sample("入口返回重定向","HTTP "+r.Status+" · 最终页面待确认").Is("partial");
                }
                string outcome=r.Status==401?"入口要求登录":r.Status==403?"探测请求被拒绝":r.Status==429?"探测被限流":r.Status==451?"入口返回地区或法律限制":"入口返回错误";
                if(r.Status>=200 && r.Status<300)outcome=Regex.IsMatch(r.Body,@"<title[^>]*>\s*(just a moment|access denied|security verification|captcha|attention required)",RegexOptions.IgnoreCase)?"入口要求验证":"网页入口可达";
                return new Sample(outcome,"HTTP "+r.Status+" · 登录、发帖和视频播放请在 App 内确认").Is(outcome=="网页入口可达"?"ok":"partial");
            }
            return new Sample("入口待核实").Is("partial");
        }
        internal static async Task<Tuple<double,double?>> Connection(string peer,string tlsName,CancellationToken token){
            IPAddress addr; bool numeric=IPAddress.TryParse(peer,out addr);
            var resolved=numeric?new[]{addr}:await Web.Within(Dns.GetHostAddressesAsync(peer),3500,token);
            Exception last=new IOException("未取得目标地址");
            foreach(var endpoint in resolved.Distinct().Take(4)){
                token.ThrowIfCancellationRequested();
                using(var tcp=new TcpClient(endpoint.AddressFamily))using(token.Register(tcp.Close)){
                    var clock=Stopwatch.StartNew();
                    try{
                        var ct=tcp.ConnectAsync(endpoint,443);await Web.Within(Complete(ct),2600,token);
                    }catch(Exception e){token.ThrowIfCancellationRequested();last=e;continue;}
                    var connect=clock.Elapsed.TotalMilliseconds;
                    using(var tls=new SslStream(tcp.GetStream(),false)){
                        try{
                            clock.Restart();await Web.Within(Complete(tls.AuthenticateAsClientAsync(tlsName)),3200,token);
                            return Tuple.Create(connect,(double?)clock.Elapsed.TotalMilliseconds);
                        }catch(Exception){token.ThrowIfCancellationRequested();return Tuple.Create(connect,(double?)null);}
                    }
                }
            }
            throw last;
        }
        static async Task<bool> Complete(Task t){await t.ConfigureAwait(false);return true;}
        static async Task<string> Ticket(CancellationToken token){
            for(int i=0;i<3;i++){
                var reply=await Web.Fetch("https://bash.ws/id",token,5); string id=reply.Body.Trim();
                if(reply.Status!=200 || !Regex.IsMatch(id,@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,57}[A-Za-z0-9])?$"))throw new InvalidDataException("DNS 检查站未发放有效测试编号");
                lock(TicketLock){
                    foreach(var old in Tickets.Where(p=>p.Value<DateTime.UtcNow.AddMinutes(-30)).Select(p=>p.Key).ToArray())Tickets.Remove(old);
                    if(!Tickets.ContainsKey(id)){Tickets[id]=DateTime.UtcNow;return id;}
                }
                await Task.Delay(1100,token);
            }
            throw new InvalidDataException("检查站重复发放了测试编号");
        }
        static async Task TriggerDns(string name,bool client,CancellationToken token){
            try{if(client)await Web.Fetch("https://"+name+"/",token,3,64,null,true);
                else await Web.Within(Dns.GetHostAddressesAsync(name),3000,token);}
            catch(Exception){token.ThrowIfCancellationRequested();}
        }
        static async Task<Sample> DnsSample(Site s,CancellationToken token){
            string[] ips;
            if(s.Key=="dns-akamai")
                ips=(await Web.Within(Dns.GetHostAddressesAsync("whoami.akamai.net"),3600,token))
                    .Where(a=>a.AddressFamily==AddressFamily.InterNetwork).Select(a=>Addresses.Public(a.ToString())).Where(a=>a!=null).Distinct().ToArray();
            else{
                string id=await Ticket(token);
                await Task.WhenAll(Enumerable.Range(1,4).Select(n=>TriggerDns(n+"."+id+".bash.ws",s.Key=="dns-browser",token)));
                await Task.Delay(700,token);
                ips=new string[0];
                for(int i=0;i<2 && ips.Length==0;i++){
                    var rows=await Web.Data("https://bash.ws/dnsleak/test/"+id+"?json",token);
                    ips=Json.A(rows).Where(x=>Json.S(x,"type")=="dns").Select(x=>Addresses.Public(Json.S(x,"ip"))).Where(a=>a!=null).Distinct().ToArray();
                    if(i==0 && ips.Length==0)await Task.Delay(800,token);
                }
            }
            return ips.Length==0?new Sample("暂无解析器样本","本次查询未观察到可验证的公网出口"):new Sample(ips.Length+" 个解析器出口",String.Join("、",ips),ips);
        }
        internal static byte[] StunPacket(byte[] tx){
            var buffer=new byte[20];buffer[1]=1;buffer[4]=0x21;buffer[5]=0x12;buffer[6]=0xa4;buffer[7]=0x42;Array.Copy(tx,0,buffer,8,12);return buffer;
        }
        static int U16(byte[] b,int i){return (b[i]<<8)|b[i+1];}
        internal static IPAddress Mapped(byte[] b,byte[] request){
            if(b.Length<20 || U16(b,0)!=0x0101 || U16(b,2)%4!=0 || U16(b,2)!=b.Length-20 || !b.Skip(4).Take(16).SequenceEqual(request.Skip(4)))return null;
            IPAddress ordinary=null;
            for(int i=20;i<b.Length;){
                if(i+4>b.Length)return null;int field=U16(b,i),len=U16(b,i+2),p=i+4;i=p+((len+3)&~3);
                if(i>b.Length)return null;
                if((field!=1 && field!=32) || (len!=8 && len!=20) || b[p]!=0 || !((b[p+1]==1 && len==8)||(b[p+1]==2 && len==20)))continue;
                if((U16(b,p+2)^(field==32?0x2112:0))==0)continue;
                var bytes=new byte[len-4];for(int j=0;j<bytes.Length;j++)bytes[j]=(byte)(b[p+4+j]^(field==32?request[4+j]:0));
                if(field==32)return new IPAddress(bytes);ordinary=new IPAddress(bytes);
            }
            return ordinary;
        }
        static async Task<Sample> Stun(string host,CancellationToken token){
            var addrs=await Web.Within(Dns.GetHostAddressesAsync(host),3500,token);
            foreach(var addr in addrs.Distinct().Take(3)){
                using(var udp=new UdpClient(addr.AddressFamily))using(token.Register(udp.Close)){
                    try{
                        udp.Connect(addr,3478);byte[] tx=new byte[12];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(tx);
                        var payload=StunPacket(tx);var clock=Stopwatch.StartNew();
                        await udp.SendAsync(payload,payload.Length);var receive=udp.ReceiveAsync();
                        if(await Task.WhenAny(receive,Task.Delay(800,token))!=receive){token.ThrowIfCancellationRequested();await udp.SendAsync(payload,payload.Length);}
                        var packet=await Web.Within(receive,1700,token);
                        var mapped=Mapped(packet.Buffer,payload);if(mapped==null)continue;
                        var ip=Addresses.Public(mapped.ToString());return new Sample(ip??"收到有效 STUN 回包",host+":3478 · "+clock.ElapsedMilliseconds+" ms"+(ip==null?" · 回包携带非公网地址":""),ip).Is("ok");
                    }catch(Exception){token.ThrowIfCancellationRequested();}
                }
            }
            return new Sample("未收到匹配的 STUN 回包",host+":3478").Is("fail");
        }
    }
}
