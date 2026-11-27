using System;
using System.Diagnostics;
using System.ComponentModel;

namespace ProxyGuard {
public enum BrowserPresence { Unknown, Closed, Running }
public static class BrowserMonitor {
    public static BrowserPresence Read(){return Read("firefox");}
    internal static BrowserPresence Read(string processName){
        try{using(var current=Process.GetCurrentProcess()){
            int session=current.SessionId;bool running=false,unknown=false;
            foreach(var process in Process.GetProcessesByName(processName))using(process){
                try{if(process.SessionId==session&&!process.HasExited)running=true;}
                catch(InvalidOperationException){} // Exited between enumeration and inspection.
                catch(Win32Exception){unknown=true;}
            }
            return running?BrowserPresence.Running:unknown?BrowserPresence.Unknown:BrowserPresence.Closed;
        }}catch(Win32Exception){return BrowserPresence.Unknown;}catch(InvalidOperationException){return BrowserPresence.Unknown;}
    }
    public static bool CanUpdate(BrowserPresence host,bool managedSession,bool launching){
        return host==BrowserPresence.Closed&&!managedSession&&!launching;
    }
}
}
