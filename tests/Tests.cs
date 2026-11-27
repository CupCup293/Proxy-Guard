using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Threading;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using ProxyGuard;

class Tests {
    static int count;
    static void Assert(bool ok){if(!ok)throw new Exception("Assertion failed");}
    static void Test(string name,Action action){action();count++;Console.WriteLine("PASS "+name);}
    static void Reject(Action a){try{a();}catch(IOException){return;}throw new Exception("Expected refusal");}
    sealed class Script:Stream {
        MemoryStream input;public MemoryStream Sent=new MemoryStream();
        public Script(byte[] data){input=new MemoryStream(data);}
        public override int Read(byte[] b,int o,int n){return input.Read(b,o,Math.Min(1,n));}
        public override void Write(byte[] b,int o,int n){Sent.Write(b,o,n);}
        public override bool CanRead{get{return true;}}public override bool CanWrite{get{return true;}}public override bool CanSeek{get{return false;}}
        public override long Length{get{throw new NotSupportedException();}}public override long Position{get{throw new NotSupportedException();}set{throw new NotSupportedException();}}
        public override void Flush(){}public override void SetLength(long n){throw new NotSupportedException();}public override long Seek(long n,SeekOrigin o){throw new NotSupportedException();}
    }
    static Profile P(string proto){return new Profile{Address="192.0.2.10",Adapter=Guid.NewGuid().ToString(),Protocol=proto,Port=1080};}
    public static void Main(){
        Test("unknown tunnel blocks before any socket",delegate{Reject(delegate{Route.Confirm(P("HTTP"));});});
        Test("reject loopback, IPv6, DNS proxy endpoints",delegate{foreach(var addr in new[]{"::1","127.0.0.1","proxy.invalid","224.0.0.1"}){var p=P("HTTP");p.Address=addr;Reject(p.Validate);}});
        Test("header injection rejected",delegate{Reject(delegate{Wire.Host("host\r\nProxy: evil");});});
        Test("SOCKS5 fragmented reply and remote hostname",delegate{
            var fake=new Script(new byte[]{5,0,5,0,0,1,1,2,3,4,0,1});
            Upstream.Open(fake,P("SOCKS5"),"never-resolve.invalid",443,"");
            Assert(Encoding.ASCII.GetString(fake.Sent.ToArray()).Contains("never-resolve.invalid"));
        });
        Test("authenticated SOCKS5 handshake",delegate{var p=P("SOCKS5");p.Login="user";
            var fake=new Script(new byte[]{5,2,1,0,5,0,0,3,1,65,0,0});
            Upstream.Open(fake,p,"abc.invalid",80,"pw");Assert(fake.Sent.ToArray()[2]==2);});
        Test("SOCKS5 rejects auth downgrade",delegate{var p=P("SOCKS5");p.Login="x";Reject(delegate{Upstream.Open(new Script(new byte[]{5,0}),p,"a",80,"y");});});
        Test("HTTP CONNECT authentication",delegate{var p=P("HTTP");p.Login="u";var f=new Script(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n\r\n"));
            Upstream.Open(f,p,"dest.invalid",443,"p");string q=Encoding.ASCII.GetString(f.Sent.ToArray());Assert(q.Contains("CONNECT dest.invalid:443 HTTP/1.1")&&q.Contains("Basic dTpw"));});
        Test("proxy drops handshake / refuses CONNECT",delegate{foreach(var response in new[]{"","HTTP/1.1 407 Denied\r\n\r\n","HTTP/1.1 200 incomplete"})Reject(delegate{Upstream.Open(new Script(Encoding.ASCII.GetBytes(response)),P("HTTP"),"a",443,"");});});
        Test("guest rejects UDP and IPv6 requests",delegate{foreach(var h in new[]{new byte[]{5,1,0,5,3,0,1},new byte[]{5,1,0,5,1,0,4}})Reject(delegate{string host;int port;Wire.SocksRequest(new Script(h),out host,out port);});});
        Test("framing refuses oversized and truncated IPC",delegate{foreach(var b in new[]{new byte[]{255,255},new byte[]{0,3,1}})Reject(delegate{Wire.Frame(new MemoryStream(b));});});
        Test("cross-boundary byte stream, revocation, new epoch",MailTest);
        Console.WriteLine(count+" tests passed");
    }
    static void MailTest(){
        string d=Path.Combine(Path.GetTempPath(),"ProxyGuard-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(d);
        try{
            string id=Guid.NewGuid().ToString("N");int live=1;Func<bool> permit=delegate{return Volatile.Read(ref live)==1;};
            using(var g=new Mail(d,id,true,permit))using(var h=new Mail(d,id,false,permit)){
                var payload=new byte[900000];new Random(7).NextBytes(payload);
                var write=Task.Run(delegate{Wire.Send(g,payload);});var read=Task.Run(delegate{return Wire.Take(h,payload.Length);});
                Assert(Task.WaitAll(new Task[]{write,read},10000)&&read.Result.SequenceEqual(payload));
                var waiting=Task.Run(delegate{Reject(delegate{Wire.Byte(h);});});Interlocked.Exchange(ref live,0);Assert(waiting.Wait(1500));
                Reject(delegate{Wire.Send(g,new byte[]{1});});
            }
            string fresh=Guid.NewGuid().ToString("N");using(var g=new Mail(d,fresh,true,delegate{return true;}))using(var h=new Mail(d,fresh,false,delegate{return true;})){
                Wire.Send(g,new byte[]{77});Assert(Wire.Byte(h)==77);
            }
        }finally{Directory.Delete(d,true);}
    }
}
