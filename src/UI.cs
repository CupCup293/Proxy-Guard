using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.Windows.Forms;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Net.NetworkInformation;
using Microsoft.Win32;

namespace ProxyGuard {
public static class Vault {
    public static string Seal(string s){return String.IsNullOrEmpty(s)?"":Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s),null,DataProtectionScope.CurrentUser));}
    public static string Open(string s){return String.IsNullOrEmpty(s)?"":Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s),null,DataProtectionScope.CurrentUser));}
}
public sealed class Editor:Form {
    readonly TextBox name=new TextBox(),addr=new TextBox(),tls=new TextBox(),login=new TextBox(),pass=new TextBox();
    readonly ComboBox proto=new ComboBox(),vpn=new ComboBox();readonly NumericUpDown port=new NumericUpDown();
    public Profile Value;
    public Editor(Profile old){
        Text="Параметры подключения";Font=new Font("Segoe UI",10);ClientSize=new Size(490,400);StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;
        var table=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(18),ColumnCount=2};table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,135));table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));Controls.Add(table);
        proto.DropDownStyle=vpn.DropDownStyle=ComboBoxStyle.DropDownList;proto.Items.AddRange(new[]{"SOCKS5","HTTP","HTTPS"});proto.SelectedIndex=0;
        foreach(var r in Route.Available())vpn.Items.Add(r);if(vpn.Items.Count>0)vpn.SelectedIndex=0;
        port.Minimum=1;port.Maximum=65535;port.Value=1080;pass.UseSystemPasswordChar=true;
        Control[] fields={name,vpn,proto,addr,port,tls,login,pass};string[] labels={"Название","VPN-интерфейс","Протокол","IPv4 прокси","Порт","Имя TLS (SNI)","Логин","Пароль"};
        for(int i=0;i<fields.Length;i++){table.Controls.Add(new Label{Text=labels[i],AutoSize=true,Anchor=AnchorStyles.Left},0,i);fields[i].Dock=DockStyle.Fill;table.Controls.Add(fields[i],1,i);}
        if(old!=null){name.Text=old.Name;proto.SelectedItem=old.Protocol;addr.Text=old.Address;port.Value=old.Port;tls.Text=old.TlsName;login.Text=Vault.Open(old.Login);pass.Text=Vault.Open(old.Secret);
            vpn.SelectedIndex=-1;foreach(Route r in vpn.Items)if(r.Id==old.Adapter)vpn.SelectedItem=r;}
        var save=new Button{Text="Сохранить",AutoSize=true};table.Controls.Add(save,1,8);AcceptButton=save;
        save.Click+=delegate{try{
            var r=vpn.SelectedItem as Route;if(r==null)throw new IOException("Нет поддерживаемого активного VPN-интерфейса.");
            if(String.IsNullOrWhiteSpace(name.Text))throw new IOException("Введите название.");
            var p=new Profile{Name=name.Text.Trim(),Protocol=(string)proto.SelectedItem,Address=addr.Text.Trim(),Port=(int)port.Value,TlsName=tls.Text.Trim(),Adapter=r.Id,Login=Vault.Seal(login.Text),Secret=Vault.Seal(pass.Text)};
            p.Validate();Value=p;DialogResult=DialogResult.OK;
        }catch(Exception e){MessageBox.Show(this,e.Message);}};
    }
}
public sealed class Dashboard:Form {
    readonly ComboBox profiles=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=200};
    readonly Label state=new Label{AutoSize=true,Font=new Font("Segoe UI",17,FontStyle.Bold)}, details=new Label{Dock=DockStyle.Fill,AutoSize=true};
    readonly ListBox events=new ListBox{Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,IntegralHeight=false};
    readonly CheckBox auto=new CheckBox{Text="Автовозобновление",AutoSize=true},theme=new CheckBox{Text="Светлая тема",AutoSize=true};
    readonly NotifyIcon tray=new NotifyIcon{Icon=SystemIcons.Shield,Visible=true,Text="Proxy Guard"};
    readonly string config=Path.Combine(Session.Root,"profiles.json");readonly Timer timer=new Timer{Interval=3000};
    Session session; bool desired,busy,closing; int epoch;string last="",ip="—",vpn="—",latency="—";bool healthy;
    Profile Selected{get{return profiles.SelectedItem as Profile;}}
    [STAThread] public static void Main(){Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new Dashboard());}
    Dashboard(){
        Text="Proxy Guard";Font=new Font("Segoe UI",10);MinimumSize=new Size(720,530);Size=new Size(840,625);StartPosition=FormStartPosition.CenterScreen;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(24),ColumnCount=1,RowCount=7};Controls.Add(layout);
        for(int i=0;i<6;i++)layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.Controls.Add(new Label{Text="Proxy Guard",Font=new Font("Segoe UI",22,FontStyle.Bold),AutoSize=true});
        var choices=Row();layout.Controls.Add(choices);choices.Controls.Add(profiles);Button(choices,"Добавить",delegate{Edit(false);});Button(choices,"Изменить",delegate{Edit(true);});Button(choices,"Удалить",delegate{if(Selected==null)return;if(MessageBox.Show(this,"Удалить выбранный прокси?","Proxy Guard",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;profiles.Items.Remove(Selected);Save();if(profiles.Items.Count>0)profiles.SelectedIndex=0;});
        layout.Controls.Add(state);layout.Controls.Add(details);
        var buttons=Row();layout.Controls.Add(buttons);Button(buttons,"Запустить",async delegate{desired=true;await UpdateState();});Button(buttons,"Пауза",delegate{epoch++;desired=false;if(session!=null)session.Pause();Log("Передача остановлена, вкладки сохранены.");ShowState("Пауза",Color.IndianRed);});Button(buttons,"Завершить",delegate{Stop("Сеанс завершён");});
        var options=Row();layout.Controls.Add(options);options.Controls.Add(auto);options.Controls.Add(theme);layout.Controls.Add(events);
        theme.CheckedChanged+=delegate{PaintTheme();};profiles.SelectedIndexChanged+=delegate{Stop("Профиль выбран");};
        Directory.CreateDirectory(Session.Root);
        if(File.Exists(config))try{foreach(var p in Wire.Parse<List<Profile>>(File.ReadAllBytes(config)))profiles.Items.Add(p);}catch(Exception e){Log("Ошибка чтения профилей: "+e.Message);}
        if(profiles.Items.Count>0)profiles.SelectedIndex=0;PaintTheme();ShowState("Заблокировано",Color.IndianRed);
        timer.Tick+=async delegate{await UpdateState();};timer.Start();
        NetworkChange.NetworkAddressChanged+=Change;SystemEvents.PowerModeChanged+=Power;
        FormClosing+=delegate{closing=true;timer.Stop();NetworkChange.NetworkAddressChanged-=Change;SystemEvents.PowerModeChanged-=Power;Stop("Закрытие");tray.Dispose();};
    }
    FlowLayoutPanel Row(){return new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,Padding=new Padding(0,5,0,5)};}
    void Button(Control row,string label,Action act){var b=new Button{Text=label,AutoSize=true,FlatStyle=FlatStyle.Flat};row.Controls.Add(b);b.Click+=delegate{try{act();}catch(Exception e){Log(e.Message);}};}
    void PaintTheme(){var bg=theme.Checked?Color.WhiteSmoke:Color.FromArgb(27,32,39);var fg=theme.Checked?Color.FromArgb(28,32,40):Color.Gainsboro;Tint(this,bg,fg);state.ForeColor=healthy?Color.SeaGreen:Color.IndianRed;}
    static void Tint(Control c,Color bg,Color fg){c.BackColor=bg;c.ForeColor=fg;foreach(Control child in c.Controls)Tint(child,bg,fg);}
    void Edit(bool change){var old=change?Selected:null;if(change&&old==null)return;using(var dlg=new Editor(old)){Tint(dlg,BackColor,ForeColor);if(dlg.ShowDialog(this)!=DialogResult.OK)return;
        Stop("Изменение профиля");if(old!=null)profiles.Items.Remove(old);profiles.Items.Add(dlg.Value);profiles.SelectedItem=dlg.Value;Save();}}
    void Save(){var tmp=config+"."+Guid.NewGuid().ToString("N");File.WriteAllBytes(tmp,Wire.Json(profiles.Items.Cast<Profile>().ToList()));if(File.Exists(config))File.Replace(tmp,config,null);else File.Move(tmp,config);}
    void Log(string s){if(s==last)return;last=s;events.Items.Insert(0,DateTime.Now.ToString("HH:mm:ss")+"   "+s);if(events.Items.Count>250)events.Items.RemoveAt(250);}
    void ShowState(string s,Color color){state.Text=s;state.ForeColor=color;details.Text="VPN   "+vpn+"\nПрокси   "+(healthy?"проверен":"не подтверждён")+"     •     Выходной IP   "+ip+"     •     Задержка проверки   "+latency+"\nFirefox   "+(session==null?"остановлен":!session.Enabled?"на паузе":session.Ready?"запущен":"запускается")+"     •     Kill Switch   "+(session!=null&&session.Ready?"сеть Sandbox отключена":"доступ закрыт");}
    void Stop(string msg){epoch++;desired=false;Drop();vpn="—";Log(msg);ShowState(msg,Color.IndianRed);}
    void Drop(){if(session!=null){session.Dispose();session=null;}healthy=false;ip=latency="—";}
    void Fault(string reason){bool notify=session!=null&&session.Enabled;epoch++;healthy=false;ip=latency="—";vpn="не подтверждён";if(session!=null){if(session.Live)session.Pause();else Drop();}desired=desired&&auto.Checked;Log(reason);ShowState("Заблокировано",Color.IndianRed);if(notify&&!closing)tray.ShowBalloonTip(4000,"Proxy Guard",reason,ToolTipIcon.Warning);}
    void Change(object o,EventArgs e){DispatchFault("Изменение сети. Требуется повторная проверка.");}
    void Power(object o,PowerModeChangedEventArgs e){DispatchFault("Смена режима питания. Сеанс закрыт.");}
    void DispatchFault(string reason){if(!closing&&IsHandleCreated)try{BeginInvoke((Action)delegate{if(!closing)Fault(reason);});}catch(InvalidOperationException){}}
    async Task UpdateState(){
        var p=Selected;if(busy||closing||p==null)return;busy=true;int version=epoch;
        try{
            if(session!=null&&!session.Live)throw new IOException(session.Failure??"Сеанс остановлен.");
            if(!healthy)ShowState("Проверка соединения",Color.Goldenrod);
            var sw=Stopwatch.StartNew();var result=await Task.Run(delegate{var route=Route.Confirm(p);return new[]{route.ToString(),Client.Probe(p)};});
            if(closing||epoch!=version)return;vpn=result[0];ip=result[1];latency=sw.ElapsedMilliseconds+" мс";healthy=true;
            if(session==null&&desired){session=new Session(p);Log("Запущена среда с отключённым сетевым адаптером.");}
            if(session!=null){session.Verified();if(desired)session.Resume();}ShowState(session==null?"Цепочка проверена":!session.Enabled?"Пауза":session.Ready?"Firefox защищён":"Запуск Firefox",session!=null&&!session.Enabled?Color.IndianRed:session!=null&&!session.Ready?Color.Goldenrod:Color.SeaGreen);
        }catch(Exception e){if(!closing&&epoch==version)Fault(e.Message);}
        finally{busy=false;}
    }
}
}
