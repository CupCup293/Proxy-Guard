using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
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
                registered=true;key.SetValue("DisplayName","Proxy Guard");key.SetValue("DisplayVersion","0.1.1");key.SetValue("InstallLocation",Root);key.SetValue("UninstallString",Quote(SetupPath)+" /uninstall");
            }
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));dynamic link=shell.CreateShortcut(Menu);
            link.TargetPath=Path.Combine(Root,"ProxyGuard.exe");link.WorkingDirectory=Root;link.Save();shortcut=true;
        }catch{
            if(created)RemoveService();if(registered)Registry.LocalMachine.DeleteSubKey(Key);if(shortcut)File.Delete(Menu);
            foreach(string name in Files)File.Delete(Path.Combine(Root,name));File.Delete(SetupPath);Directory.Delete(Root,false);throw;
        }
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
        foreach(string name in Files)File.Delete(Path.Combine(Root,name));
        if(!Application.ExecutablePath.Equals(SetupPath,StringComparison.OrdinalIgnoreCase))File.Delete(SetupPath);
        else if(!MoveFileEx(SetupPath,null,4))throw new IOException("Не удалось запланировать удаление деинсталлятора.");
        if(Directory.GetFileSystemEntries(Root).Length==0)Directory.Delete(Root);else MoveFileEx(Root,null,4);
        Registry.LocalMachine.DeleteSubKey(Key);
    }
    [STAThread]public static int Main(string[] args){
        bool remove=args.Length==1&&args[0]=="/uninstall";try{
            if(MessageBox.Show(remove?"Завершите Proxy Guard. Удалить приложение и службу?":"Установить Proxy Guard и фоновую службу маршрутизации?","Proxy Guard",MessageBoxButtons.YesNo)!=DialogResult.Yes)return 1;
            if(remove)Uninstall();else Install();
            MessageBox.Show(remove?"Программа удалена.":"Proxy Guard установлен. Откройте его через меню «Пуск».","Proxy Guard");return 0;
        }catch(Exception e){MessageBox.Show(e.Message,"Proxy Guard",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
    }
}
}
