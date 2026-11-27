using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Linq;
using System.Threading;
using System.ServiceProcess;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ProxyGuard {
public static class Setup {
    static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Proxy Guard");
    const string Service="ProxyGuardRoute", Key=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ProxyGuardRoute";
    static readonly string[] Files={"ProxyGuard.exe","RouteService.exe","Guest.exe","policies.json"};
    static string Bin{get{return Path.Combine(Root,"RouteService.exe");}}
    static string Quote(string s){return "\""+s+"\"";}
    static string SetupPath{get{return Path.Combine(Root,"Uninstall.exe");}}
    static string Menu{get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),"Proxy Guard.lnk");}}
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool MoveFileEx(string a,string b,int flags);
    static void Sc(string args){
        var psi=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"sc.exe"),args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        using(var proc=Process.Start(psi)){string output=proc.StandardOutput.ReadToEnd();proc.WaitForExit();if(proc.ExitCode!=0)throw new IOException(output);}
    }
    static void Install(){
        using(var svc=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\"+Service))
        using(var key=Registry.LocalMachine.OpenSubKey(Key))
            if(svc!=null||key!=null||Directory.Exists(Root)||File.Exists(Menu))throw new IOException("Найдена предыдущая установка или занятое имя. Сначала удалите предыдущую версию.");
        Directory.CreateDirectory(Root);
        bool created=false,registered=false,shortcut=false;
        try{
            foreach(string name in Files)using(var src=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                using(var target=new FileStream(Path.Combine(Root,name),FileMode.CreateNew,FileAccess.Write)){src.CopyTo(target);}
            File.Copy(Application.ExecutablePath,SetupPath);
            Sc("create "+Service+" binPath= "+Quote("\\\""+Bin+"\\\"")+" start= auto DisplayName= \"Proxy Guard Route\"");created=true;
            Sc("start "+Service);
            using(var svc=new ServiceController(Service))svc.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(15));
            using(var key=Registry.LocalMachine.CreateSubKey(Key)){
                registered=true;key.SetValue("DisplayName","Proxy Guard");key.SetValue("DisplayVersion",BuildInfo.Version);key.SetValue("DisplayIcon",Quote(Path.Combine(Root,"ProxyGuard.exe")));key.SetValue("InstallLocation",Root);key.SetValue("UninstallString",Quote(SetupPath)+" /uninstall");
            }
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));dynamic link=shell.CreateShortcut(Menu);
            link.TargetPath=Path.Combine(Root,"ProxyGuard.exe");link.WorkingDirectory=Root;link.Save();shortcut=true;
            LoginRegistration(true);
        }catch{
            if(created)RemoveService();if(registered)Registry.LocalMachine.DeleteSubKey(Key);if(shortcut){File.Delete(Menu);LoginRegistration(false);}
            foreach(string name in Files)File.Delete(Path.Combine(Root,name));File.Delete(SetupPath);Directory.Delete(Root,false);throw;
        }
    }
    static string Journal{get{return Path.Combine(Root,".upgrade");}}
    static string Cache{get{return Path.Combine(Root,".release");}}
    static readonly string[] Payload=Files.Concat(new[]{"Uninstall.exe"}).ToArray();
    static void SafeDirectory(string path){
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Недопустимый каталог установки.");
    }
    static Version Installed(){
        using(var key=Registry.LocalMachine.OpenSubKey(Key)){
            if(key==null)return null;
            SafeDirectory(Root);
            if(!String.Equals(Root,Convert.ToString(key.GetValue("InstallLocation")),StringComparison.OrdinalIgnoreCase))throw new IOException("Путь установки изменён.");
            using(var svc=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\"+Service)){
                if(svc==null||!String.Equals(Convert.ToString(svc.GetValue("ImagePath")),Quote(Bin),StringComparison.OrdinalIgnoreCase))throw new IOException("Не подтверждён путь службы.");
            }
            return Version.Parse((string)key.GetValue("DisplayVersion"));
        }
    }
    static void SetRunning(bool run){
        using(var svc=new ServiceController(Service)){
            var target=run?ServiceControllerStatus.Running:ServiceControllerStatus.Stopped;
            if(svc.Status==target)return;
            if(run)svc.Start();else if(svc.Status!=ServiceControllerStatus.StopPending)svc.Stop();
            svc.WaitForStatus(target,TimeSpan.FromSeconds(25));
        }
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr window,uint msg,IntPtr w,IntPtr l,uint flags,uint timeout,out IntPtr result);
    delegate bool WindowVisitor(IntPtr window,IntPtr unused);
    [DllImport("user32.dll")]static extern bool EnumWindows(WindowVisitor visit,IntPtr unused);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
    static IntPtr DesktopWindow(Process p){
        IntPtr found=IntPtr.Zero;
        EnumWindows(delegate(IntPtr w,IntPtr unused){int pid;GetWindowThreadProcessId(w,out pid);if(pid!=p.Id)return true;
            IntPtr reply;SendMessageTimeout(w,RegisterWindowMessage("ProxyGuard.IdentifyWindow"),IntPtr.Zero,IntPtr.Zero,2,500,out reply);
            if(reply!=new IntPtr(1))return true;found=w;return false;
        },IntPtr.Zero);
        return found;
    }
    static void LoginRegistration(bool enabled){
        const string value="ProxyGuard.Desktop.9B74A69E";
        const string run=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        using(var key=enabled?Registry.LocalMachine.CreateSubKey(run):Registry.LocalMachine.OpenSubKey(run,true)){
            if(key==null)return;
            string command=Quote(Path.Combine(Root,"ProxyGuard.exe"))+" /login";object current=key.GetValue(value);
            if(enabled&&current==null)key.SetValue(value,command);
            else if(!enabled&&Object.Equals(current,command))key.DeleteValue(value,false);
        }
    }
    static void CloseWindows(bool idleOnly){
        if(idleOnly&&BrowserMonitor.Read()!=BrowserPresence.Closed)throw new IOException("Обновление ожидает закрытия Firefox.");
        foreach(var p in Process.GetProcessesByName("ProxyGuard"))using(p){
            if(!String.Equals(p.MainModule.FileName,Path.Combine(Root,"ProxyGuard.exe"),StringComparison.OrdinalIgnoreCase))continue;
            IntPtr window=DesktopWindow(p);
            if(idleOnly){IntPtr result;
                if(SendMessageTimeout(window==IntPtr.Zero?p.MainWindowHandle:window,RegisterWindowMessage("ProxyGuard.UpdateWhenIdle"),IntPtr.Zero,IntPtr.Zero,2,3000,out result)==IntPtr.Zero||result!=new IntPtr(1))
                    throw new IOException("Обновление отложено до завершения сеанса.");
            }else if(window!=IntPtr.Zero){IntPtr reply;SendMessageTimeout(window,RegisterWindowMessage("ProxyGuard.ExitForSetup"),IntPtr.Zero,IntPtr.Zero,2,3000,out reply);}else p.CloseMainWindow();
            if(!p.WaitForExit(12000))throw new IOException("Закройте окно Proxy Guard и повторите обновление.");
        }
    }
    static void CleanupJournal(){
        foreach(var n in Payload){File.Delete(Path.Combine(Journal,n+".new"));File.Delete(Path.Combine(Journal,n+".old"));}
        File.Delete(Path.Combine(Journal,"target"));Directory.Delete(Journal,false);
    }
    static void Recover(){
        if(!Directory.Exists(Journal))return;SafeDirectory(Journal);
        string marker=Path.Combine(Journal,"target");
        if(File.Exists(marker)&&Installed().ToString()!=File.ReadAllText(marker)){
            SetRunning(false);
            foreach(var n in Payload.Reverse()){
                var backup=Path.Combine(Journal,n+".old");if(File.Exists(backup))File.Replace(backup,Path.Combine(Root,n),null);
            }
            if(Installed()<new Version(0,3,0))LoginRegistration(false);
            SetRunning(true);
        }
        CleanupJournal();
    }
    static void ReplaceFile(string source,string target,string backup){
        for(int attempt=0;;attempt++)try{File.Replace(source,target,backup);return;}
        catch(IOException e){int code=e.HResult&65535;if(attempt>=12||(code!=32&&code!=33))throw;Thread.Sleep(200);}
    }
    static void Upgrade(bool automatic){
        CloseWindows(automatic);Recover();
        var installed=Installed();
        if(installed>Releases.Current)throw new IOException("Установлена более новая версия.");
        if(installed==Releases.Current)return;
        Directory.CreateDirectory(Journal);
        try{
            foreach(var name in Files)using(var src=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                using(var f=new FileStream(Path.Combine(Journal,name+".new"),FileMode.CreateNew,FileAccess.Write)){src.CopyTo(f);f.Flush(true);}
            File.Copy(Application.ExecutablePath,Path.Combine(Journal,"Uninstall.exe.new"));
            File.WriteAllText(Path.Combine(Journal,"target"),BuildInfo.Version);
            SetRunning(false);
            foreach(var n in Payload)ReplaceFile(Path.Combine(Journal,n+".new"),Path.Combine(Root,n),Path.Combine(Journal,n+".old"));
            SetRunning(true);
            LoginRegistration(true);
            using(var key=Registry.LocalMachine.OpenSubKey(Key,true)){key.SetValue("DisplayIcon",Quote(Path.Combine(Root,"ProxyGuard.exe")));key.SetValue("DisplayVersion",BuildInfo.Version);key.Flush();}
            CleanupJournal();
        }catch{Recover();throw;}
    }
    static void Fetch(){
        if(Installed()!=Releases.Current)throw new IOException("Повторите проверку из установленной версии.");
        var update=Releases.Check();if(update==null)return;
        Directory.CreateDirectory(Cache);SafeDirectory(Cache);
        string next=Path.Combine(Cache,"next.exe");File.Delete(next);Releases.DownloadVerified(update,next);
        Process.Start(new ProcessStartInfo(next,"/apply"){UseShellExecute=false,WorkingDirectory=Root});
    }
    static void RemoveService(){
        using(var svc=new ServiceController(Service)){if(svc.Status!=ServiceControllerStatus.Stopped){if(svc.Status!=ServiceControllerStatus.StopPending)svc.Stop();svc.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(20));}}
        Sc("delete "+Service);
    }
    static void Uninstall(){
        using(var key=Registry.LocalMachine.OpenSubKey(Key))if(key==null||!Root.Equals(key.GetValue("InstallLocation")))throw new IOException("Не найден маркер установки.");
        using(var svc=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\"+Service)){
            if(svc!=null){if(!String.Equals(Convert.ToString(svc.GetValue("ImagePath")),Quote(Bin),StringComparison.OrdinalIgnoreCase))throw new IOException("Путь службы изменён.");RemoveService();}
        }
        if(File.Exists(Menu)){
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));dynamic link=shell.CreateShortcut(Menu);
            if(String.Equals((string)link.TargetPath,Path.Combine(Root,"ProxyGuard.exe"),StringComparison.OrdinalIgnoreCase))File.Delete(Menu);
        }
        Recover();
        if(Directory.Exists(Cache)){SafeDirectory(Cache);File.Delete(Path.Combine(Cache,"next.exe"));Directory.Delete(Cache,false);}
        foreach(string name in Files)File.Delete(Path.Combine(Root,name));
        if(!Application.ExecutablePath.Equals(SetupPath,StringComparison.OrdinalIgnoreCase))File.Delete(SetupPath);
        else if(!MoveFileEx(SetupPath,null,4))throw new IOException("Не удалось запланировать удаление деинсталлятора.");
        if(Directory.GetFileSystemEntries(Root).Length==0)Directory.Delete(Root);else MoveFileEx(Root,null,4);
        LoginRegistration(false);Registry.LocalMachine.DeleteSubKey(Key);
    }
    [STAThread]public static int Main(string[] args){
        string mode=args.Length==1?args[0]:"";bool quiet=mode=="/apply"||mode=="/quiet";
        try{using(var mutex=new Mutex(false,@"Global\ProxyGuard.Setup.v2")){
            try{if(!mutex.WaitOne(30000))throw new IOException("Другая установка уже выполняется.");}catch(AbandonedMutexException){}
            try{
                if(mode=="/fetch"){Fetch();return 0;}
                bool remove=mode=="/uninstall";var current=Installed();
                if(!quiet&&MessageBox.Show(remove?"Удалить Proxy Guard и службу?":current==null?"Установить Proxy Guard?":"Обновить Proxy Guard до "+BuildInfo.Version+" и закрыть открытый сеанс?","Proxy Guard",MessageBoxButtons.YesNo)!=DialogResult.Yes)return 1;
                if(remove){CloseWindows(false);Recover();Uninstall();}else if(current!=null)Upgrade(mode=="/apply");else if(mode=="/apply")throw new IOException("Установка не найдена.");else Install();
                if(!quiet)MessageBox.Show(remove?"Программа удалена.":"Proxy Guard "+BuildInfo.Version+" установлен. Откройте приложение через «Пуск».","Proxy Guard");
                return 0;
            }finally{mutex.ReleaseMutex();}
        }}catch(Exception e){if(!quiet||Environment.UserInteractive&&mode=="/apply")MessageBox.Show(e.Message,"Proxy Guard",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
    }
}
}
