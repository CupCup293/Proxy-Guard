using System;
using System.IO;
using System.Text;
using System.Net;
using System.Net.Security;
using System.Security.Authentication;

namespace ProxyGuard {
public static class Upstream {
    public static Stream Open(Stream raw,Profile p,string host,int port,string password) {
        Wire.Host(host); if(port<1||port>65535)throw new IOException("Invalid port");
        Stream s=raw;
        if(p.Protocol=="HTTPS") {
            var tls=new SslStream(raw,false);
            tls.AuthenticateAsClient(String.IsNullOrEmpty(p.TlsName)?p.Address:p.TlsName,null,SslProtocols.Tls12,false);
            s=tls;
        }
        if(p.Protocol=="SOCKS5") Socks(s,p,host,port,password);
        else Http(s,p,host,port,password);
        return s;
    }
    static void Socks(Stream s,Profile p,string host,int port,string pass) {
        byte method=(byte)(String.IsNullOrEmpty(p.Login)?0:2);
        Wire.Send(s,new byte[]{5,1,method});
        var chosen=Wire.Take(s,2); if(chosen[0]!=5||chosen[1]!=method) throw new IOException("SOCKS5 отклонил метод авторизации.");
        if(method==2) {
            var u=Encoding.UTF8.GetBytes(p.Login);var w=Encoding.UTF8.GetBytes(pass);
            if(u.Length>255||w.Length>255||w.Length==0) throw new IOException("SOCKS5 credentials length");
            using(var m=new MemoryStream()){
                m.WriteByte(1);m.WriteByte((byte)u.Length);m.Write(u,0,u.Length);m.WriteByte((byte)w.Length);m.Write(w,0,w.Length);Wire.Send(s,m.ToArray());
            }
            var reply=Wire.Take(s,2);if(reply[0]!=1||reply[1]!=0) throw new IOException("SOCKS5 отклонил пароль.");
        }
        var name=Encoding.ASCII.GetBytes(host);
        Wire.Send(s,new byte[]{5,1,0,3,(byte)name.Length});Wire.Send(s,name);Wire.Send(s,new byte[]{(byte)(port>>8),(byte)port});
        var h=Wire.Take(s,4);if(h[0]!=5||h[1]!=0||h[2]!=0)throw new IOException("SOCKS5 CONNECT отклонён.");
        int n=h[3]==1?4:h[3]==4?16:h[3]==3?Wire.Byte(s):-1;
        if(n<1)throw new IOException("SOCKS address");Wire.Take(s,n+2);
    }
    static void Http(Stream s,Profile p,string host,int port,string pass) {
        string dest=host+":"+port;
        string auth=String.IsNullOrEmpty(p.Login)?"":"Proxy-Authorization: Basic "+Convert.ToBase64String(Encoding.UTF8.GetBytes(p.Login+":"+pass))+"\r\n";
        Wire.Send(s,Encoding.ASCII.GetBytes("CONNECT "+dest+" HTTP/1.1\r\nHost: "+dest+"\r\n"+auth+"\r\n"));
        string headers=Headers(s);string[] line=headers.Split('\n')[0].Trim().Split(' ');
        if(line.Length<2 || !(line[0]=="HTTP/1.1"||line[0]=="HTTP/1.0") || line[1]!="200") throw new IOException("HTTP-прокси отклонил CONNECT.");
    }
    public static string Headers(Stream s) {
        var m=new MemoryStream();uint end=0;
        while(m.Length<16384){int b=Wire.Byte(s);m.WriteByte((byte)b);end=(end<<8)|(byte)b;if(end==0x0d0a0d0a)return Encoding.ASCII.GetString(m.ToArray());}
        throw new IOException("HTTP header limit");
    }
}
}
