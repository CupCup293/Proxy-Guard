using System;
using System.Drawing.Drawing2D;
using System.Drawing;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace ProxyGuard {
sealed class StatusBanner:Panel {
    readonly Image mark;
    public StatusBanner(Image image){mark=image;DoubleBuffered=true;Dock=DockStyle.Top;Height=128;Padding=new Padding(20,15,130,12);Margin=new Padding(0,6,0,14);}
    protected override void OnPaintBackground(PaintEventArgs e){
        if(ClientSize.Width==0||ClientSize.Height==0)return;
        bool light=BackColor.GetBrightness()>.5f;
        var end=light?Color.FromArgb(189,223,214):Color.FromArgb(20,68,62);
        using(var brush=new LinearGradientBrush(ClientRectangle,BackColor,end,0f))e.Graphics.FillRectangle(brush,ClientRectangle);
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        int x=Width-82,y=Height/2;
        using(var pen=new Pen(Color.FromArgb(48,light?Color.DarkCyan:Color.MediumAquamarine),1)){
            for(int r=52;r<=160;r+=21)e.Graphics.DrawEllipse(pen,x-r,y-r,2*r,2*r);
            e.Graphics.DrawLine(pen,x-170,y,x+110,y);
        }
        e.Graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;e.Graphics.DrawImage(mark,x-46,y-46,92,92);
    }
    protected override void Dispose(bool disposing){if(disposing)mark.Dispose();base.Dispose(disposing);}
}
public sealed partial class Dashboard {
    readonly Panel content=new Panel{Dock=DockStyle.Fill};
    readonly ListBox profileList=new ListBox{Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,IntegralHeight=false};
    readonly Label[] values=new Label[3];
    readonly Label updateNote=new Label{AutoSize=true,MaximumSize=new Size(560,0)};
    readonly Button[] nav=new Button[4];
    readonly CheckBox updates=new SwitchOption{Text="Проверять и устанавливать обновления"};
    readonly Timer updateTimer=new Timer{Interval=60000};
    DateTime nextCheck=DateTime.MinValue;bool checking,fetching;Release pending;int page;
    Control[] pages; Label guard; Button launch,pause,end,addProfile; Color signal=Color.IndianRed;
    const string Options=@"Software\Proxy Guard\Preferences";
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern uint RegisterWindowMessage(string msg);
    static readonly uint idleRequest=RegisterWindowMessage("ProxyGuard.UpdateWhenIdle"),identifyRequest=RegisterWindowMessage("ProxyGuard.IdentifyWindow"),exitRequest=RegisterWindowMessage("ProxyGuard.ExitForSetup");
    DateTime retryAfter;
    protected override void WndProc(ref Message msg){
        if(msg.Msg==identifyRequest){msg.Result=new IntPtr(1);return;}
        if(msg.Msg==exitRequest){exitRequested=true;msg.Result=new IntPtr(1);BeginInvoke((Action)Close);return;}
        if(msg.Msg==idleRequest){
            if(Enabled&&!closing&&BrowserMonitor.CanUpdate(BrowserMonitor.Read(),session!=null,desired)){
                try{ReturnAfterUpdate();}catch(Exception e){Log(e.Message);}
                closing=true;msg.Result=new IntPtr(1);BeginInvoke((Action)Close);
            }else msg.Result=IntPtr.Zero;
            return;
        }
        base.WndProc(ref msg);
    }
    static Image Brand(){using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("guard.png"))using(var image=Image.FromStream(s))return new Bitmap(image);}
    static Label Title(string text,int size,string role){return new Label{Text=text,Font=new Font("Segoe UI",size,FontStyle.Bold),Tag=role,AutoSize=true,Anchor=AnchorStyles.Left,Margin=new Padding(0,0,0,8)};}
    static Label Caption(string text){return new Label{Text=text,Tag="muted",AutoSize=true,Margin=new Padding(0,0,0,5)};}
    static FlowLayoutPanel Stack(){return new FlowLayoutPanel{AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Dock=DockStyle.Top,Margin=Padding.Empty};}
    static TableLayoutPanel Sheet(int rows){
        var t=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=rows,Margin=Padding.Empty};
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));for(int i=0;i<rows;i++)t.RowStyles.Add(new RowStyle(i==rows-1?SizeType.Percent:SizeType.AutoSize,i==rows-1?100:0));return t;
    }
    Button ActionButton(string label,Action action,string role){
        var b=new Button{Text=label,Tag=role,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(12,5,12,5),FlatStyle=FlatStyle.Flat,Margin=new Padding(0,0,8,0),Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=0;b.Click+=delegate{try{action();}catch(Exception ex){Log(ex.Message);}};return b;
    }
    static FlowLayoutPanel Actions(){return new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top,Margin=new Padding(0,4,0,12),WrapContents=true};}
    void BuildView(){
        Text="Proxy Guard";Font=new Font("Segoe UI",10);AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(980,696);MinimumSize=new Size(880,680);StartPosition=FormStartPosition.CenterScreen;
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("guard.ico"))Icon=new Icon(s,32,32);
        tray.Icon=Icon;
        var shell=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=1,ColumnCount=2,Margin=Padding.Empty};
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,196));shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));Controls.Add(shell);
        var rail=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=7,ColumnCount=1,Padding=new Padding(16,26,16,22),Margin=Padding.Empty,Tag="rail"};
        for(int i=0;i<7;i++)rail.RowStyles.Add(new RowStyle(i==5?SizeType.Percent:SizeType.AutoSize,i==5?100:0));
        shell.Controls.Add(rail,0,0);content.Padding=new Padding(28,24,28,22);content.Margin=Padding.Empty;shell.Controls.Add(content,1,0);
        var brand=Actions();brand.Margin=new Padding(0,0,0,38);brand.WrapContents=false;
        brand.Controls.Add(new PictureBox{Image=Brand(),SizeMode=PictureBoxSizeMode.Zoom,Size=new Size(32,36),Margin=new Padding(0,0,6,0)});
        var name=Title("Proxy Guard",14,null);name.Margin=new Padding(0,5,0,0);brand.Controls.Add(name);rail.Controls.Add(brand,0,0);
        string[] labels={"Подключение","Профили","Настройки","Журнал"};
        for(int i=0;i<labels.Length;i++){int id=i;nav[i]=ActionButton(labels[i],delegate{Navigate(id);},"nav");nav[i].Dock=DockStyle.Top;nav[i].TextAlign=ContentAlignment.MiddleLeft;nav[i].Margin=new Padding(0,0,0,5);rail.Controls.Add(nav[i],0,i+1);}
        rail.Controls.Add(Caption("Версия "+BuildInfo.Version),0,6);
        var overview=Sheet(6);overview.Controls.Add(Title("Подключение",23,null),0,0);
        var hero=new StatusBanner(Brand()){Tag="card"};var heroText=Stack();heroText.Dock=DockStyle.Fill;hero.Controls.Add(heroText);
        heroText.Controls.Add(Caption("Состояние защиты"));state.Font=new Font("Segoe UI",19,FontStyle.Bold);state.Margin=Padding.Empty;heroText.Controls.Add(state);
        guard=Caption("");guard.Margin=new Padding(0,7,0,0);heroText.Controls.Add(guard);overview.Controls.Add(hero,0,1);
        var metrics=new TableLayoutPanel{ColumnCount=3,RowCount=1,Dock=DockStyle.Top,AutoSize=true,Margin=new Padding(0,0,0,14)};
        string[] names={"Интерфейс VPN","Выходной IP","Задержка"};
        for(int i=0;i<3;i++){
            metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,i==0?40:30));var card=Stack();card.Tag="card";card.Padding=new Padding(12,9,8,10);card.Margin=new Padding(0,0,i==2?0:6,0);
            card.Controls.Add(Caption(names[i]));values[i]=Title("—",11,null);values[i].MaximumSize=new Size(i==0?260:160,0);card.Controls.Add(values[i]);metrics.Controls.Add(card,i,0);
        }
        overview.Controls.Add(metrics,0,2);
        var controls=Stack();controls.Controls.Add(Caption("Профиль подключения"));var row=Actions();profiles.Width=245;row.Controls.Add(profiles);addProfile=ActionButton("Добавить профиль",delegate{Edit(false);},"button");row.Controls.Add(addProfile);controls.Controls.Add(row);
        var bar=Actions();launch=ActionButton("Запустить Firefox",async delegate{desired=true;await UpdateState();},"primary");
        pause=ActionButton("Пауза",delegate{epoch++;desired=false;if(session!=null)session.Pause();Log("Передача приостановлена.");ShowState("Пауза",Color.IndianRed);},"button");
        end=ActionButton("Завершить",delegate{Stop("Сеанс завершён");},"button");bar.Controls.AddRange(new Control[]{launch,pause,end});
        controls.Controls.Add(bar);overview.Controls.Add(controls,0,3);
        overview.Controls.Add(Title("Браузеры",14,null),0,4);
        var browsers=Sheet(3);var pair=new TableLayoutPanel{ColumnCount=2,RowCount=1,AutoSize=true,Dock=DockStyle.Top};
        pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        foreach(var data in new[]{new {Name="Защищённый Firefox",Value=managedValue},new {Name="Обычный Firefox",Value=hostValue}}){
            var card=Stack();card.Tag="card";card.Width=265;card.MinimumSize=new Size(225,0);card.Padding=new Padding(13,8,13,4);card.Margin=new Padding(0,0,8,6);
            card.Controls.Add(Caption(data.Name));card.Controls.Add(data.Value);pair.Controls.Add(card);
        }
        browsers.Controls.Add(pair,0,0);browsers.Controls.Add(activity,0,1);browsers.Controls.Add(updateStatus,0,2);overview.Controls.Add(browsers,0,5);
        var journal=Sheet(2);journal.Controls.Add(Title("Журнал событий",23,null),0,0);events.Tag="card";events.Font=new Font("Segoe UI",10);events.HorizontalScrollbar=true;journal.Controls.Add(events,0,1);
        var library=Sheet(3);library.Controls.Add(Title("Профили",23,null),0,0);var manage=Actions();
        manage.Controls.Add(ActionButton("Добавить",delegate{Edit(false);},"primary"));manage.Controls.Add(ActionButton("Изменить",delegate{Edit(true);},"button"));
        manage.Controls.Add(ActionButton("Удалить",delegate{if(Selected==null||MessageBox.Show(this,"Удалить профиль «"+Selected.Name+"»?","Proxy Guard",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;profiles.Items.Remove(Selected);if(profiles.Items.Count>0)profiles.SelectedIndex=0;Save();SyncProfiles();},"button"));
        library.Controls.Add(manage,0,1);profileList.Tag="card";profileList.SelectedIndexChanged+=delegate{if(profileList.SelectedIndex>=0)profiles.SelectedIndex=profileList.SelectedIndex;};library.Controls.Add(profileList,0,2);
        var settingsPane=new Panel{Dock=DockStyle.Fill,AutoScroll=true};var settings=Stack();settingsPane.Controls.Add(settings);settings.Controls.Add(Title("Настройки",23,null));
        Section(settings,"Фоновая работа",background,loginStart);
        Section(settings,"Защита и уведомления",auto,notices);
        Section(settings,"Оформление",theme);
        Section(settings,"Обновления",updates,cadence);
        settingsPane.ClientSizeChanged+=delegate{
            int width=Math.Max(380,settingsPane.ClientSize.Width-SystemInformation.VerticalScrollBarWidth-8);
            foreach(Control group in settings.Controls)if(Object.Equals(group.Tag,"card")){
                group.MinimumSize=new Size(width,0);
                foreach(Control option in group.Controls)if(option is SwitchOption)option.Width=width-42;
            }
        };
        updateNote.Tag="muted";updateNote.Margin=new Padding(0,8,0,12);settings.Controls.Add(updateNote);
        settings.Controls.Add(ActionButton("Проверить обновления",async delegate{await CheckUpdates(true);},"button"));
        pages=new Control[]{overview,library,settingsPane,journal};foreach(var view in pages)content.Controls.Add(view);
        using(var k=Registry.CurrentUser.OpenSubKey(Options)){theme.Checked=k!=null&&(int)k.GetValue("Light",0)==1;updates.Checked=k==null||(int)k.GetValue("Updates",1)==1;auto.Checked=k!=null&&(int)k.GetValue("Resume",0)==1;}
        theme.CheckedChanged+=delegate{Preference("Light",theme.Checked);PaintTheme();};
        auto.CheckedChanged+=delegate{Preference("Resume",auto.Checked);};updates.CheckedChanged+=delegate{Preference("Updates",updates.Checked);};
        updateNote.Text="Установлена версия "+BuildInfo.Version;Navigate(0);
        Shown+=async delegate{await CheckUpdates(false);updateTimer.Start();};
        updateTimer.Tick+=async delegate{await CheckUpdates(false);};FormClosed+=delegate{updateTimer.Dispose();};
    }
    void Section(Control parent,string heading,params Control[] settings){
        var card=Stack();card.Tag="card";card.Padding=new Padding(16,9,16,9);card.Margin=new Padding(0,3,0,7);
        card.Controls.Add(Title(heading,12,null));foreach(var setting in settings)card.Controls.Add(setting);parent.Controls.Add(card);
    }
    void Preference(string name,bool value){using(var k=Registry.CurrentUser.CreateSubKey(Options))k.SetValue(name,value?1:0);}
    void Navigate(int n){page=n;for(int i=0;i<pages.Length;i++)pages[i].Visible=i==n;pages[n].BringToFront();if(n==1)SyncProfiles();PaintTheme();}
    void SyncProfiles(){profileList.BeginUpdate();profileList.Items.Clear();foreach(Profile p in profiles.Items)profileList.Items.Add(p.Name+"     ·     "+p.Protocol+"     "+p.Address+":"+p.Port);profileList.SelectedIndex=profiles.SelectedIndex;profileList.EndUpdate();}
    void PaintTheme(){
        bool light=theme.Checked;
        Color bg=light?Color.FromArgb(240,245,245):Color.FromArgb(15,24,29);
        Color fg=light?Color.FromArgb(20,43,48):Color.FromArgb(231,243,243);
        ApplyColors(this,bg,fg,light);
        if(nav[page]!=null){nav[page].BackColor=light?Color.FromArgb(195,230,221):Color.FromArgb(35,71,67);nav[page].ForeColor=light?Color.FromArgb(10,80,68):Color.FromArgb(131,241,209);}
        state.ForeColor=light&&signal==Color.Goldenrod?Color.DarkGoldenrod:signal;
    }
    static void ApplyColors(Control c,Color parent,Color fg,bool light){
        var role=c.Tag as string;var bg=parent;
        if(role=="card"||role=="button"||c is ComboBox)bg=light?Color.White:Color.FromArgb(29,43,50);
        if(role=="rail")bg=light?Color.FromArgb(223,234,232):Color.FromArgb(19,33,37);
        if(role=="primary")bg=Color.FromArgb(102,224,188);
        c.BackColor=bg;c.ForeColor=role=="primary"?Color.FromArgb(10,45,39):role=="muted"?(light?Color.FromArgb(69,94,99):Color.FromArgb(164,187,191)):fg;
        foreach(Control child in c.Controls)ApplyColors(child,bg,fg,light);
        if(c is StatusBanner)foreach(Control panel in c.Controls){panel.BackColor=Color.Transparent;foreach(Control child in panel.Controls)child.BackColor=Color.Transparent;}
    }
    async Task CheckUpdates(bool manual){
        if(checking||fetching||closing||!manual&&(!updates.Checked||DateTime.UtcNow<retryAfter||DateTime.UtcNow<nextCheck&&pending==null))return;
        checking=true;
        try{
            if(pending==null||manual){updateNote.Text="Проверяем GitHub Releases…";pending=await Task.Run((Func<Release>)Releases.Check);lastCheck=DateTime.UtcNow;nextCheck=lastCheck.AddHours(Hours);}
            if(closing)return;
            if(pending==null){updateNote.Text="Установлена последняя версия · "+BuildInfo.Version;return;}
            updateNote.Text="Доступна версия "+pending.Number;
            host=BrowserMonitor.Read();if(!BrowserMonitor.CanUpdate(host,session!=null,desired)){updateNote.Text+=" · ждём закрытия Firefox";return;}
            if(!Enabled||!manual&&!updates.Checked)return;
            string setup=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Uninstall.exe");
            if(!File.Exists(setup))throw new IOException("Для обновления требуется установленная копия.");
            fetching=true;
            using(var helper=Process.Start(new ProcessStartInfo(setup,"/fetch"){UseShellExecute=true,Verb="runas"})){
                await Task.Run((Action)helper.WaitForExit);
                if(!closing&&helper.ExitCode!=0)throw new IOException("Обновление не установлено.");
            }
            retryAfter=DateTime.UtcNow.AddMinutes(3);
        }catch(Exception ex){pending=null;nextCheck=DateTime.UtcNow.AddHours(Hours);if(!closing){updateNote.Text="Проверка обновления · "+ex.Message;Log(updateNote.Text);}}
        finally{checking=false;fetching=false;}
    }
}
}
