using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Collections.Generic;
using System.Linq;

namespace ProxyGuard {
public sealed class Route {
    [DllImport("iphlpapi.dll")] static extern uint GetBestInterface(uint address,out uint index);
    public readonly string Id, Name;
    public readonly IPAddress Source;
    public readonly int Index;
    Route(NetworkInterface n, IPAddress ip) {Id=n.Id;Name=n.Name;Source=ip;Index=n.GetIPProperties().GetIPv4Properties().Index;}
    public override string ToString(){return Name+"  ·  "+Source;}
    public static List<Route> Available() {
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using(var cls=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}")) {
            foreach(var key in cls.GetSubKeyNames()) {
                int slot;if(!Int32.TryParse(key,out slot)) continue;
                using(var k=cls.OpenSubKey(key)) {
                    var hw=Convert.ToString(k.GetValue("ComponentId")).ToLowerInvariant();
                    if(new[]{"wintun","wireguard","tap0901","ovpn-dco","ovpn-dco-win"}.Contains(hw))
                        ids.Add(Convert.ToString(k.GetValue("NetCfgInstanceId")));
                }
            }
        }
        var result=new List<Route>();
        foreach(var n in NetworkInterface.GetAllNetworkInterfaces()) {
            if(n.OperationalStatus!=OperationalStatus.Up || !ids.Contains(n.Id) || !n.Supports(NetworkInterfaceComponent.IPv4))continue;
            foreach(var addr in n.GetIPProperties().UnicastAddresses.Where(x=>x.Address.AddressFamily==AddressFamily.InterNetwork && x.DuplicateAddressDetectionState==DuplicateAddressDetectionState.Preferred).Take(1))
                result.Add(new Route(n,addr.Address));
        }
        return result;
    }
    public static Route Confirm(Profile p) {
        p.Validate();
        var r=Available().FirstOrDefault(x=>String.Equals(x.Id,p.Adapter,StringComparison.OrdinalIgnoreCase));
        var endpoint=IPAddress.Parse(p.Address);
        if(NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.GetIPProperties().UnicastAddresses.Any(a=>a.Address.Equals(endpoint))))
            throw new IOException("Адрес прокси принадлежит этому компьютеру.");
        uint index;
        if(r==null || GetBestInterface(BitConverter.ToUInt32(IPAddress.Parse(p.Address).GetAddressBytes(),0),out index)!=0 || index!=r.Index)
            throw new IOException("Маршрут к прокси через выбранный VPN не подтверждён.");
        return r;
    }
    public void Connect(Socket socket,Profile p) {
        socket.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(Index));
        socket.Bind(new IPEndPoint(Source,0));
        var pending=socket.BeginConnect(new IPEndPoint(IPAddress.Parse(p.Address),p.Port),null,null);
        using(var wait=pending.AsyncWaitHandle) {if(!wait.WaitOne(7000)) throw new IOException("Тайм-аут прокси.");socket.EndConnect(pending);}
        Route now=Confirm(p);
        if(now.Index!=Index||!now.Source.Equals(Source))throw new IOException("Маршрут изменился.");
    }
}
}
