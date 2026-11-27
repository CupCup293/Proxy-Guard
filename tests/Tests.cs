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
    public static void Main(string[] args){
        if(args.Length==1&&args[0]=="--browser-fixture"){Console.ReadLine();return;}
        if(args.Length==1&&args[0]=="--service"){
            bool denied=false;
            try{using(var pipe=Client.Connect(P("HTTP"),"test.invalid",443,null)){}}
            catch(IOException e){denied=e.Message.Contains("Маршрут к прокси");}
            Assert(denied);Console.WriteLine("PASS authenticated Windows service IPC rejects unconfirmed route");return;
        }
        Test("release selection rejects draft, malformed, old and incomplete assets",delegate{
            var asset=new ReleaseAsset{name=Releases.FileName,size=3,state="uploaded",digest="sha256:"+new string('0',64)};
            var candidates=new[]{"v0.1.1","v0.2.1","v0.3.0","v1.0.0","v10.0.0","../v2.0.0"}.Select(tag=>new Release{tag_name=tag,assets=new[]{asset}}).ToArray();
            candidates[3].draft=true;candidates[4].assets=new ReleaseAsset[0];
            Assert(Releases.Select(candidates,new Version(0,2,0)).tag_name=="v0.3.0");
            Assert(Releases.Select(candidates,new Version(0,3,0))==null);
        });
        Test("installer digest and size required",delegate{
            var asset=new ReleaseAsset{size=3,digest="sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"};
            Releases.Verify(new MemoryStream(Encoding.ASCII.GetBytes("abc")),asset);
            Reject(delegate{Releases.Verify(new MemoryStream(Encoding.ASCII.GetBytes("abd")),asset);});
            asset.size=4;Reject(delegate{Releases.Verify(new MemoryStream(Encoding.ASCII.GetBytes("abc")),asset);});
        });
        Test("auto-update waits for browser, paused session and pending launch",delegate{
            foreach(BrowserPresence p in Enum.GetValues(typeof(BrowserPresence)))foreach(bool managed in new[]{false,true})foreach(bool launch in new[]{false,true})
                Assert(BrowserMonitor.CanUpdate(p,managed,launch)==(p==BrowserPresence.Closed&&!managed&&!launch));
        });
        Test("Windows process monitor observes startup and exit",delegate{
            string name="pg-"+Guid.NewGuid().ToString("N"),exe=Path.Combine(Path.GetTempPath(),name+".exe");
            File.Copy(System.Reflection.Assembly.GetExecutingAssembly().Location,exe);
            try{Assert(BrowserMonitor.Read(name)==BrowserPresence.Closed);
                using(var proc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe,"--browser-fixture"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true})){
                    try{Assert(BrowserMonitor.Read(name)==BrowserPresence.Running);}finally{proc.StandardInput.Close();Assert(proc.WaitForExit(5000));}
                }
                Assert(BrowserMonitor.Read(name)==BrowserPresence.Closed);
            }finally{File.Delete(exe);}
        });
        Test("guest exit is distinct from failure and stale heartbeat",delegate{
            var dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"))).FullName;
            try{var monitor=new GuestStatus();Assert(!monitor.Closed(dir,100));Reject(delegate{monitor.Closed(dir,180001);});
                var ready=Path.Combine(dir,"ready");File.WriteAllText(ready,"1");Assert(!monitor.Closed(dir,2000));
                File.SetLastWriteTimeUtc(ready,File.GetLastWriteTimeUtc(ready).AddSeconds(2));Assert(!monitor.Closed(dir,13500));
                Reject(delegate{monitor.Closed(dir,26000);});
                File.WriteAllText(Path.Combine(dir,"ended"),"1");Reject(delegate{monitor.Closed(dir,27000);});
                File.WriteAllText(Path.Combine(dir,"closed"),"1");Assert(monitor.Closed(dir,28000));
            }finally{Directory.Delete(dir,true);}
        });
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
        Test("established TCP stream closes when GUI IPC disappears",delegate{BridgeLoss(true);});
        Test("established IPC stream closes when upstream proxy disappears",delegate{BridgeLoss(false);});
        Test("reject local VPN endpoint",delegate{
            var address=System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().SelectMany(n=>n.GetIPProperties().UnicastAddresses)
                .Select(x=>x.Address).First(ip=>ip.AddressFamily==AddressFamily.InterNetwork&&!IPAddress.IsLoopback(ip)&&ip.GetAddressBytes()[0]!=169);
            var p=P("HTTP");p.Address=address.ToString();bool denied=false;
            try{Route.Confirm(p);}catch(IOException e){denied=e.Message.Contains("этому компьютеру");}
            Assert(denied);
        });
        Test("TLS proxy refuses plaintext peer",delegate{
            var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
            try{var peer=Task.Run(delegate{using(var socket=listener.AcceptTcpClient()){var s=socket.GetStream();Wire.Byte(s);Wire.Send(s,Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n\r\n"));}});
                using(var c=new TcpClient()){c.Connect((IPEndPoint)listener.LocalEndpoint);bool denied=false;
                    try{Upstream.Open(c.GetStream(),P("HTTPS"),"a.invalid",443,"");}catch(IOException){denied=true;}catch(System.Security.Authentication.AuthenticationException){denied=true;}
                    Assert(denied&&peer.Wait(3000));}
            }finally{listener.Stop();}
        });
        Console.WriteLine(count+" tests passed");
    }
    static void BridgeLoss(bool cutClient){
        var l=new TcpListener(IPAddress.Loopback,0);l.Start();
        try{using(var front=new TcpClient())using(var back=new TcpClient()){
            front.Connect((IPEndPoint)l.LocalEndpoint);using(var a=l.AcceptTcpClient()){
                back.Connect((IPEndPoint)l.LocalEndpoint);using(var b=l.AcceptTcpClient()){
                    var pump=Task.Run(delegate{Wire.Bridge(a.GetStream(),b.GetStream());});
                    front.ReceiveTimeout=back.ReceiveTimeout=3000;
                    Wire.Send(front.GetStream(),new byte[]{7});Assert(Wire.Byte(back.GetStream())==7);
                    Wire.Send(back.GetStream(),new byte[]{9});Assert(Wire.Byte(front.GetStream())==9);
                    var closed=cutClient?front:back;var remaining=cutClient?back:front;closed.Close();
                    Assert(pump.Wait(3000));Assert(remaining.GetStream().ReadByte()==-1);
                }
            }
        }}finally{l.Stop();}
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
