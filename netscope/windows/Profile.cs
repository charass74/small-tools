using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NetScope {
    internal sealed class Evidence {
        internal string Name, Detail="", State="unknown", Country="", Code="", Region="", City="", Org="", Asn="", Match="", Published="";
        internal string[] AS=new string[0],Types=new string[0],Tags=new string[0];
        internal bool? DataCenter,Mobile;
        internal Evidence(string name){Name=name;}
        internal object Data(){return new Dictionary<string,object>{{"source",Name},{"state",State},{"detail",Detail},{"country",Country},{"region",Region},{"city",City},
            {"asn",Asn},{"organization",Org},{"match",Match},{"published",Published},{"bgp_asns",AS},{"network_types",Types},{"tags",Tags},{"datacenter",DataCenter},{"mobile",Mobile}};}
    }
    internal sealed class Rating {
        internal string IP,NetworkType;
        internal List<string> Advice=new List<string>();internal List<Evidence> Evidence=new List<Evidence>();
        internal List<Tuple<string,int,int?>> Parts=new List<Tuple<string,int,int?>>();
        internal int Low{get{return Parts.Sum(x=>x.Item3??0);}} internal int Missing{get{return Parts.Where(x=>!x.Item3.HasValue).Sum(x=>x.Item2);}}
        internal string Score{get{return Missing==100?"资料不足":(Missing==0?Low.ToString():Low+"–"+(Low+Missing))+" / 100";}}
        internal object Data(){return new Dictionary<string,object>{{"ip",IP},{"score",Score},{"lower",Low},{"upper",Low+Missing},{"network",NetworkType},{"advice",Advice},
            {"parts",Parts.Select(x=>new Dictionary<string,object>{{"source",x.Item1},{"maximum",x.Item2},{"points",x.Item3}}).ToArray()},
            {"evidence",Evidence.Select(x=>x.Data()).ToArray()}};}
    }
    internal static class Profile {
        const string Drop="Spamhaus DROP",Block="blocklist.de";
        static readonly SemaphoreSlim FeedGate=new SemaphoreSlim(1,1);
        static string AS(object o,string key){
            string t=Regex.Replace(Json.S(o,key),"^AS","",RegexOptions.IgnoreCase);uint n;
            return UInt32.TryParse(t,NumberStyles.None,CultureInfo.InvariantCulture,out n)&&n>0&&n<UInt32.MaxValue?n.ToString():"";
        }
        static async Task<Evidence> Track(string name,Func<Task<Evidence>> operation,CancellationToken token){
            try{return await operation();}catch(Exception e){token.ThrowIfCancellationRequested();return new Evidence(name){Detail=Web.Reason(e)};}
        }
        static async Task<Evidence> Geo(string name,string ip,CancellationToken token){
            bool query=name=="IPQuery";var o=await Web.Data((query?"https://api.ipquery.io/":"https://ipwho.is/")+ip,token);
            if(Addresses.Public(Json.S(o,"ip"))!=ip || (!query && !Object.Equals(Json.Get(o,"success"),true)))throw new InvalidDataException("资料与所选出口不符");
            var loc=query?Json.Get(o,"location"):o;var net=Json.Get(o,query?"isp":"connection");var flags=Json.Get(o,"risk");
            var e=new Evidence(name){State="ok",Country=Json.S(loc,"country"),City=Json.S(loc,"city"),Region=Json.S(loc,query?"state":"region"),
                Code=Json.S(loc,"country_code").ToUpperInvariant(),Asn=AS(net,"asn"),Org=Json.S(net,"org"),DataCenter=Json.Get(flags,"is_datacenter") as bool?,Mobile=Json.Get(flags,"is_mobile") as bool?};
            if(!Regex.IsMatch(e.Code,"^[A-Z]{2}$")||new[]{"XX","ZZ","EU","AP"}.Contains(e.Code))e.Code="";
            if(e.Org=="")e.Org=Json.S(net,"isp");
            e.Tags=new[]{"is_vpn","is_proxy","is_tor"}.Where(k=>Object.Equals(Json.Get(flags,k),true)).Select(k=>k.Substring(3).ToUpperInvariant()).ToArray();
            e.Detail=String.Join(" · ",new[]{e.Country,e.Region,e.City,e.Asn==""?"":"AS"+e.Asn,e.Org}.Where(x=>x!=""));
            return e;
        }
        static async Task<Evidence> Route(string ip,CancellationToken token){
            var r=await Web.Data("https://stat.ripe.net/data/network-info/data.json?resource="+Uri.EscapeDataString(ip),token);
            var data=Json.Get(r,"data");string prefix=Json.S(data,"prefix");
            var asns=Json.A(Json.Get(data,"asns")).Select(a=>AS(new Dictionary<string,object>{{"value",a}},"value")).Where(a=>a!="").Distinct().ToArray();
            if(Json.S(r,"status")!="ok" || asns.Length==0 || !Addresses.Matches(Addresses.Parse(ip),prefix))throw new InvalidDataException("没有匹配此出口的 BGP 宣告");
            return new Evidence("RIPEstat"){State="ok",AS=asns,Detail=prefix+" · AS"+String.Join(" / AS",asns)};
        }
        static async Task<Evidence> Peering(string asn,CancellationToken token){
            if(asn=="")return new Evidence("PeeringDB"){Detail="未取得可核对的 AS"};
            var data=await Web.Data("https://www.peeringdb.com/api/net?asn="+asn+"&depth=0",token);
            var row=Json.A(Json.Get(data,"data")).FirstOrDefault(o=>AS(o,"asn")==asn);
            if(row==null)throw new InvalidDataException("没有登记的 AS 网络类型");
            var types=Json.A(Json.Get(row,"info_types")).OfType<string>().Concat(new[]{Json.S(row,"info_type")}).Where(x=>x!=""&&x!="Not Disclosed").Distinct().ToArray();
            return new Evidence("PeeringDB"){State="ok",Asn=asn,Types=types,Detail="AS"+asn+" · "+String.Join(" / ",types)};
        }
        internal static Evidence Inspect(string name,string ip,string body,string modified,DateTimeOffset now){
            string match="";int count=0;DateTimeOffset published;var addr=Addresses.Parse(ip);
            if(name==Drop){
                object meta=null;
                foreach(string line in body.Split('\n')){
                    if(String.IsNullOrWhiteSpace(line))continue;if(meta!=null)throw new InvalidDataException("名单发布信息顺序异常");
                    var row=Json.Parse(line);var cidr=Json.S(row,"cidr");
                    if(cidr==""){if(Json.S(row,"type")!="metadata"&&Json.Get(row,"copyright")==null)throw new InvalidDataException("发布信息缺失");meta=row;continue;}
                    var prefix=Addresses.Parse(cidr.Split('/')[0]);
                    if(prefix==null||prefix.AddressFamily!=addr.AddressFamily||!Addresses.Matches(prefix,cidr))throw new InvalidDataException("名单地址段无效");
                    count++;if(Addresses.Matches(addr,cidr))match=cidr;
                }
                long timestamp;int records;
                if(count==0 || !Int64.TryParse(Json.S(meta,"timestamp"),out timestamp) || (Json.Get(meta,"records")!=null && (!Int32.TryParse(Json.S(meta,"records"),out records)||records!=count)))throw new InvalidDataException("名单记录数或时间无效");
                published=DateTimeOffset.FromUnixTimeSeconds(timestamp);
            }else{
                if(!body.EndsWith("\n")&&!body.EndsWith("\r"))throw new InvalidDataException("名单内容不完整");
                if(!DateTimeOffset.TryParse(modified,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out published))throw new InvalidDataException("名单缺少更新时间");
                foreach(string raw in body.Split('\n')){
                    string line=raw.Trim();if(line==""||line.StartsWith("#"))continue;
                    var entry=Addresses.Parse(line);if(entry==null)throw new InvalidDataException("名单存在无效地址");
                    if(entry.AddressFamily==addr.AddressFamily)count++;
                    if(entry.Equals(addr))match=entry.ToString();
                }
                if(count==0)throw new InvalidDataException("快照未覆盖此地址族");
            }
            var age=now-published;
            if(age.TotalMinutes< -5||age.TotalHours>(name==Drop?36:4))throw new InvalidDataException("快照已过期或时间异常");
            return new Evidence(name){State=match==""?"clear":"hit",Match=match,Published=published.UtcDateTime.ToString("u"),
                Detail=match==""?"有效快照未命中":"命中 "+match};
        }
        static async Task<Evidence> Feed(string name,string ip,CancellationToken token){
            bool drop=name==Drop;string suffix=ip.Contains(":")?"6":"4";string key=drop?"drop-v"+suffix:"blocklist-de";
            string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NetScope","Feeds");Directory.CreateDirectory(dir);
            string path=Path.Combine(dir,key+".txt"),attempt=Path.Combine(dir,key+".attempt");
            await FeedGate.WaitAsync(token);
            try{
                var now=DateTimeOffset.UtcNow;string previous=null,modified="";
                if(File.Exists(path))using(var reader=new StreamReader(path)){modified=reader.ReadLine()??"";previous=reader.ReadToEnd();}
                bool fresh=previous!=null && (now.UtcDateTime-File.GetLastWriteTimeUtc(path)).TotalMinutes < (drop?360:30);
                bool wait=File.Exists(attempt)&&(now.UtcDateTime-File.GetLastWriteTimeUtc(attempt)).TotalMinutes<(drop?60:5);
                if(fresh||wait){
                    if(previous==null)throw new IOException("等待检查站下次允许刷新");
                    return Inspect(name,ip,previous,modified,now);
                }
                File.WriteAllText(attempt,now.ToString("O"));
                try{
                    var r=await Web.Fetch(drop?"https://www.spamhaus.org/drop/drop_v"+suffix+".json":"https://lists.blocklist.de/lists/all.txt",token,9,8*1024*1024);
                    if(r.Status!=200)throw new IOException("HTTP "+r.Status);
                    var checkedFeed=Inspect(name,ip,r.Body,r.Modified,now);
                    string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                    try{File.WriteAllText(temp,r.Modified+"\n"+r.Body,new UTF8Encoding(false));
                        if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}
                    finally{if(File.Exists(temp))File.Delete(temp);}
                    return checkedFeed;
                }catch(Exception){token.ThrowIfCancellationRequested();if(previous==null)throw;return Inspect(name,ip,previous,modified,now);}
            }finally{FeedGate.Release();}
        }
        internal static Rating Rate(string ip,Evidence geo,Evidence who,Evidence route,Evidence peering,Evidence drop,Evidence block){
            var r=new Rating{IP=ip};r.Evidence.AddRange(new[]{geo,who,route,peering,drop,block});
            foreach(var f in new[]{drop,block}){
                int w=f.Name==Drop?45:25;r.Parts.Add(Tuple.Create(f.Name,w,f.State=="clear"?(int?)w:f.State=="hit"?0:(int?)null));
            }
            var asns=new[]{geo.Asn,who.Asn}.Where(x=>x!="").ToArray();int hits=asns.Count(x=>route.AS.Contains(x));
            int? ap=asns.Length==0||route.AS.Length==0?(int?)null:hits==asns.Length?20:hits>0?10:0;
            r.Parts.Add(Tuple.Create("AS 归属交叉验证",20,ap));
            r.Parts.Add(Tuple.Create("国家或地区一致性",10,geo.Code!=""&&who.Code!=""?(int?)(geo.Code==who.Code?10:0):null));
            bool access=peering.Types.Any(x=>String.Equals(x,"Cable/DSL/ISP",StringComparison.OrdinalIgnoreCase));
            r.NetworkType=geo.DataCenter==true&&geo.Mobile==true?"机房与移动标记冲突":geo.DataCenter==true?"数据中心 / 托管":geo.Mobile==true?"移动网络":
                access&&geo.DataCenter==false&&geo.Asn==peering.Asn?"可能为住宅宽带":access?"宽带运营商 · 线路待确认":"线路类型待确认";
            var named=new[]{drop,block}.Where(e=>e.State=="hit").Select(e=>e.Name).ToArray();
            r.Advice.Add(named.Length>0?String.Join("、",named)+" 有命中记录。可把匹配范围及发布时间交给网络服务商复核。":
                drop.State=="clear"&&block.State=="clear"?"两份有效公开名单均未命中。应用可用性可结合平台入口测试核对。":"公开名单证据尚不完整，可稍后复测。");
            if(geo.Code!="" && who.Code!="" && geo.Code!=who.Code)r.Advice.Add("两家地址库返回了不同地区。可对照平台地区和运营商资料。");
            if(geo.Tags.Length>0)r.Advice.Add("IPQuery 的用途标记为 "+String.Join("、",geo.Tags)+"。");
            return r;
        }
        internal static async Task<Rating> Analyze(string ip,CancellationToken token){
            if(Addresses.Public(ip)!=ip || ip==null)throw new InvalidDataException("需要已观测到的公网出口");
            var results=await Task.WhenAll(Track("IPQuery",()=>Geo("IPQuery",ip,token),token),Track("IPWhois",()=>Geo("IPWhois",ip,token),token),
                Track("RIPEstat",()=>Route(ip,token),token),Track(Drop,()=>Feed(Drop,ip,token),token),Track(Block,()=>Feed(Block,ip,token),token));
            var candidates=new[]{results[0].Asn,results[1].Asn}.Where(x=>x!="").Distinct().ToArray();
            string asn=results[2].AS.Length==1?results[2].AS[0]:candidates.Length==1&&(results[2].AS.Length==0||results[2].AS.Contains(candidates[0]))?candidates[0]:"";
            var peering=await Track("PeeringDB",()=>Peering(asn,token),token);
            return Rate(ip,results[0],results[1],results[2],peering,results[3],results[4]);
        }
    }
}
