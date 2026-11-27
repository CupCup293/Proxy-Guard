using System;
using System.IO;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Collections.Generic;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Linq;

namespace ProxyGuard {
public sealed class GuardService:ServiceBase {
    readonly object gate=new object();
    readonly Dictionary<Socket,Profile> active=new Dictionary<Socket,Profile>();
    volatile bool stopping;
    NamedPipeServerStream listener;
    readonly Semaphore slots=new Semaphore(96,96);
    Timer watch;
    GuardService(){ServiceName="ProxyGuardRoute";CanHandlePowerEvent=true;}
    public static void Main(){ServiceBase.Run(new GuardService());}
    protected override void OnStart(string[] args) {
        stopping=false;NetworkChange.NetworkAddressChanged+=Changed;
        watch=new Timer(Check,null,1000,1000);
        var t=new Thread(Listen);t.IsBackground=true;t.Start();
    }
    void Changed(object sender,EventArgs args){Drop();}
    protected override bool OnPowerEvent(PowerBroadcastStatus s){Drop();return true;}
    void Drop(){lock(gate){foreach(var s in active.Keys)s.Dispose();active.Clear();}}
    int checking;
    void Check(object unused){
        if(Interlocked.Exchange(ref checking,1)!=0)return;
        try{KeyValuePair<Socket,Profile>[] copy;lock(gate)copy=active.ToArray();
            foreach(var group in copy.GroupBy(x=>x.Value.Adapter+"|"+x.Value.Address)){
                try{var r=Route.Confirm(group.First().Value);
                    foreach(var pair in group){
                        try{var local=pair.Key.LocalEndPoint as System.Net.IPEndPoint;
                            if(local!=null&&!local.Address.Equals(r.Source))pair.Key.Dispose();
                        }catch(ObjectDisposedException){}
                    }
                }catch{foreach(var pair in group)pair.Key.Dispose();}
            }
        }finally{Interlocked.Exchange(ref checking,0);}
    }
    protected override void OnStop(){stopping=true;NetworkChange.NetworkAddressChanged-=Changed;watch.Dispose();lock(gate){if(listener!=null)listener.Dispose();}Drop();}
    void Listen(){
        var sec=new PipeSecurity();
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),PipeAccessRights.FullControl,AccessControlType.Allow));
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid,null),PipeAccessRights.ReadWrite,AccessControlType.Allow));
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null),PipeAccessRights.ReadWrite,AccessControlType.Allow));
        while(!stopping){
            NamedPipeServerStream p=null;
            try{
                slots.WaitOne();
                lock(gate){if(stopping){slots.Release();return;}p=new NamedPipeServerStream(Wire.Pipe,PipeDirection.InOut,100,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,32768,32768,sec);listener=p;}
                p.WaitForConnection();var connected=p;ThreadPool.QueueUserWorkItem(delegate{try{Handle(connected);}finally{connected.Dispose();slots.Release();}});p=null;
            }catch{if(p!=null)p.Dispose();slots.Release();if(!stopping)Thread.Sleep(200);}
        }
    }
    void Handle(NamedPipeServerStream pipe){
        Socket sock=null;
        using(var limit=new Timer(delegate{try{pipe.Dispose();if(sock!=null)sock.Dispose();}catch{}},null,15000,Timeout.Infinite)){
            try{
                var p=Wire.Parse<Profile>(Wire.Frame(pipe));var host=Wire.Host(Encoding.UTF8.GetString(Wire.Frame(pipe)));
                int port=Wire.Byte(pipe)*256+Wire.Byte(pipe);
                var route=Route.Confirm(p);
                sock=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
                lock(gate){if(stopping)throw new IOException();active.Add(sock,p);}
                route.Connect(sock,p);
                using(var raw=new NetworkStream(sock,true))using(var remote=Upstream.Open(raw,p,host,port,p.Secret??"")){
                    p.Secret=null;p.Login=null;Wire.Frame(pipe,new byte[0]);limit.Change(Timeout.Infinite,Timeout.Infinite);
                    Wire.Bridge(pipe,remote);
                }
            }catch(Exception e){try{Wire.Frame(pipe,Encoding.UTF8.GetBytes(e.Message));}catch{}}
            finally{if(sock!=null){lock(gate)active.Remove(sock);sock.Dispose();}}
        }
    }
}
}
