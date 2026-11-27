using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ProxyGuard {
public sealed partial class Dashboard {
    readonly CheckBox background=new SwitchOption{Text="При закрытии окна оставаться в трее"};
    readonly CheckBox loginStart=new SwitchOption{Text="Работать в фоне после входа в Windows"};
    readonly CheckBox notices=new SwitchOption{Text="Уведомлять о потере защищённого соединения"};
    readonly System.Windows.Forms.Timer browserTimer=new System.Windows.Forms.Timer{Interval=2000};
    readonly Label hostValue=Title("Проверяем…",12,null), managedValue=Title("Остановлен",12,null);
    readonly Label activity=Caption(""), updateStatus=Caption("");
    readonly ComboBox cadence=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=180};
    BrowserPresence host=BrowserPresence.Unknown;bool exitRequested;
    DateTime lastCheck;
    static bool Flag(string name,bool fallback){
        using(var key=Registry.CurrentUser.OpenSubKey(Options))return key==null?fallback:Object.Equals(key.GetValue(name,fallback?1:0),1);
    }
    void OpenWindow(){Show();WindowState=FormWindowState.Normal;Activate();}
    void BackgroundSetup(){
        background.Checked=Flag("Tray",true);loginStart.Checked=Flag("Login",true);notices.Checked=Flag("Notify",true);
        cadence.Items.AddRange(new object[]{"Каждый час","Каждые 6 часов","Раз в сутки"});
        using(var key=Registry.CurrentUser.OpenSubKey(Options)){
            var index=key==null?1:Convert.ToInt32(key.GetValue("Frequency",1));cadence.SelectedIndex=Math.Max(0,Math.Min(2,index));
        }
        background.CheckedChanged+=delegate{Preference("Tray",background.Checked);};
        loginStart.CheckedChanged+=delegate{Preference("Login",loginStart.Checked);};
        notices.CheckedChanged+=delegate{Preference("Notify",notices.Checked);};
        cadence.SelectedIndexChanged+=delegate{using(var key=Registry.CurrentUser.CreateSubKey(Options))key.SetValue("Frequency",cadence.SelectedIndex);nextCheck=DateTime.MinValue;};
        var menu=new ContextMenuStrip();menu.Items.Add("Открыть Proxy Guard",null,delegate{OpenWindow();});
        menu.Items.Add("Запустить защищённый Firefox",null,async delegate{if(Selected==null){OpenWindow();Edit(false);}if(Selected!=null){desired=true;await UpdateState();}});
        menu.Items.Add("Завершить сеанс Firefox",null,delegate{Stop("Сеанс завершён");});
        menu.Items.Add(new ToolStripSeparator());menu.Items.Add("Выйти из Proxy Guard",null,delegate{exitRequested=true;Close();});
        tray.ContextMenuStrip=menu;tray.DoubleClick+=delegate{OpenWindow();};
        RefreshBrowsers();browserTimer.Tick+=async delegate{
            RefreshBrowsers();
            if(session!=null&&!session.Live&&session.BrowserClosed)Stop("Firefox закрыт");
            if(pending!=null&&!closing&&BrowserMonitor.CanUpdate(host,session!=null,desired))await CheckUpdates(false);
        };browserTimer.Start();
        FormClosed+=delegate{browserTimer.Dispose();menu.Dispose();};
    }
    void RefreshBrowsers(){
        var now=BrowserMonitor.Read();
        if(now!=host&&host!=BrowserPresence.Unknown)Log(now==BrowserPresence.Running?"Firefox открыт вне защищённого сеанса.":now==BrowserPresence.Closed?"Обычный Firefox закрыт.":"Состояние Firefox уточняется.");
        host=now;hostValue.Text=now==BrowserPresence.Running?"Открыт вне защиты":now==BrowserPresence.Closed?"Закрыт":"Проверяем…";
        managedValue.Text=session==null?"Остановлен":!session.Enabled?"На паузе":session.Ready?"Открыт в Sandbox":"Запускается";
        activity.Text=lastCheck==DateTime.MinValue?"Наблюдение за браузером активно":"Обновления проверены в "+lastCheck.ToLocalTime().ToString("HH:mm");
        updateStatus.Text=pending!=null?"Доступно обновление "+pending.Number:updates.Checked?"Автообновление включено":"Автообновление выключено";
    }
    int Hours{get{return cadence.SelectedIndex==0?1:cadence.SelectedIndex==2?24:6;}}
    static void ReturnAfterUpdate(){
        // Run the relay as the original desktop user. No elevated component starts the GUI.
        if(new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))return;
        string command=@"$key='HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ProxyGuardRoute';$until=[datetime]::UtcNow.AddMinutes(3);while([datetime]::UtcNow -lt $until){Start-Sleep -Seconds 2;$version=(Get-ItemProperty -LiteralPath $key -ErrorAction SilentlyContinue).DisplayVersion;if($version -and [version]$version -gt [version]'"+BuildInfo.Version+@"'){$app=Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Proxy Guard\ProxyGuard.exe';if(Test-Path -LiteralPath $app){Start-Process -FilePath $app -ArgumentList '/background'};break}}";
        string ps=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
        Process.Start(new ProcessStartInfo(ps,"-NoProfile -NonInteractive -EncodedCommand "+Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(command))){UseShellExecute=false,CreateNoWindow=true});
    }
    static void RunDesktop(string[] args){
        bool login=Array.IndexOf(args,"/login")>=0;
        if(login&&!Flag("Login",true))return;
        bool hidden=login||Array.IndexOf(args,"/background")>=0;
        string id=@"Local\ProxyGuard.Desktop."+WindowsIdentity.GetCurrent().User.Value;
        bool first;
        using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset,id+".Show"))
        using(var singleton=new Mutex(true,id,out first)){
            if(!first){if(!hidden)wake.Set();return;}
            using(var f=new Dashboard()){
                var handle=f.Handle;
                var registration=ThreadPool.RegisterWaitForSingleObject(wake,delegate{try{f.BeginInvoke((Action)f.OpenWindow);}catch(InvalidOperationException){}},null,Timeout.Infinite,false);
                if(hidden)f.Shown+=delegate{f.Hide();};
                try{Application.Run(f);}finally{registration.Unregister(null);singleton.ReleaseMutex();}
            }
        }
    }
}
public sealed class SwitchOption:CheckBox {
    public SwitchOption(){AutoSize=false;Width=426;Height=34;Cursor=Cursors.Hand;FlatStyle=FlatStyle.Flat;SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer,true);}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var track=Checked?Color.FromArgb(45,160,132):Color.FromArgb(99,119,126);
        int x=Width-43,y=(Height-20)/2;
        using(var b=new SolidBrush(track)){g.FillEllipse(b,x,y,20,20);g.FillRectangle(b,x+10,y,18,20);g.FillEllipse(b,x+18,y,20,20);}
        using(var b=new SolidBrush(Color.White))g.FillEllipse(b,x+(Checked?21:3),y+3,14,14);
        TextRenderer.DrawText(g,Text,Font,new Rectangle(0,0,x-5,Height),ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle,ForeColor,BackColor);
    }
}
}
