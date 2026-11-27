using System;
using System.IO;
using System.Text;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Collections.Generic;

namespace ProxyGuard {
[DataContract]
public sealed class Profile {
    [DataMember] public string Name, Protocol, Address, TlsName, Adapter, Login, Secret;
    [DataMember] public int Port;
    public override string ToString() { return Name; }
    public void Validate() {
        IPAddress ip;
        if (!IPAddress.TryParse(Address, out ip) || ip.AddressFamily != AddressFamily.InterNetwork ||
            IPAddress.IsLoopback(ip) || ip.GetAddressBytes()[0] == 0 || ip.GetAddressBytes()[0] >= 224 ||
            (ip.GetAddressBytes()[0] == 169 && ip.GetAddressBytes()[1] == 254))
            throw new IOException("Требуется unicast IPv4 удалённого прокси.");
        if (Port < 1 || Port > 65535 || (Protocol != "SOCKS5" && Protocol != "HTTP" && Protocol != "HTTPS"))
            throw new IOException("Недопустимые параметры прокси.");
        Guid.Parse(Adapter);
        if (Protocol == "HTTPS" && !String.IsNullOrEmpty(TlsName)) Wire.Host(TlsName);
    }
}
public static class Wire {
    public const string Pipe = "ProxyGuard.Route.1";
    public static byte[] Json<T>(T obj) {
        using (var m = new MemoryStream()) { new DataContractJsonSerializer(typeof(T)).WriteObject(m,obj); return m.ToArray(); }
    }
    public static T Parse<T>(byte[] b) {
        using (var m = new MemoryStream(b)) return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(m);
    }
    public static byte[] Take(Stream s,int n) {
        var b = new byte[n]; int i=0;
        while(i<n) { int k=s.Read(b,i,n-i); if(k==0) throw new EndOfStreamException(); i+=k; } return b;
    }
    public static int Byte(Stream s) { return Take(s,1)[0]; }
    public static void Send(Stream s, byte[] b) { s.Write(b,0,b.Length); s.Flush(); }
    public static void Frame(Stream s,byte[] b) {
        if(b.Length>16384) throw new IOException("Frame limit");
        Send(s,new byte[]{(byte)(b.Length>>8),(byte)b.Length}); Send(s,b);
    }
    public static byte[] Frame(Stream s) {
        int n=Byte(s)*256+Byte(s); if(n>16384) throw new IOException("Frame limit"); return Take(s,n);
    }
    public static string Host(string h) {
        if(String.IsNullOrWhiteSpace(h) || h.Length>253) throw new IOException("Invalid destination");
        foreach(char c in h) if(!(c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||c=='.'||c=='-'))
            throw new IOException("Недопустимое имя хоста.");
        return h;
    }
    public static void Bridge(Stream a,Stream b) {
        Action close=delegate {try{a.Dispose();}catch{} try{b.Dispose();}catch{}};
        var t=new Thread(delegate(){try{a.CopyTo(b,32768);}catch{}finally{close();}}); t.IsBackground=true;t.Start();
        try{b.CopyTo(a,32768);}catch{}finally{close();}
    }
    public static void SocksRequest(Stream s,out string host,out int port) {
        if(Byte(s)!=5) throw new IOException("SOCKS version");
        var methods=Take(s,Byte(s)); if(Array.IndexOf(methods,(byte)0)<0) throw new IOException("SOCKS method");
        Send(s,new byte[]{5,0});
        var h=Take(s,4); if(h[0]!=5||h[1]!=1||h[2]!=0) throw new IOException("SOCKS CONNECT required");
        if(h[3]==3) host=Host(Encoding.ASCII.GetString(Take(s,Byte(s))));
        else if(h[3]==1) host=new IPAddress(Take(s,4)).ToString();
        else throw new IOException("IPv6 disabled");
        port=Byte(s)*256+Byte(s); if(port==0) throw new IOException("Invalid port");
    }
}
}
