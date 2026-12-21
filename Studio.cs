using System;
using System.IO;
using System.Drawing;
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
    Color mint=Color.FromArgb(109,240,197), panel=Color.FromArgb(40,44,55), muted=Color.FromArgb(174,184,202);
    Capture cap=new Capture();
    Hotkeys keys;
    NotifyIcon tray=new NotifyIcon();
    Stopwatch watch=new Stopwatch();
    Button rec,buf,clip,choose;
    Label state,time,location,info;
    ComboBox quality,format,fps;
    NumericUpDown seconds;
    string folder,last;
    int mode;
    bool busy;
    const string prefs=@"HKEY_CURRENT_USER\Software\LumoScreen";
    T Add<T>(T c,int x,int y,int w,int h,string t) where T:Control{
        c.SetBounds(x,y,w,h);c.Text=t;c.ForeColor=ForeColor;Controls.Add(c);return c;
    }
    Label Txt(int x,int y,int w,string s,int size=10){
        var l=Add(new Label{AutoEllipsis=true},x,y,w,size*2+9,s);
        l.Font=new Font("Segoe UI",size);l.ForeColor=muted;return l;
    }
    Button Btn(int x,int y,int w,int h,string s,Action action){
        var b=Add(new Button{FlatStyle=FlatStyle.Flat,BackColor=panel,Cursor=Cursors.Hand},x,y,w,h,s);
        b.FlatAppearance.BorderSize=0;b.Click+=delegate{action();};return b;
    }
    int Read(string name,int d,int max){
        object v=Registry.GetValue(prefs,name,d);return v is int && (int)v>=0 && (int)v<=max?(int)v:d;
    }
    ComboBox Pick(int x,int w,string title,int d,params string[] items){
        Txt(x,190,w,title);
        var c=Add(new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,BackColor=panel},x,217,w,32,"");
        c.Items.AddRange(items);c.SelectedIndex=Read(title,d,items.Length-1);
        c.SelectedIndexChanged+=delegate{Registry.SetValue(prefs,title,c.SelectedIndex);};return c;
    }
    Studio(){
        Text="Lumo Screen";Font=new Font("Segoe UI",10);BackColor=Color.FromArgb(19,22,29);ForeColor=Color.WhiteSmoke;
        ClientSize=new Size(650,520);FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
        Txt(26,18,240,"Lumo Screen",18).ForeColor=mint;
        Btn(330,20,155,35,"Горячие клавиши",()=>{keys.Configure(this);Sync();});
        Btn(496,20,128,35,"Сжать видео",()=>{using(var f=new Compress(last,folder))f.ShowDialog(this);});
        state=Txt(27,82,310,"",14);Txt(28,123,340,"Весь рабочий стол   /   Без звука");
        time=Txt(354,78,270,"",30);time.TextAlign=ContentAlignment.MiddleRight;time.ForeColor=ForeColor;
        Add(new Panel{BackColor=panel},26,166,598,1,"");
        quality=Pick(26,195,"Качество",1,"Экономное","Высокое","Максимальное");
        format=Pick(235,111,"Формат",0,"MP4","MKV","MOV");
        fps=Pick(360,100,"Кадры/с",1,"15","30","60");
        Txt(474,190,154,"Буфер, сек.");
        seconds=Add(new NumericUpDown{Minimum=1,Maximum=3600,BackColor=panel},474,217,150,30,"");
        seconds.Value=Math.Max(1,Read("seconds",30,3600));
        seconds.ValueChanged+=delegate{Registry.SetValue(prefs,"seconds",(int)seconds.Value);Sync();};
        rec=Btn(26,272,192,74,"",()=>Run(0));buf=Btn(229,272,192,74,"",()=>Run(1));clip=Btn(432,272,192,74,"",()=>Run(2));
        folder=VideoFiles.InitialFolder(Registry.GetValue(prefs,"folder",null) as string);
        location=Txt(26,378,348,folder);
        choose=Btn(377,372,99,36,"Изменить",()=>{
            using(var f=new FolderBrowserDialog{SelectedPath=folder}){
                if(f.ShowDialog(this)==DialogResult.OK){location.Text=folder=f.SelectedPath;Registry.SetValue(prefs,"folder",folder);}
            }
        });
        Btn(483,372,141,36,"Открыть папку",()=>{try{Directory.CreateDirectory(folder);Process.Start("explorer.exe","\""+folder+"\"");}catch(Exception e){MessageBox.Show(e.Message);}});
        info=Txt(26,433,598,"Включите буфер, чтобы сохранять последние секунды игры или работы.");
        Txt(26,471,590,"Сверните окно для работы в трее. При закрытии запись завершится.",9);
        keys=new Hotkeys(Run);
        tray.Icon=SystemIcons.Application;tray.Visible=true;
        tray.DoubleClick+=delegate{Restore();};
        var menu=new ContextMenuStrip();
        menu.Items.Add("Открыть Lumo",null,delegate{Restore();});
        menu.Items.Add("Запись / Стоп",null,delegate{Run(0);});
        menu.Items.Add("Буфер вкл. / выкл.",null,delegate{Run(1);});
        menu.Items.Add("Сохранить клип",null,delegate{Run(2);});
        menu.Items.Add("Выход",null,delegate{Close();});tray.ContextMenuStrip=menu;
        Resize+=delegate{if(WindowState==FormWindowState.Minimized)Hide();};
        FormClosing+=delegate(object o,FormClosingEventArgs e){
            if(busy){e.Cancel=true;return;}
            keys.Dispose();tray.Dispose();cap.Dispose();
        };
        var timer=new Timer{Interval=300};
        timer.Tick+=delegate{
            time.Text=watch.Elapsed.ToString(@"hh\:mm\:ss");
            if(mode!=0&&!busy&&!cap.Running)Run(mode-1);
        };timer.Start();Sync();
    }
    void Restore(){Show();WindowState=FormWindowState.Normal;Activate();}
    void Sync(){
        state.Text=busy?"Сохранение…":mode==0?"Готово к записи":mode==1?"●  Идёт запись":"●  Буфер включён";
        tray.Text="Lumo • "+state.Text;state.ForeColor=mode==1?Color.Salmon:mint;
        rec.Text=(mode==1?"Остановить":"Начать запись")+"\n"+keys.Label(0);
        buf.Text=(mode==2?"Выключить":"Включить")+" буфер\n"+keys.Label(1);
        clip.Text="Сохранить "+seconds.Value+" с\n"+keys.Label(2);
        rec.BackColor=mode==1?Color.Salmon:mint;rec.ForeColor=BackColor;
        rec.Enabled=!busy&&mode!=2;buf.Enabled=!busy&&mode!=1;clip.Enabled=!busy&&mode==2;
        quality.Enabled=format.Enabled=fps.Enabled=seconds.Enabled=choose.Enabled=mode==0&&!busy;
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
                mode=id+1;watch.Restart();info.Text=id==1?"Буфер заполняется. Сохраните клип до выключения буфера.":"Запись началась";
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
                info.Text=file==null?"Буфер выключен":"Сохранено • "+Path.GetFileName(file);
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
