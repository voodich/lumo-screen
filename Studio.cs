using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Diagnostics;
using Microsoft.Win32;

class Studio : Form {
    [STAThread] static void Main(){
        bool first;
        using(var mutex=new System.Threading.Mutex(true,"LumoScreenLocal",out first)){
            if(!first){MessageBox.Show("Lumo уже работает. Откройте его из трея.");return;}
            Application.EnableVisualStyles();
            Application.Run(new Studio());
        }
    }
    static readonly Color Canvas=Color.FromArgb(23,22,24), Surface=Color.FromArgb(35,33,36),
        Ink=Color.FromArgb(244,238,232), Muted=Color.FromArgb(184,175,173), Peach=Color.FromArgb(242,186,146),
        Raised=Color.FromArgb(53,49,51), Line=Color.FromArgb(64,58,60), DarkInk=Color.FromArgb(40,29,25);
    readonly Capture cap=new Capture();
    readonly NotifyIcon tray=new NotifyIcon();
    readonly Stopwatch watch=new Stopwatch();
    readonly Timer timer=new Timer{Interval=300};
    readonly ToolTip tips=new ToolTip();
    Hotkeys keys;
    Icon ownIcon;
    Panel home,options,bar;
    LumoButton rec,buf,clip,choose,nav,open;
    Label state,time,location,info,replaySummary;
    LumoChoice quality,format,fps;
    NumericUpDown seconds;
    string folder,last;
    int mode;
    bool busy,settings,standalone;
    const string prefs=@"HKEY_CURRENT_USER\Software\LumoScreen";
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);

    static GraphicsPath Round(RectangleF r,float v){
        v=Math.Min(v,Math.Min(r.Width,r.Height)/2f);var p=new GraphicsPath();
        if(v<=0){p.AddRectangle(r);return p;}
        float d=v*2;p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
    }
    static void Fill(Graphics g,Color col,RectangleF r,float v){using(var p=Round(r,v))using(var br=new SolidBrush(col))g.FillPath(br,p);}
    sealed class Tile:Panel{
        public Tile(){SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);BackColor=Canvas;}
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;Fill(e.Graphics,Surface,new RectangleF(0,0,Width,Height),14*Width/492f);}
    }
    // Draw the two small brand glyphs as vectors, rather than relying on a color-emoji font.
    sealed class Brand:Control{
        public bool Large;
        public Brand(){TabStop=false;SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint,true);}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            int n=Math.Min(Width,Height);var st=g.Save();g.ScaleTransform(n/48f,n/48f);
            if(Large){
                Fill(g,Color.FromArgb(48,41,40),new RectangleF(0,0,48,48),12);
                using(var p=new Pen(Color.FromArgb(188,151,131),1.8f)){
                    using(var s=Round(new RectangleF(9,12,30,22),4))g.DrawPath(p,s);
                    g.DrawLine(p,19,38,29,38);g.DrawLine(p,24,34,24,38);
                }
                using(var b=new SolidBrush(Peach))g.FillEllipse(b,19,18,10,10);
            }else{
                Fill(g,Peach,new RectangleF(1,1,46,46),12);
                using(var p=new Pen(DarkInk,3.8f))using(var s=Round(new RectangleF(10,12,28,23),4))g.DrawPath(p,s);
                using(var b=new SolidBrush(DarkInk))g.FillEllipse(b,20,19,9,9);
            }
            g.Restore(st);
        }
    }
    class LumoButton:Button{
        public Color Face,Letters;
        public string Glyph="";
        public bool On;
        bool hover,held;
        public LumoButton(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;Cursor=Cursors.Hand;SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint,true);}
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=false;held=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseDown(MouseEventArgs e){held=true;Invalidate();base.OnMouseDown(e);}
        protected override void OnMouseUp(MouseEventArgs e){held=false;Invalidate();base.OnMouseUp(e);}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
            float k=Math.Max(.65f,Font.Height/18f);
            Color fc=Enabled?Face:Raised,tc=Enabled?Letters:Muted;
            if(Enabled&&(hover||held)){fc=ControlPaint.Light(fc,held?.08f:.15f);}
            Fill(g,fc,new RectangleF(0,0,Width,Height),Math.Min(10*k,Height/2f));
            var tr=ClientRectangle;
            if(Glyph=="toggle"){
                float ww=42*k,hh=23*k,xx=(Width-ww)/2,yy=(Height-hh)/2;
                Fill(g,Enabled?(On?Peach:Color.FromArgb(95,87,89)):Raised,new RectangleF(xx,yy,ww,hh),hh/2);
                using(var b=new SolidBrush(On?DarkInk:Ink))g.FillEllipse(b,On?xx+ww-hh+3*k:xx+3*k,yy+3*k,hh-6*k,hh-6*k);
            }else if(Glyph=="choice"){
                TextRenderer.DrawText(g,Text,Font,new Rectangle((int)(10*k),0,Width-(int)(36*k),Height),tc,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
                float cx=Width-15*k,cy=Height/2f;
                using(var p=new Pen(tc,1.4f*k)){g.DrawLine(p,cx-3.5f*k,cy-1.6f*k,cx,cy+1.9f*k);g.DrawLine(p,cx,cy+1.9f*k,cx+3.5f*k,cy-1.6f*k);}
            }else if(Glyph=="min"||Glyph=="close"||Glyph=="gear"){
                float cx=Width/2f,cy=Height/2f;
                using(var p=new Pen(tc,1.55f*k)){
                    if(Glyph=="min")g.DrawLine(p,cx-5*k,cy+3*k,cx+5*k,cy+3*k);
                    else if(Glyph=="close"){g.DrawLine(p,cx-5*k,cy-5*k,cx+5*k,cy+5*k);g.DrawLine(p,cx+5*k,cy-5*k,cx-5*k,cy+5*k);}
                    else {float r=6*k;g.DrawEllipse(p,cx-r,cy-r,r*2,r*2);g.DrawEllipse(p,cx-2*k,cy-2*k,4*k,4*k);
                        for(int i=0;i<8;i++){double a=i*Math.PI/4;float x=(float)Math.Cos(a),y=(float)Math.Sin(a);g.DrawLine(p,cx+6*k*x,cy+6*k*y,cx+8*k*x,cy+8*k*y);}}
                }
            }else{
                if(Glyph=="record"||Glyph=="stop"){
                    int d=(int)(10*k);int tw=TextRenderer.MeasureText(g,Text,Font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Width;
                    int gap=(int)(9*k),x=(Width-tw-gap-d)/2,y=(Height-d)/2;
                    using(var b=new SolidBrush(tc)){if(Glyph=="record")g.FillEllipse(b,x,y,d,d);else g.FillRectangle(b,x,y,d,d);}
                    tr=new Rectangle(x+d+gap,0,tw+2,Height);
                }
                TextRenderer.DrawText(g,Text,Font,tr,tc,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
            }
            if(Focused&&ShowFocusCues){var r=ClientRectangle;r.Inflate(-3,-3);ControlPaint.DrawFocusRectangle(g,r,tc,fc);}
        }
    }
    T Put<T>(Control parent,T c,int x,int y,int w,int h,string t) where T:Control{
        c.Bounds=new Rectangle(x,y,w,h);c.Text=t;parent.Controls.Add(c);return c;
    }
    Label Txt(Control parent,int x,int y,int w,int h,string s,float size,Color color,Color bg,bool bold){
        return Put(parent,new Label{AutoSize=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,BackColor=bg,ForeColor=color,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular)},x,y,w,h,s);
    }
    LumoButton Btn(Control parent,int x,int y,int w,int h,string text,Action click,Color face,Color letters,Color bg,bool bold){
        var b=Put(parent,new LumoButton{Face=face,Letters=letters,BackColor=bg,ForeColor=letters,Font=new Font("Segoe UI",10,bold?FontStyle.Bold:FontStyle.Regular)},x,y,w,h,text);
        b.Click+=delegate{click();};return b;
    }
    void Hin(Control c,string name){c.AccessibleName=name;tips.SetToolTip(c,name);}
    void Drag(Control c){c.MouseDown+=delegate(object o,MouseEventArgs e){if(e.Button==MouseButtons.Left){ReleaseCapture();SendMessage(Handle,0xA1,new IntPtr(2),IntPtr.Zero);}};}
    int Read(string name,int d,int max){
        if(!standalone)return d;
        object v=Registry.GetValue(prefs,name,d);return v is int&&(int)v>=0&&(int)v<=max?(int)v:d;
    }
    sealed class LumoChoice:LumoButton{
        public string[] Items;
        public int SelectedIndex{get;private set;}
        public event EventHandler SelectedIndexChanged;
        readonly ContextMenuStrip menu=new ContextMenuStrip{ShowImageMargin=false,BackColor=Raised,ForeColor=Ink,RenderMode=ToolStripRenderMode.System};
        public LumoChoice(){AccessibleRole=AccessibleRole.ComboBox;Glyph="choice";}
        public void Setup(string[] items,int selected){
            Items=items;menu.Font=Font;menu.Renderer=new MenuRenderer();
            for(int i=0;i<items.Length;i++){int index=i;var item=menu.Items.Add(items[i]);item.Click+=delegate{SelectItem(index);};}SelectItem(selected);
        }
        public void SelectItem(int i){
            if(i<0||i>=Items.Length)return;SelectedIndex=i;Text=Items[i];
            menu.Items[i].AccessibleDescription="Выбрано";for(int j=0;j<Items.Length;j++)if(j!=i)menu.Items[j].AccessibleDescription="";
            if(SelectedIndexChanged!=null)SelectedIndexChanged(this,EventArgs.Empty);Invalidate();
        }
        protected override void OnClick(EventArgs e){base.OnClick(e);menu.MinimumSize=new Size(Width,0);menu.Show(this,new Point(0,Height));menu.Items[SelectedIndex].Select();}
        protected override bool ProcessCmdKey(ref Message m,Keys k){
            if(k==Keys.Left||k==Keys.Right||k==Keys.Home||k==Keys.End){SelectItem(k==Keys.Home?0:k==Keys.End?Items.Length-1:Math.Max(0,Math.Min(Items.Length-1,SelectedIndex+(k==Keys.Right?1:-1))));return true;}
            if(k==Keys.Up||k==Keys.Down||k==(Keys.Alt|Keys.Down)){PerformClick();return true;}return base.ProcessCmdKey(ref m,k);}
        protected override void Dispose(bool disposing){if(disposing)menu.Dispose();base.Dispose(disposing);}
        sealed class MenuRenderer:ToolStripProfessionalRenderer{
            public MenuRenderer():base(new MenuPalette()){RoundedEdges=false;}
        }
        sealed class MenuPalette:ProfessionalColorTable{
            public override Color ToolStripDropDownBackground{get{return Raised;}}
            public override Color MenuItemSelected{get{return Color.FromArgb(78,66,61);}}
            public override Color MenuItemBorder{get{return Peach;}}
            public override Color MenuBorder{get{return Line;}}
        }
    }
    LumoChoice Pick(Control p,int x,int y,int w,string key,string title,int d,params string[] items){
        Txt(p,x,y,w,21,title,10,Muted,Surface,false);
        var c=Put(p,new LumoChoice{Face=Raised,Letters=Ink,BackColor=Surface,ForeColor=Ink,AccessibleName=title,Font=new Font("Segoe UI",10)},x,y+27,w,30,"");
        c.Setup(items,Read(key,d,items.Length-1));
        c.SelectedIndexChanged+=delegate{if(standalone)Registry.SetValue(prefs,key,c.SelectedIndex);};return c;
    }

    Studio():this(true){}
    // Isolated UI preview: no hotkey registration, file creation, tray icon, or capture in test mode.
    internal Studio(bool live){
        standalone=live;SuspendLayout();AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
        Text="Lumo Screen";Font=new Font("Segoe UI",10);BackColor=Canvas;ForeColor=Ink;
        ClientSize=new Size(540,447);FormBorderStyle=FormBorderStyle.None;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
        if(live){try{ownIcon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);if(ownIcon!=null)Icon=ownIcon;}catch(ArgumentException){}}
        bar=Put(this,new Panel{BackColor=Canvas},1,1,538,48,"");Drag(bar);
        var sig=Put(bar,new Brand{BackColor=Canvas},21,11,26,26,"");Drag(sig);
        Drag(Txt(bar,57,6,244,34,"Lumo Screen",11,Ink,Canvas,true));
        nav=Btn(bar,415,6,34,34,"",()=>SetPage(!settings),Canvas,Muted,Canvas,false);nav.Glyph="gear";Hin(nav,"Настройки");
        var min=Btn(bar,456,6,33,34,"",()=>{WindowState=FormWindowState.Minimized;},Canvas,Muted,Canvas,false);min.Glyph="min";Hin(min,"Свернуть в трей");
        var close=Btn(bar,492,6,34,34,"",()=>Close(),Canvas,Muted,Canvas,false);close.Glyph="close";Hin(close,"Закрыть");
        home=Put(this,new Panel{BackColor=Canvas},1,49,538,397,"");
        options=Put(this,new Panel{BackColor=Canvas,Visible=false},1,49,538,397,"");
        var card=Put(home,new Tile(),23,9,492,167,"");
        state=Txt(card,19,16,287,40,"Запись экрана",21,Ink,Surface,true);
        Txt(card,21,59,335,23,"Весь экран  ·  Без звука",10,Muted,Surface,false);
        Put(card,new Brand{BackColor=Surface,Large=true},415,18,48,48,"");
        rec=Btn(card,20,100,226,47,"Начать запись",()=>Run(0),Peach,DarkInk,Surface,true);rec.Glyph="record";
        time=Txt(card,265,105,196,37,"00:00:00",14,Muted,Surface,false);time.TextAlign=ContentAlignment.MiddleRight;
        var replay=Put(home,new Tile(),23,187,492,66,"");
        Txt(replay,19,6,226,27,"Повторы",12,Ink,Surface,true);
        replaySummary=Txt(replay,20,34,254,21,"",9,Muted,Surface,false);
        clip=Btn(replay,277,15,134,36,"Сохранить клип",()=>Run(2),Raised,Ink,Surface,false);
        buf=Btn(replay,421,12,52,42,"",()=>Run(1),Surface,Ink,Surface,false);buf.Glyph="toggle";buf.AccessibleRole=AccessibleRole.CheckButton;
        var files=Put(home,new Tile(),23,264,492,62,"");
        Txt(files,19,5,222,21,"Папка для видео",9,Muted,Surface,false);
        location=Txt(files,19,26,324,26,"",11,Ink,Surface,true);
        open=Btn(files,365,13,108,36,"Открыть",OpenFolder,Raised,Ink,Surface,false);Hin(open,"Открыть папку с видео");
        info=Txt(home,25,343,333,32,"",9,Muted,Canvas,false);info.AccessibleName="Состояние записи";
        Btn(home,379,341,136,35,"Сжать видео",()=>{using(var f=new Compress(last,folder))f.ShowDialog(this);},Canvas,Muted,Canvas,false);
        var back=Btn(options,23,10,90,32,"‹  Назад",()=>SetPage(false),Raised,Ink,Canvas,false);Hin(back,"Назад к записи");
        Txt(options,125,4,363,43,"Настройки",20,Ink,Canvas,true);
        var config=Put(options,new Tile(),23,54,492,178,"");
        quality=Pick(config,18,14,214,"Качество","Качество",1,"Экономное","Высокое","Максимальное");
        format=Pick(config,256,14,215,"Формат","Формат видео",0,"MP4","MKV","MOV");
        fps=Pick(config,18,92,214,"Кадры/с","Кадры в секунду",1,"15","30","60");
        Txt(config,256,92,218,21,"Длина повтора, сек.",10,Muted,Surface,false);
        var secField=Put(config,new Panel{BackColor=Raised},256,119,215,30,"");
        seconds=Put(secField,new NumericUpDown{Minimum=1,Maximum=3600,BackColor=Raised,ForeColor=Ink,BorderStyle=BorderStyle.None,AccessibleName="Длина повтора в секундах"},8,4,125,23,"");
        foreach(Control child in seconds.Controls)if(!(child is TextBox))child.Visible=false;
        var minus=Btn(secField,142,1,32,28,"−",()=>{if(seconds.Enabled&&seconds.Value>seconds.Minimum)seconds.Value-=1;},Raised,Ink,Raised,false);
        var plus=Btn(secField,178,1,32,28,"+",()=>{if(seconds.Enabled&&seconds.Value<seconds.Maximum)seconds.Value+=1;},Raised,Ink,Raised,false);
        Hin(minus,"Уменьшить длину повтора");Hin(plus,"Увеличить длину повтора");
        seconds.EnabledChanged+=delegate{minus.Enabled=plus.Enabled=seconds.Enabled;};
        seconds.Value=Math.Max(1,Read("seconds",30,3600));
        seconds.ValueChanged+=delegate{if(standalone)Registry.SetValue(prefs,"seconds",(int)seconds.Value);Sync();};
        var extra=Put(options,new Tile(),23,243,492,97,"");
        Txt(extra,18,12,230,30,"Папка для видео",10,Ink,Surface,false);
        choose=Btn(extra,266,10,205,34,"Выбрать папку…",ChooseFolder,Raised,Ink,Surface,false);
        Txt(extra,18,53,230,30,"Горячие клавиши",10,Ink,Surface,false);
        Btn(extra,266,53,205,33,"Настроить клавиши…",()=>{if(keys!=null)keys.Configure(this);Sync();},Raised,Ink,Surface,false);
        Txt(options,25,347,474,34,"Выбор имени и места сохранения доступен перед записью.",9,Muted,Canvas,false);
        folder=live?VideoFiles.InitialFolder(Registry.GetValue(prefs,"folder",null) as string):Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"Lumo Screen");
        SetLocation();
        if(live){
            keys=new Hotkeys(Run);tray.Icon=ownIcon??SystemIcons.Application;tray.Visible=true;
            tray.DoubleClick+=delegate{Restore();};
            var menu=new ContextMenuStrip();menu.Items.Add("Открыть Lumo",null,delegate{Restore();});
            menu.Items.Add("Запись / Стоп",null,delegate{Run(0);});menu.Items.Add("Повторы вкл. / выкл.",null,delegate{Run(1);});
            menu.Items.Add("Сохранить клип",null,delegate{Run(2);});menu.Items.Add("Выход",null,delegate{Close();});tray.ContextMenuStrip=menu;
        }
        Resize+=delegate{if(standalone&&WindowState==FormWindowState.Minimized)Hide();};
        FormClosing+=delegate(object o,FormClosingEventArgs e){
            if(busy){e.Cancel=true;return;}
            if(mode!=0&&e.CloseReason==CloseReason.UserClosing&&MessageBox.Show(this,mode==1?"Остановить и сохранить запись перед выходом?":"Выключить повторы и выйти? Несохранённый фрагмент будет потерян.","Lumo Screen",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK){e.Cancel=true;return;}
        };
        timer.Tick+=delegate{time.Text=watch.Elapsed.ToString(@"hh\:mm\:ss");if(mode!=0&&!busy&&!cap.Running)Run(mode-1);};
        if(live)timer.Start();Sync();ResumeLayout(false);
    }
    protected override bool ShowWithoutActivation { get { return !standalone; } }
    protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);using(var p=new Pen(Line))e.Graphics.DrawRectangle(p,0,0,ClientSize.Width-1,ClientSize.Height-1);}
    protected override void Dispose(bool disposing){
        if(disposing){timer.Dispose();tips.Dispose();if(keys!=null){keys.Dispose();keys=null;}
            var menu=tray.ContextMenuStrip;tray.Dispose();if(menu!=null)menu.Dispose();cap.Dispose();if(ownIcon!=null){ownIcon.Dispose();ownIcon=null;}}
        base.Dispose(disposing);
    }
    void SetPage(bool prefsOpen){settings=prefsOpen;options.Visible=settings;home.Visible=!settings;
        Hin(nav,settings?"Назад к записи":"Настройки");nav.Face=settings?Raised:Canvas;nav.Invalidate();
        if(settings)options.SelectNextControl(null,true,true,true,true);else rec.Focus();}
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData){if(keyData==Keys.Escape&&settings){SetPage(false);return true;}return base.ProcessCmdKey(ref msg,keyData);}
    void SetLocation(){
        var v=Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        var display=folder;
        if(!String.IsNullOrEmpty(v)){
            var root=v.TrimEnd(Path.DirectorySeparatorChar);
            if(String.Equals(folder,root,StringComparison.OrdinalIgnoreCase))display="Видео";
            else if(folder.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))display="Видео / "+folder.Substring(root.Length+1).Replace("\\"," / ");
        }
        location.Text=display;location.AccessibleName="Папка для видео: "+folder;tips.SetToolTip(location,folder);tips.SetToolTip(open,folder);
    }
    void ChooseFolder(){using(var f=new FolderBrowserDialog{SelectedPath=folder,Description="Папка для новых видео"}){
        if(f.ShowDialog(this)==DialogResult.OK){folder=f.SelectedPath;if(standalone)Registry.SetValue(prefs,"folder",folder);SetLocation();}}}
    void OpenFolder(){try{Directory.CreateDirectory(folder);Process.Start("explorer.exe","\""+folder+"\"");}catch(Exception e){MessageBox.Show(this,e.Message,"Lumo Screen");}}
    void Restore(){Show();WindowState=FormWindowState.Normal;Activate();}
    void Sync(){
        state.Text=busy?"Сохранение…":mode==0?"Запись экрана":mode==1?"Идёт запись":"Повторы включены";
        tray.Text="Lumo • "+state.Text;time.ForeColor=mode==1?Peach:Muted;
        rec.Text=mode==1?"Остановить запись":"Начать запись";rec.Glyph=mode==1?"stop":"record";rec.Invalidate();
        rec.Enabled=!busy&&mode!=2;buf.Enabled=!busy&&mode!=1;buf.On=mode==2;buf.Invalidate();
        string hint=mode==2?"Выключить повторы":"Включить повторы";Hin(buf,hint);buf.Text=hint;
        replaySummary.Text=(mode==2?"Включены":"Выключены")+"  ·  "+seconds.Value+" сек.";
        clip.Visible=mode==2;clip.Enabled=!busy&&mode==2;clip.AccessibleName="Сохранить последние "+seconds.Value+" с";
        quality.Enabled=format.Enabled=fps.Enabled=seconds.Enabled=choose.Enabled=mode==0&&!busy;
        if(keys!=null){tips.SetToolTip(rec,rec.Text+" ("+keys.Label(0)+")");tips.SetToolTip(buf,hint+" ("+keys.Label(1)+")");tips.SetToolTip(clip,clip.AccessibleName+" ("+keys.Label(2)+")");}
    }
    string SaveAs(string title,string prefix){
        // A hotkey from the tray must surface the picker without leaving Studio on the desktop.
        bool wasHidden=!Visible;
        if(wasHidden)Restore();
        try{return VideoFiles.Choose(this,title,folder,prefix+DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff"),format.Text.ToLowerInvariant());}
        finally{if(wasHidden){WindowState=FormWindowState.Minimized;Hide();}}
    }
    async void Run(int id){
        if(busy||!Enabled||(id==2?mode!=2:mode!=0&&mode!=id+1))return;
        try{
            if(mode==0){
                string dest=null;
                if(id==0){
                    busy=true;
                    dest=SaveAs("Куда сохранить запись?","Screen_");
                    if(dest==null)return;
                }
                cap.Start(folder,format.Text.ToLowerInvariant(),new[]{29,21,15}[quality.SelectedIndex],int.Parse(fps.Text),id==1,(int)seconds.Value,dest);
                mode=id+1;watch.Restart();info.Text=id==1?"Повторы включены. Теперь можно сохранить клип.":"Запись началась";
            }else{
                busy=true;Sync();string file;
                if(id==2){
                    cap.BookmarkClip();
                    try{
                        string dest=SaveAs("Куда сохранить клип?","Clip_");
                        if(dest==null)return;
                        file=await cap.ClipAsync(dest);
                    }finally{cap.ReleaseClip();}
                }
                else{mode=0;watch.Reset();file=await cap.StopAsync();}
                if(file!=null)last=file;
                info.Text=file==null?"Повторы выключены":"Сохранено • "+Path.GetFileName(file);
            }
            if(!Visible)tray.ShowBalloonTip(2000,"Lumo",info.Text,ToolTipIcon.Info);
        }catch(Exception e){Restore();info.Text="Ошибка";MessageBox.Show(this,e.Message,"Lumo");}
        finally{busy=false;Sync();}
    }
}

internal static class VideoFiles {
    internal static string InitialFolder(string custom){
        return InitialFolder(custom,Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    }
    internal static string InitialFolder(string custom,string videos,string profile,string appData){
        string[] candidates={custom,String.IsNullOrEmpty(videos)?null:Path.Combine(videos,"Lumo Screen"),
            String.IsNullOrEmpty(profile)?null:Path.Combine(profile,"Videos","Lumo Screen"),
            String.IsNullOrEmpty(appData)?null:Path.Combine(appData,"Lumo Screen","Videos")};
        foreach(string path in candidates){
            if(String.IsNullOrWhiteSpace(path))continue;
            try{if(Path.IsPathRooted(path))return Directory.CreateDirectory(path).FullName;}
            catch(IOException){} catch(UnauthorizedAccessException){} catch(ArgumentException){} catch(NotSupportedException){}
        }
        // Keep the application usable: the picker can still select any writable directory.
        return String.IsNullOrEmpty(profile)?Environment.CurrentDirectory:profile;
    }
    internal static string NewTarget(string path,string ext){
        string full=Path.GetFullPath(path);
        if(!String.Equals(Path.GetExtension(full),"."+ext,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Выберите имя с расширением ."+ext+".");
        if(!Directory.Exists(Path.GetDirectoryName(full)))throw new DirectoryNotFoundException("Эта папка не найдена.");
        if(File.Exists(full)||Directory.Exists(full))throw new IOException("Файл с таким именем уже существует. Выберите другое имя, чтобы не потерять видео.");
        return full;
    }
    internal static string Choose(IWin32Window owner,string title,string folder,string basename,string ext){
        return Choose(owner,title,folder,basename,ext,d=>d.ShowDialog(owner));
    }
    internal static string Choose(IWin32Window owner,string title,string folder,string basename,string ext,Func<SaveFileDialog,DialogResult> show){
        using(var d=new SaveFileDialog {Title=title,InitialDirectory=folder,FileName=basename+"."+ext,
            DefaultExt=ext,Filter=ext.ToUpperInvariant()+" (*."+ext+")|*."+ext,AddExtension=true,
            OverwritePrompt=false,RestoreDirectory=true,CheckPathExists=true,ValidateNames=true}){
            d.FileOk+=delegate(object o,System.ComponentModel.CancelEventArgs e){
                try{NewTarget(d.FileName,ext);}
                catch(Exception ex){e.Cancel=true;MessageBox.Show(owner,ex.Message,"Lumo Screen",MessageBoxButtons.OK,MessageBoxIcon.Information);}
            };
            return show(d)==DialogResult.OK?NewTarget(d.FileName,ext):null;
        }
    }
}
