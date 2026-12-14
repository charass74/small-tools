using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;

namespace NetScope {
    internal static class WindowsCoreCheck {
        static void Check(bool ok,string field) { if(!ok)throw new Exception(field); }
        public static void Main() {
            Check(Catalog.Cities.Length==5 && Catalog.Sites.Count(s=>s.Group=="ip")==8,"catalog");
            Check(Catalog.Sites.Select(s=>s.Key).Distinct().Count()==Catalog.Sites.Length,"unique sites");
            Check(Catalog.Sites.All(s=>s.Group=="dns"||s.Target.Length>0),"check targets");
            foreach(var invalid in new[]{"127.0.0.1","10.1.2.3","198.18.0.1","203.0.113.12","2001:db8::1","::1","1","fe80::1%3","8.8.010.1"})
                Check(Addresses.Public(invalid)==null,"reserved address "+invalid);
            Check(Addresses.Public("::ffff:8.8.8.8")=="8.8.8.8","mapped IPv4");
            Check(Addresses.Public("2606:4700:4700::1111")=="2606:4700:4700::1111","IPv6");
            Check(Addresses.Policy("8.8.8.0/24，2606:4700::/32").Length==2,"CIDR parser");
            Check(Addresses.Matches(IPAddress.Parse("8.8.8.77"),"8.8.8.1/24"),"CIDR member");
            try {Addresses.Policy("8.8.8.8/33");throw new Exception("invalid range accepted");} catch(FormatException) {}
            Check(Network.ParseExit("app-cf","fl=x\nip=8.8.4.4\ncolo=NRT")=="8.8.4.4","Cloudflare Trace");
            Check(Network.ParseExit("web-ipify","{\"ip\":\"2606:4700::1111\"}")==null,"wrong family");
            Check(Network.ParseExit("web-ipsb","{\"ip\":\"8.8.4.4\"}")=="8.8.4.4","IP.SB");
            var req=Network.StunPacket(Enumerable.Range(0,12).Select(x=>(byte)x).ToArray());
            var pkt=new byte[32];Array.Copy(req,pkt,20);pkt[0]=1;pkt[1]=1;pkt[3]=12;pkt[21]=32;pkt[23]=8;pkt[25]=1;pkt[26]=0x34;pkt[27]=0x22;
            for(int i=0;i<4;i++)pkt[28+i]=(byte)(8^req[4+i]);
            Check(Network.Mapped(pkt,req).ToString()=="8.8.8.8","STUN reply");
            pkt[8]^=1;Check(Network.Mapped(pkt,req)==null,"STUN transaction ID");
            var now=DateTimeOffset.UtcNow;
            string feed="{\"cidr\":\"8.8.8.0/24\"}\n{\"type\":\"metadata\",\"timestamp\":"+now.ToUnixTimeSeconds()+",\"records\":1}\n";
            var drop=Profile.Inspect("Spamhaus DROP","8.8.8.8",feed,"",now);
            var block=Profile.Inspect("blocklist.de","8.8.8.8","8.8.4.4\n",now.UtcDateTime.ToString("R"),now);
            Check(drop.State=="hit" && block.State=="clear","feed membership");
            try {Profile.Inspect("blocklist.de","8.8.8.8","8.8.8.8\n",now.AddDays(-2).UtcDateTime.ToString("R"),now);throw new Exception("stale list accepted");}
            catch(InvalidDataException) {}
            var geo=new Evidence("IPQuery"){Code="US",Asn="15169",DataCenter=false};
            var who=new Evidence("IPWhois"){Code="US",Asn="15169"};
            var route=new Evidence("RIPEstat"){AS=new[]{"15169"}};
            var pdb=new Evidence("PeeringDB"){Types=new[]{"Cable/DSL/ISP"},Asn="15169"};
            var score=Profile.Rate("8.8.8.8",geo,who,route,pdb,drop,block);
            Check(score.Low==55 && score.Missing==0 && score.NetworkType.Contains("住宅"),"score decomposition");
            var unknown=Profile.Rate("8.8.8.8",new Evidence("IPQuery"),new Evidence("IPWhois"),new Evidence("RIPEstat"),new Evidence("PeeringDB"),new Evidence("Spamhaus DROP"),new Evidence("blocklist.de"));
            Check(unknown.Missing==100 && unknown.Score=="资料不足","missing data");
            var probe=Json.Parse("{\"city\":\"Washington\",\"state\":\"DC\",\"country\":\"US\"}");
            Check(CityLatency.Match(probe).Key=="washington","probe city");
            var row=CityLatency.RemoteRow(Json.Parse("{\"stats\":{\"total\":3,\"rcv\":2},\"timings\":[{\"rtt\":10},{\"rtt\":30}]}"),"8.8.8.8");
            Check(CityResult.Show(row.Icmp,row.Sent).Contains("20 ms"),"median RTT");
            var original=new Dictionary<string,object>{{"text","逗号，\\\"\n"},{"samples",new object[]{1,null,2.1,false}}};
            Check(Json.S(Json.Parse(Json.Write(original)),"text")==(string)original["text"],"report round trip");
            Console.WriteLine("Windows engine verified: "+Catalog.Sites.Length+" checks, five cities, DNS policy, STUN, scoring and export.");
        }
    }
}
