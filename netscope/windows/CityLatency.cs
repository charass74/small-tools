using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Row=System.Collections.Generic.Dictionary<string,object>;

namespace NetScope {
    internal sealed class CityResult {
        internal string Target="",Source="",Note="",Probe="",Id=""; internal int Sent=3,TlsSent;
        internal List<double> Icmp=new List<double>(),Tcp=new List<double>(),Tls=new List<double>();
        internal static string Show(List<double> values,int attempts){return Show(values,attempts,"icmp");}
        // TLS is only attempted after a TCP connection, so its denominator is the number of connections.
        internal static string Show(List<double> values,int attempts,string proto) {
            if(values.Count==0)return attempts==0?"—":(proto=="tcp"?"未建连":proto=="tls"?"未完成":"无回包")+" · 0/"+attempts;
            var s=values.OrderBy(x=>x).ToArray();double median=(s[(s.Length-1)/2]+s[s.Length/2])/2;
            return Ms(median)+" ms · "+values.Count+"/"+attempts;
        }
        internal static string Ms(double v){return v<1?v.ToString("0.###",CultureInfo.InvariantCulture):v<1000?v.ToString("0.#",CultureInfo.InvariantCulture):v.ToString("0",CultureInfo.InvariantCulture);}
        internal static string Samples(List<double> s){return s.Count>0?String.Join(" / ",s.Select(x=>Ms(x)+" ms")):"暂无样本";}
        internal object Data(){return new Row{{"target",Target},{"source",Source},{"note",Note},{"sent",Sent},{"tls_sent",TlsSent},{"probe",Probe},
            {"measurement_id",Id},{"icmp_ms",Icmp},{"tcp_ms",Tcp},{"tls_ms",Tls}};}
    }
    internal static class CityLatency {
        internal static async Task<Tuple<string,string>> Address(City c,int family,CancellationToken token){
            var af=family==6?AddressFamily.InterNetworkV6:AddressFamily.InterNetwork;
            try{
                var peers=await Web.Within(Dns.GetHostAddressesAsync(c.Host),3000,token);
                string actual=peers.Where(x=>x.AddressFamily==af).Select(x=>Addresses.Public(x.ToString())).FirstOrDefault(x=>x!=null);
                if(actual!=null)return Tuple.Create(actual,"系统 DNS");
            }catch(Exception){token.ThrowIfCancellationRequested();}
            string fixedAddress=family==6?c.IPv6:c.IPv4;
            if(!String.IsNullOrEmpty(Addresses.Public(fixedAddress)))return Tuple.Create(fixedAddress,"测点公开地址");
            var d=await Web.Data("https://dns.google/resolve?name="+Uri.EscapeDataString(c.Host)+"&type="+(family==6?"AAAA":"A"),token);
            if(Json.S(d,"Status")=="0")foreach(var row in Json.A(Json.Get(d,"Answer"))){
                string ip=Addresses.Public(Json.S(row,"data"));
                if(ip!=null && Json.S(row,"type")==(family==6?"28":"1") && Addresses.Parse(ip).AddressFamily==af)return Tuple.Create(ip,"Google 公共 DNS");
            }
            throw new IOException("未取得测点的公网 IPv"+family+" 地址");
        }
        static async Task Icmp(string target,List<double> samples,CancellationToken token){
            for(int i=0;i<3;i++){
                token.ThrowIfCancellationRequested();
                using(var ping=new Ping()){
                    try{
                        var reply=await Web.Within(ping.SendPingAsync(IPAddress.Parse(target),1600),2000,token);
                        if(reply.Status==IPStatus.Success && reply.Address.Equals(IPAddress.Parse(target)))samples.Add(reply.RoundtripTime);
                    }catch(Exception){token.ThrowIfCancellationRequested();}
                }
                if(i<2)await Task.Delay(150,token);
            }
        }
        static async Task Tcp(City c,CityResult r,CancellationToken token){
            for(int i=0;i<3;i++){
                token.ThrowIfCancellationRequested();
                try{var pair=await Network.Connection(r.Target,c.Tls==""?c.Host:c.Tls,token);
                    r.Tcp.Add(Math.Round(pair.Item1,2));if(pair.Item2.HasValue)r.Tls.Add(Math.Round(pair.Item2.Value,2));}
                catch(Exception){token.ThrowIfCancellationRequested();}
            }
            r.TlsSent=r.Tcp.Count;
        }
        internal static async Task<CityResult> Local(City c,int family,CancellationToken token){
            var r=new CityResult{Source=c.Site};
            try{var addr=await Address(c,family,token);r.Target=addr.Item1;r.Source+=" · "+addr.Item2;
                await Task.WhenAll(Icmp(r.Target,r.Icmp,token),Tcp(c,r,token));}
            catch(Exception e){token.ThrowIfCancellationRequested();r.Note=Web.Reason(e);if(r.Target=="")r.Sent=0;}
            return r;
        }
        internal static City Match(object probe){
            string normalized=Regex.Replace(Json.S(probe,"city").ToLowerInvariant(),"[^a-z]","");
            return Catalog.Cities.FirstOrDefault(c=>Json.S(probe,"country")==c.Country && (c.State=="" || c.State==Json.S(probe,"state")) &&
                (normalized==c.CityName.ToLowerInvariant().Replace(" ","") || c.Key=="washington"&&normalized=="washingtondc"));
        }
        internal static CityResult RemoteRow(object result,string target){
            string resolved=Json.S(result,"resolvedAddress");
            if(resolved!="" && Addresses.Public(resolved)!=target)throw new InvalidDataException("探针目标地址不一致");
            var stats=Json.Get(result,"stats");int sent,received;
            if(!Int32.TryParse(Json.S(stats,"total"),out sent) || !Int32.TryParse(Json.S(stats,"rcv"),out received) || sent<1||sent>3||received<0||received>sent)throw new InvalidDataException("缺少有效的回包计数");
            var r=new CityResult{Target=target,Sent=sent};
            foreach(var timing in Json.A(Json.Get(result,"timings"))){
                var value=Json.Get(timing,"rtt");if(value is double && (double)value>=0 && !Double.IsInfinity((double)value)&&!Double.IsNaN((double)value))r.Icmp.Add((double)value);
            }
            if(r.Icmp.Count!=received)throw new InvalidDataException("逐包样本数与探针统计不符");
            return r;
        }
        internal static async Task Remote(string target,Action<string,CityResult> update,CancellationToken token){
            if(target==null||Addresses.Public(target)!=target)throw new ArgumentException("请选择本轮已观察到的出口");
            const string api="https://api.globalping.io/v1/measurements";
            var locations=Catalog.Cities.Select(c=>{var l=new Row{{"city",c.CityName},{"country",c.Country},{"limit",1}};if(c.State!="")l["state"]=c.State;return l;}).ToArray();
            var payload=new Row{{"type","ping"},{"target",target},{"locations",locations},{"measurementOptions",new Row{{"packets",3},{"ipVersion",target.Contains(":")?6:4}}}};
            var created=await Web.Fetch(api,token,8,65536,Json.Write(payload));
            if(created.Status!=202 && created.Status!=201 && created.Status!=200)throw new IOException("Globalping HTTP "+created.Status);
            string id=Json.S(Json.Parse(created.Body),"id");if(!Regex.IsMatch(id,@"^[a-zA-Z0-9_-]{1,80}$"))throw new InvalidDataException("无效的测量编号");
            DateTime until=DateTime.UtcNow.AddSeconds(38);var seen=new HashSet<string>();
            while(DateTime.UtcNow<until){
                await Task.Delay(1000,token);Reply response;
                // A dropped poll is retried until the deadline; the measurement itself keeps running remotely.
                try{response=await Web.Fetch(api+"/"+id,token,5,250000);}
                catch(Exception){token.ThrowIfCancellationRequested();continue;}
                if(response.Status>=500)continue;if(response.Status!=200)throw new IOException("Globalping HTTP "+response.Status);
                var data=Json.Parse(response.Body);
                if(Json.S(data,"id")!=id||Json.S(data,"type")!="ping"||Addresses.Public(Json.S(data,"target"))!=target)throw new InvalidDataException("探针目标不一致");
                foreach(var entry in Json.A(Json.Get(data,"results"))){
                    var probe=Json.Get(entry,"probe");var result=Json.Get(entry,"result");var city=Match(probe);
                    string status=Json.S(result,"status");
                    if(city==null|| (status!="finished"&&status!="failed") || !seen.Add(city.Key))continue;
                    CityResult row;
                    try{row=RemoteRow(result,target);}catch(Exception e){row=new CityResult{Target=target,Sent=0,Note=Web.Reason(e)};}
                    row.Id=id;row.Probe=String.Join(" · ",new[]{Json.S(probe,"city"),Json.S(probe,"network")}.Where(x=>x!=""));update(city.Key,row);
                }
                if(Json.S(data,"status")=="finished"){
                    foreach(var city in Catalog.Cities.Where(c=>!seen.Contains(c.Key)))update(city.Key,new CityResult{Target=target,Sent=0,Id=id,Note="本轮未分配匹配城市的探针"});return;
                }
            }
            throw new TimeoutException("等候探针结果超时");
        }
    }
}
