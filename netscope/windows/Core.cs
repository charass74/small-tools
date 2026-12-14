using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace NetScope {
    internal static class AppInfo {
        internal static readonly string Version=Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
    }
    // The framework's JSON reader preserves JSON nulls, booleans and numeric values.
    internal static class Json {
        internal static object Parse(string text) {
            using (var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(text),
                    new XmlDictionaryReaderQuotas { MaxDepth=40, MaxStringContentLength=8500000, MaxArrayLength=8500000 })) {
                return Read(XElement.Load(reader));
            }
        }
        static object Read(XElement e) {
            switch ((string)e.Attribute("type")) {
                case "object": return e.Elements().ToDictionary(x => (string)x.Attribute("item") ?? x.Name.LocalName, Read);
                case "array": return e.Elements().Select(Read).ToArray();
                case "number": return double.Parse(e.Value, CultureInfo.InvariantCulture);
                case "boolean": return e.Value == "true";
                case "null": return null;
                default: return e.Value;
            }
        }
        internal static Dictionary<string,object> Map(object x) {
            return x as Dictionary<string,object> ?? new Dictionary<string,object>();
        }
        internal static object Get(object map, string name) {
            object value; return Map(map).TryGetValue(name, out value) ? value : null;
        }
        internal static string S(object map, string name) {
            var x=Get(map,name); return x==null ? "" : Convert.ToString(x,CultureInfo.InvariantCulture);
        }
        internal static object[] A(object x) { return x as object[] ?? new object[0]; }
        internal static string Resource(string name) {
            using (var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name),Encoding.UTF8)) return reader.ReadToEnd();
        }
        internal static string Write(object data) {
            var buffer=new StringBuilder(); WriteValue(buffer,data); return buffer.ToString();
        }
        static void WriteValue(StringBuilder b, object x) {
            if(x==null){b.Append("null");return;}
            var map=x as System.Collections.IDictionary;
            if(map!=null){
                b.Append('{'); bool first=true;
                foreach(System.Collections.DictionaryEntry pair in map){
                    if(!first)b.Append(',');first=false; WriteValue(b,pair.Key.ToString()); b.Append(':'); WriteValue(b,pair.Value);
                }
                b.Append('}');return;
            }
            if(x is string){
                b.Append('"');
                foreach(char c in (string)x){
                    switch(c){case '"': b.Append("\\\""); break;case '\\': b.Append("\\\\");break;
                        case '\n': b.Append("\\n");break;case '\r':b.Append("\\r");break;case '\t':b.Append("\\t");break;
                        default: if(c<32||char.IsSurrogate(c))b.Append("\\u").Append(((int)c).ToString("x4"));else b.Append(c);break;}
                }
                b.Append('"');return;
            }
            var list=x as System.Collections.IEnumerable;
            if(list!=null){
                b.Append('[');bool first=true;
                foreach(var item in list){if(!first)b.Append(',');first=false;WriteValue(b,item);}b.Append(']');return;
            }
            if(x is bool){b.Append((bool)x?"true":"false");return;}
            b.Append(Convert.ToString(x,CultureInfo.InvariantCulture));
        }
    }

    internal static class Addresses {
        static readonly string[] Excluded = {"0.0.0.0/8","10.0.0.0/8","100.64.0.0/10","127.0.0.0/8",
            "169.254.0.0/16","172.16.0.0/12","192.0.0.0/24","192.0.2.0/24","192.88.99.0/24","192.168.0.0/16",
            "198.18.0.0/15","198.51.100.0/24","203.0.113.0/24","224.0.0.0/4","240.0.0.0/4",
            "2001:db8::/32","2001:10::/28","2001:20::/28","2002::/16","3fff::/20"};
        internal static IPAddress Parse(string text) {
            if(String.IsNullOrWhiteSpace(text))return null;
            text=text.Trim();
            if(text.IndexOf('%')>=0 || text.IndexOf('[')>=0 || text.IndexOf(']')>=0)return null;
            if(!text.Contains(":") && !Regex.IsMatch(text,@"^(0|[1-9]\d{0,2})(\.(0|[1-9]\d{0,2})){3}$"))return null;
            IPAddress ip;return IPAddress.TryParse(text,out ip)?ip:null;
        }
        internal static bool Matches(IPAddress ip,string cidr){
            var parts=cidr.Split('/');var net=Parse(parts[0]);if(net==null || ip==null || net.AddressFamily!=ip.AddressFamily)return false;
            var a=ip.GetAddressBytes();var n=net.GetAddressBytes();int bits=a.Length*8;
            if(parts.Length>2 || (parts.Length==2 && (!int.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out bits)||bits<0||bits>a.Length*8)))return false;
            for(int i=0;i<(bits+7)/8;i++){int mask=255 << Math.Max(0,8-(bits-i*8));if((a[i]&mask)!=(n[i]&mask))return false;}
            return true;
        }
        internal static string Public(string text){
            var ip=Parse(text);if(ip==null)return null;
            if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
            if(ip.AddressFamily==AddressFamily.InterNetworkV6 && !Matches(ip,"2000::/3"))return null;
            return Excluded.Any(s=>Matches(ip,s))?null:ip.ToString();
        }
        internal static string[] Policy(string input){
            var parts=Regex.Split((input??"").Trim(),@"[\s,，;；]+").Where(s=>s.Length>0).Distinct().ToArray();
            if(parts.Length>48 || parts.Any(s=>!Matches(Parse(s.Split('/')[0]),s)))throw new FormatException("请填写有效的 IP 或 CIDR 网段，最多 48 个。");
            return parts;
        }
    }

    internal sealed class Reply {
        internal int Status; internal string Body,Modified,Location; internal bool Clipped;
    }
    internal static class Web {
        // A socket or DNS task may fault after its deadline has already been reported.
        static void ObserveLateFault(Task task) {
            task.ContinueWith(failed=>{ var observed=failed.Exception; },CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        }
        internal static async Task<T> Within<T>(Task<T> task,int ms,CancellationToken token){
            using(var timer=CancellationTokenSource.CreateLinkedTokenSource(token)){
                if(await Task.WhenAny(task,Task.Delay(ms,timer.Token)).ConfigureAwait(false)!=task){
                    ObserveLateFault(task);
                    token.ThrowIfCancellationRequested();throw new TimeoutException("等待响应超时");
                }
                timer.Cancel();return await task.ConfigureAwait(false);
            }
        }
        internal static async Task<Reply> Fetch(string url,CancellationToken token,int seconds=7,int limit=65536,string post=null,bool clip=false){
            var uri=new Uri(url);if(uri.Scheme!=Uri.UriSchemeHttps)throw new InvalidDataException("需要 HTTPS 地址");
            var req=(HttpWebRequest)WebRequest.Create(uri);
            req.AllowAutoRedirect=false;req.UserAgent="NetScope/"+AppInfo.Version+" (Windows)"; req.Accept="*/*";
            req.AutomaticDecompression=DecompressionMethods.None; req.Headers["Accept-Encoding"]="identity"; req.KeepAlive=false;
            using(var guard=CancellationTokenSource.CreateLinkedTokenSource(token)){
                guard.CancelAfter(seconds*1000);
                using(guard.Token.Register(req.Abort)){
                    try{
                        if(post!=null){
                            req.Method="POST";req.ContentType="application/json";var bytes=Encoding.UTF8.GetBytes(post);
                            req.ContentLength=bytes.Length;using(var output=await req.GetRequestStreamAsync().ConfigureAwait(false))await output.WriteAsync(bytes,0,bytes.Length,guard.Token).ConfigureAwait(false);
                        }
                        HttpWebResponse res;
                        try{res=(HttpWebResponse)await req.GetResponseAsync().ConfigureAwait(false);}
                        catch(WebException ex){res=ex.Response as HttpWebResponse;if(res==null)throw;}
                        using(res)using(var source=res.GetResponseStream())using(var output=new MemoryStream()){
                            if(!clip && res.ContentLength>limit)throw new InvalidDataException("响应过大");
                            var chunk=new byte[8192];int count;
                            while(output.Length<=limit && (count=await source.ReadAsync(chunk,0,(int)Math.Min(chunk.Length,limit+1-output.Length),guard.Token).ConfigureAwait(false))>0)output.Write(chunk,0,count);
                            if(!clip && (output.Length>limit || (res.ContentLength>=0 && output.Length!=res.ContentLength)))throw new InvalidDataException("响应不完整");
                            return new Reply{Status=(int)res.StatusCode,Body=Encoding.UTF8.GetString(output.GetBuffer(),0,(int)Math.Min(limit,output.Length)),
                                Modified=res.Headers["Last-Modified"]??"",Location=res.Headers["Location"]??"",Clipped=output.Length>limit};
                        }
                    }catch(Exception){token.ThrowIfCancellationRequested();if(guard.IsCancellationRequested)throw new TimeoutException("等待响应超时");throw;}
                }
            }
        }
        internal static async Task<object> Data(string url,CancellationToken token){
            var r=await Fetch(url,token).ConfigureAwait(false);if(r.Status!=200)throw new IOException("HTTP "+r.Status);
            return Json.Parse(r.Body);
        }
        internal static string Reason(Exception e){
            if(e is TimeoutException)return "等待响应超时";
            if(e is OperationCanceledException)return "已停止";
            var w=e as WebException;if(w!=null)return "网络请求未完成 · "+w.Status;
            var s=e as SocketException;if(s!=null)return "系统网络 · "+s.SocketErrorCode;
            return (e.Message??"检测未完成").Split('\n')[0].Trim();
        }
    }
    internal sealed class Site {
        internal string Key,Group,Name,Path,Url,Target;
        public override string ToString(){return Name;}
    }
    internal sealed class City {
        internal string Key,Name,Host,Tls,IPv4,IPv6,CityName,Country,State,Site,Source;
    }
    internal static class Catalog {
        static readonly object Data=Json.Parse(Json.Resource("catalog.json"));
        internal static readonly Site[] Sites=Json.A(Json.Get(Data,"sites")).Select(x=>new Site{
            Key=Json.S(x,"key"),Group=Json.S(x,"group"),Name=Json.S(x,"name"),Path=Json.S(x,"path"),
            Url=Json.S(x,"source"),Target=Json.S(x,"target")}).ToArray();
        internal static readonly City[] Cities=Json.A(Json.Get(Data,"cities")).Select(x=>new City{
            Key=Json.S(x,"key"),Name=Json.S(x,"name"),Host=Json.S(x,"host"),Tls=Json.S(x,"tls_name"),
            IPv4=Json.S(x,"ipv4"),IPv6=Json.S(x,"ipv6"),CityName=Json.S(x,"city"),Country=Json.S(x,"country"),
            State=Json.S(x,"state"),Site=Json.S(x,"site"),Source=Json.S(x,"source")}).ToArray();
    }
    // Status follows the browser edition: ok, partial, fail, unknown or skipped.
    internal sealed class Sample {
        internal string Value,Note,Status; internal string[] IPs;
        internal Sample(string value,string note="",params string[] ips){
            Value=value;Note=note;IPs=ips.Where(x=>!String.IsNullOrEmpty(x)).Distinct().ToArray();Status=IPs.Length>0?"ok":"unknown";
        }
        internal Sample Is(string status){Status=status;return this;}
        internal object AsData(){return new Dictionary<string,object>{{"status",Status},{"value",Value},{"detail",Note},{"addresses",IPs}};}
    }
}
