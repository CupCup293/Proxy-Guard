using System;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.Security;
using System.Net.NetworkInformation;
using System.Security.Authentication;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Linq;
using System.Collections.Generic;
using System.Xml.Linq;

namespace ProxyGuard {
public static class Client {
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint id);
    public static NamedPipeClientStream Connect(Profile saved,string host,int port,Action<NamedPipeClientStream> track){
        var pipe=new NamedPipeClientStream(".",Wire.Pipe,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
        try{
            if(track!=null)track(pipe);
            pipe.Connect(3500);uint pid;
            using(var svc=new ManagementObject("Win32_Service.Name='ProxyGuardRoute'")){
                svc.Get();if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out pid)||pid==0||pid!=(uint)svc["ProcessId"])
                    throw new IOException("Не подтверждена подлинность службы.");
            }
            var p=Wire.Parse<Profile>(Wire.Json(saved));
            if(!String.IsNullOrEmpty(p.Login))p.Login=Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(p.Login),null,DataProtectionScope.CurrentUser));
            if(!String.IsNullOrEmpty(p.Secret))p.Secret=Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(p.Secret),null,DataProtectionScope.CurrentUser));
            Wire.Frame(pipe,Wire.Json(p));p.Secret=null;Wire.Frame(pipe,Encoding.ASCII.GetBytes(Wire.Host(host)));Wire.Send(pipe,new byte[]{(byte)(port>>8),(byte)port});
            var msg=Wire.Frame(pipe);if(msg.Length>0)throw new IOException(Encoding.UTF8.GetString(msg));return pipe;
        }catch{pipe.Dispose();throw;}
    }
    public static string Probe(Profile p){
        using(var pipe=Connect(p,"api.ipify.org",443,null))
        using(var timeout=new Timer(delegate{pipe.Dispose();},null,9000,Timeout.Infinite))
        using(var tls=new SslStream(pipe,false)){
            tls.AuthenticateAsClient("api.ipify.org",null,SslProtocols.Tls12,false);
            Wire.Send(tls,Encoding.ASCII.GetBytes("GET / HTTP/1.0\r\nHost: api.ipify.org\r\nConnection: close\r\n\r\n"));
            var hdr=Upstream.Headers(tls);
            if(!hdr.StartsWith("HTTP/1.1 200 ")&&!hdr.StartsWith("HTTP/1.0 200 "))throw new IOException("Сервис проверки IP недоступен.");
            var bytes=new List<byte>();int b;while((b=tls.ReadByte())>=0&&bytes.Count<128)bytes.Add((byte)b);
            IPAddress ip;if(!IPAddress.TryParse(Encoding.ASCII.GetString(bytes.ToArray()).Trim(),out ip))throw new IOException("Некорректный ответ проверки IP.");
            return ip.ToString();
        }
    }
}
internal sealed class GuestStatus {
    DateTime stamp=DateTime.MinValue;long lastChange;
    public bool Closed(string directory,long elapsed){
        if(File.Exists(Path.Combine(directory,"error")))throw new IOException(Encoding.UTF8.GetString(Mail.Load(Path.Combine(directory,"error"),2048)));
        if(File.Exists(Path.Combine(directory,"closed")))return true;
        if(File.Exists(Path.Combine(directory,"ended")))throw new IOException("Среда Firefox завершилась.");
        var pulse=Path.Combine(directory,"ready");
        if(File.Exists(pulse)){
            var current=File.GetLastWriteTimeUtc(pulse);
            if(stamp!=current){stamp=current;lastChange=elapsed;}
        }else if(stamp==DateTime.MinValue){
            if(elapsed>180000)throw new IOException("Тайм-аут запуска Sandbox.");
            return false;
        }
        if(elapsed-lastChange>12000)throw new IOException("Firefox в Sandbox перестал отвечать.");
        return false;
    }
}
public sealed class Session:IDisposable {
    readonly Profile profile; readonly string dir,control;
    volatile string permit;
    public bool Enabled{get{return permit!=null;}}
    readonly object gate=new object();readonly HashSet<NamedPipeClientStream> pipes=new HashSet<NamedPipeClientStream>();
    volatile bool live=true;long verified=Stopwatch.GetTimestamp();
    public bool Ready {get{return File.Exists(Path.Combine(dir,"ready"));}}
    public bool Live {get{return live;}}
    public string Failure {get;private set;}
    public bool BrowserClosed {get;private set;}
    public static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ProxyGuard");
    public Session(Profile profile){
        this.profile=profile;
        string firefox=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Mozilla Firefox");
        string sandbox=Path.Combine(Environment.SystemDirectory,"WindowsSandbox.exe");
        if(!File.Exists(Path.Combine(firefox,"firefox.exe")))throw new IOException("Установите Firefox x64 в Program Files.");
        if(!File.Exists(sandbox))throw new IOException("Компонент Windows Sandbox не установлен.");
        string parent=Path.Combine(Root,"sessions",Guid.NewGuid().ToString("N"));
        dir=Path.Combine(parent,"bus");Directory.CreateDirectory(dir);
        control=Path.Combine(parent,"control");Directory.CreateDirectory(control);
        var conf=new XElement("Configuration",new XElement("Networking","Disable"),new XElement("ClipboardRedirection","Disable"),new XElement("PrinterRedirection","Disable"),new XElement("AudioInput","Disable"),new XElement("VideoInput","Disable"),new XElement("vGPU","Disable"),
            new XElement("MappedFolders",Map(firefox,@"C:\PG-Firefox",true),Map(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'),@"C:\PG-App",true),Map(control,@"C:\PG-Control",true),Map(dir,@"C:\PG-Bus",false)),
            new XElement("LogonCommand",new XElement("Command",@"C:\PG-App\Guest.exe")));
        string wsb=Path.Combine(parent,"ProxyGuard.wsb");conf.Save(wsb);
        try{File.WriteAllText(Path.Combine(control,"lease"),"1");Resume();Process.Start(new ProcessStartInfo(sandbox,"\""+wsb+"\""){UseShellExecute=false});
            var t=new Thread(Poll);t.IsBackground=true;t.Start();
        }catch{Dispose();throw;}
    }
    static XElement Map(string src,string dst,bool read){return new XElement("MappedFolder",new XElement("HostFolder",src),new XElement("SandboxFolder",dst),new XElement("ReadOnly",read?"true":"false"));}
    public void Verified(){Interlocked.Exchange(ref verified,Stopwatch.GetTimestamp());}
    public void Resume(){lock(gate){if(!live||permit!=null)return;Verified();var token=Guid.NewGuid().ToString("N");var data=Encoding.ASCII.GetBytes(token);Mail.Publish(Path.Combine(control,"permit"),data,0,data.Length);permit=token;}}
    public void Pause(){lock(gate){permit=null;foreach(var p in pipes)p.Dispose();pipes.Clear();File.Delete(Path.Combine(control,"permit"));}}
    void Poll(){
        var age=Stopwatch.StartNew();var pulse=Stopwatch.StartNew();var cleanup=Stopwatch.StartNew();
        var guest=new GuestStatus();
        try{while(live){
            if(Enabled&&(Stopwatch.GetTimestamp()-Interlocked.Read(ref verified))/(double)Stopwatch.Frequency>18)throw new IOException("Истёк срок проверки соединения.");
            if(pulse.ElapsedMilliseconds>=500){
                if(guest.Closed(dir,age.ElapsedMilliseconds)){BrowserClosed=true;break;}
                File.SetLastWriteTimeUtc(Path.Combine(control,"lease"),DateTime.UtcNow);pulse.Restart();
            }
            if(cleanup.Elapsed.TotalSeconds>=10){CleanFinished();cleanup.Restart();}
            foreach(var file in Directory.EnumerateFiles(dir,"*.open").Take(64)){
                Guid id;if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file),"N",out id))continue;
                byte[] req=Mail.Load(file,2048);File.Delete(file);
                ThreadPool.QueueUserWorkItem(delegate{Serve(id.ToString("N"),req);});
            }
            Thread.Sleep(15);
        }}catch(Exception e){Failure=e.Message;}finally{Dispose();}
    }
    void CleanFinished(){
        foreach(var end in Directory.EnumerateFiles(dir,"*.hend")){
            Guid id;if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(end),"N",out id))continue;
            if(!File.Exists(Path.Combine(dir,id.ToString("N")+".gend")))continue;
            foreach(var f in Directory.EnumerateFiles(dir,id.ToString("N")+".*"))try{File.Delete(f);}catch(IOException){}
        }
    }
    void Serve(string id,byte[] request){
        NamedPipeClientStream pipe=null;
        var token=permit;
        using(var bus=new Mail(dir,id,false,delegate{return live&&token!=null&&permit==token;})){
            try{
                var req=Wire.Parse<string[]>(request);if(req.Length!=3||req[2]!=token||token==null)throw new IOException();int port=Int32.Parse(req[1]);if(port<1||port>65535)throw new IOException();
                pipe=Client.Connect(profile,Wire.Host(req[0]),port,delegate(NamedPipeClientStream p){lock(gate){if(!live||permit!=token||pipes.Count>=64)throw new IOException();pipes.Add(p);pipe=p;}});
                Wire.Send(bus,new byte[]{0});Wire.Bridge(bus,pipe);
            }catch{try{Wire.Send(bus,new byte[]{1});}catch{}}
            finally{if(pipe!=null){lock(gate)pipes.Remove(pipe);pipe.Dispose();}}
        }
    }
    public void Dispose(){lock(gate){if(!live)return;live=false;try{Pause();File.Delete(Path.Combine(control,"lease"));}catch{}}}
}
}
