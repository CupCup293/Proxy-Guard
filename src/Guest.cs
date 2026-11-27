using System;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Text;
using System.Runtime.InteropServices;

namespace ProxyGuard {
public static class Guest {
    const string Bus=@"C:\PG-Bus";
    static volatile bool live=true;
    static bool Lease(){
        const string file=@"C:\PG-Control\lease";return File.Exists(file) && (DateTime.UtcNow-File.GetLastWriteTimeUtc(file)).TotalSeconds<12;
    }
    static bool Isolated(){return NetworkInterface.GetAllNetworkInterfaces().All(n=>n.NetworkInterfaceType==NetworkInterfaceType.Loopback || n.NetworkInterfaceType==NetworkInterfaceType.Tunnel && n.OperationalStatus!=OperationalStatus.Up);}
    static void Copy(string a,string b){
        Directory.CreateDirectory(b);
        foreach(var file in Directory.GetFiles(a))File.Copy(file,Path.Combine(b,Path.GetFileName(file)));
        foreach(var d in Directory.GetDirectories(a))if((File.GetAttributes(d)&FileAttributes.ReparsePoint)==0)Copy(d,Path.Combine(b,Path.GetFileName(d)));
    }
    [STAThread]public static void Main(){
        TcpListener proxy=null; Process firefox=null;
        try{
            if(!Directory.Exists(Bus)||!Directory.Exists(@"C:\PG-Firefox"))throw new IOException("Запуск возможен только в подготовленной среде Sandbox.");
            if(!Isolated()||!Lease())throw new IOException("Не подтверждена изоляция Sandbox.");
            string app=@"C:\ManagedFirefox";Copy(@"C:\PG-Firefox",app);
            proxy=new TcpListener(IPAddress.Loopback,0);proxy.Start();
            int port=((IPEndPoint)proxy.LocalEndpoint).Port;
            string distribution=Path.Combine(app,"distribution");Directory.CreateDirectory(distribution);
            File.WriteAllText(Path.Combine(distribution,"policies.json"),File.ReadAllText(@"C:\PG-App\policies.json").Replace("__PORT__",port.ToString()),new UTF8Encoding(false));
            Directory.CreateDirectory(@"C:\PG-Profile");
            if(!Isolated()||!Lease())throw new IOException("Проверка запуска не пройдена.");
            firefox=Process.Start(Path.Combine(app,"firefox.exe"),@"-wait-for-browser -no-remote -new-instance -profile C:\PG-Profile about:blank");
            File.WriteAllText(Bus+@"\ready","1");
            var listener=proxy; var accept=new Thread(delegate(){
                var slots=new Semaphore(64,64);
                while(live){TcpClient c=null;try{c=listener.AcceptTcpClient();if(!slots.WaitOne(0)){c.Close();continue;}
                    var client=c;ThreadPool.QueueUserWorkItem(delegate{try{Serve(client);}catch{}finally{client.Close();slots.Release();}});
                }catch{if(c!=null)c.Close();break;}}
            });accept.IsBackground=true;accept.Start();
            var heartbeat=Stopwatch.StartNew();
            while(!firefox.HasExited&&Lease()&&Isolated()){
                if(heartbeat.ElapsedMilliseconds>=1000){File.SetLastWriteTimeUtc(Bus+@"\ready",DateTime.UtcNow);heartbeat.Restart();}
                Thread.Sleep(250);
            }
            if(firefox.HasExited&&firefox.ExitCode==0)File.WriteAllText(Bus+@"\closed","1");
            else if(Lease())throw new IOException("Потеряна связь с защищённым Firefox.");
        }catch(Exception e){try{File.WriteAllText(Bus+@"\error",e.Message);}catch{}}
        finally{
            live=false;if(proxy!=null)proxy.Stop();try{if(firefox!=null&&!firefox.HasExited)firefox.Kill();}catch{}
            // Only shut down inside the launched sandbox, never on a standalone invocation.
            if(Environment.UserName.Equals("WDAGUtilityAccount",StringComparison.OrdinalIgnoreCase)&&Directory.Exists(Bus))
                Process.Start("shutdown.exe","/s /t 0");
            try{if(Directory.Exists(Bus))File.WriteAllText(Bus+@"\ended","1");}catch{}
        }
    }
    static void Serve(TcpClient c){
        using(var net=c.GetStream()){
            string host;int port;Wire.SocksRequest(net,out host,out port);
            string id=Guid.NewGuid().ToString("N");string token=File.ReadAllText(@"C:\PG-Control\permit");
            using(var bus=new Mail(Bus,id,true,delegate{return live&&Lease();})){
                byte[] req=Wire.Json(new string[]{host,port.ToString(),token});Mail.Publish(Path.Combine(Bus,id+".open"),req,0,req.Length);
                if(Wire.Byte(bus)!=0)throw new IOException("CONNECT failed");
                Wire.Send(net,new byte[]{5,0,0,1,0,0,0,0,0,0});Wire.Bridge(net,bus);
            }
        }
    }
}
}
