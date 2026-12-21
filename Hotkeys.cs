using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;

public sealed class Hotkeys : NativeWindow, IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    readonly Action<int> callback;
    readonly string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumoRecorder","hotkeys.txt");
    readonly bool[] active = new bool[3];
    Keys[] keys = { Keys.Control|Keys.Shift|Keys.F9, Keys.Control|Keys.Shift|Keys.F10, Keys.Control|Keys.Shift|Keys.F8 };
    bool editing;

    public Hotkeys(Action<int> callback)
    {
        this.callback=callback;
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) });
        try {
            string[] lines=File.ReadAllLines(file);
            var saved=new Keys[3];
            for(int i=0;i<3;i++){
                saved[i]=(Keys)int.Parse(lines[i]);
                if(!Valid(saved[i])) throw new FormatException();
            }
            keys=saved;
        } catch(Exception) { }
        Bind(keys);
    }

    static bool Valid(Keys k)
    {
        int code=(int)(k & Keys.KeyCode);
        return (code>=112 && code<=135) ||
            ((k & (Keys.Control|Keys.Alt))!=0 && ((code>=48 && code<=57)||(code>=65 && code<=90)||(code>=96 && code<=105)));
    }

    int Bind(Keys[] values)
    {
        int failed=-1;
        for(int i=0;i<3;i++){
            Keys k=values[i];
            uint mods=0x4000;
            if((k & Keys.Control)!=0) mods|=2;
            if((k & Keys.Shift)!=0) mods|=4;
            if((k & Keys.Alt)!=0) mods|=1;
            active[i]=RegisterHotKey(Handle,i+1,mods,(uint)(k & Keys.KeyCode));
            if(!active[i] && failed<0) failed=i;
        }
        return failed;
    }

    void Clear()
    {
        for(int i=0;i<3;i++) if(active[i]){
            UnregisterHotKey(Handle,i+1);
            active[i]=false;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if(m.Msg==0x312){
            int id=m.WParam.ToInt32()-1;
            if(!editing && id>=0 && id<3 && active[id]) callback(id);
            return;
        }
        base.WndProc(ref m);
    }

    static string Display(Keys k)
    {
        int code=(int)(k & Keys.KeyCode);
        return ((k & Keys.Control)!=0?"Ctrl+":"")+((k & Keys.Alt)!=0?"Alt+":"")+((k & Keys.Shift)!=0?"Shift+":"")+
            (code>=48 && code<=57 ? ((char)code).ToString() : (k & Keys.KeyCode).ToString());
    }

    public string Label(int id){return Display(keys[id])+(active[id]?"":" (занято)");}

    // The editor only returns candidate keys. Bind/register and persist are still
    // owned by Configure; dismissing the window discards the whole draft.
    internal static Form BuildEditor(Keys[] source,Func<Keys[],string> saveDraft)
    {
        var f=new Form();
        LumoToolSkin.Setup(f,"Горячие клавиши",508,407);
        LumoToolSkin.Word(f,"Горячие клавиши",24,43,460,35,19f,LumoToolSkin.TextColor,true);
        LumoToolSkin.Word(f,"Выбери поле и нажми новое сочетание.",25,83,454,23,10f,LumoToolSkin.Muted,false);
        var names=new[]{"Начать или остановить запись","Включить или выключить повторы","Сохранить последние секунды"};
        var draft=(Keys[])source.Clone();
        var rows=LumoToolSkin.Add(f,new Panel{BackColor=LumoToolSkin.Surface},24,120,460,144);
        var hint=LumoToolSkin.Word(f,"Подойдут F1–F24 или Ctrl / Alt с буквой или цифрой. Можно добавить Shift.",25,276,457,48,9.5f,LumoToolSkin.Muted,false);
        string initialHint=hint.Text;
        for(int i=0;i<3;i++){
            int index=i;
            LumoToolSkin.Word(rows,names[i],12,48*i,248,48,10f,LumoToolSkin.TextColor,false);
            var border=LumoToolSkin.Add(rows,new Panel{BackColor=LumoToolSkin.Line},264,8+48*i,183,32);
            var inner=LumoToolSkin.Add(border,new Panel{BackColor=LumoToolSkin.Canvas},1,1,181,30);
            var field=LumoToolSkin.Add(inner,new TextBox{ReadOnly=true,ShortcutsEnabled=false,BorderStyle=BorderStyle.None,
                TextAlign=HorizontalAlignment.Center,BackColor=LumoToolSkin.Canvas,ForeColor=LumoToolSkin.Accent,Text=Display(draft[i]),
                AccessibleName=names[i],Name="Shortcut"+i},4,4,173,22);
            inner.MouseDown+=delegate {field.Focus();};
            field.GotFocus+=delegate {border.BackColor=LumoToolSkin.Accent;field.SelectAll();};
            field.LostFocus+=delegate {border.BackColor=LumoToolSkin.Line;};
            field.KeyDown+=(s,e)=>{
                if(e.KeyCode==Keys.Escape||e.KeyCode==Keys.Tab||e.KeyCode==Keys.Enter)return;
                e.SuppressKeyPress=true;
                if(Valid(e.KeyData)){
                    draft[index]=e.KeyData;
                    field.Text=Display(e.KeyData);
                    field.SelectAll();
                    hint.Text=initialHint;hint.ForeColor=LumoToolSkin.Muted;
                }
            };
        }
        var cancel=LumoToolSkin.Button(f,"Отмена",220,341,110,42,false);
        var save=LumoToolSkin.Button(f,"Сохранить",340,341,144,42,true);
        cancel.DialogResult=DialogResult.Cancel;
        f.CancelButton=cancel;f.AcceptButton=save;
        save.Click+=delegate{
            string error=saveDraft(draft);
            if(!String.IsNullOrEmpty(error)) {hint.Text=error;hint.ForeColor=LumoToolSkin.Accent;return;}
            f.DialogResult=DialogResult.OK;
        };
        return f;
    }

    public void Configure(IWin32Window owner)
    {
        if(editing)return;
        editing=true;
        Clear();
        try {
            using(var form=BuildEditor(keys,delegate(Keys[] draft){
                int failed=Bind(draft);
                if(failed>=0){
                    Clear();
                    return Display(draft[failed])+" уже занято. Выбери другое сочетание.";
                }
                try {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllLines(file,Array.ConvertAll(draft,k=>((int)k).ToString()));
                } catch(Exception ex){
                    Clear();
                    return "Не удалось сохранить: "+ex.Message;
                }
                keys=draft;
                return null;
            })) form.ShowDialog(owner);
        } finally {
            if(!active[0]) Bind(keys);
            editing=false;
        }
    }

    public void Dispose(){Clear();DestroyHandle();}
}

// Chrome shared by the two fixed-size tool windows. Painted locally even on
// Windows 10's light theme; no DWM version or registry settings required.
internal static class LumoToolSkin
{
    internal static readonly Color Canvas = Color.FromArgb(23,22,24);
    internal static readonly Color Surface = Color.FromArgb(35,33,36);
    internal static readonly Color TextColor = Color.FromArgb(244,238,232);
    internal static readonly Color Muted = Color.FromArgb(184,175,173);
    internal static readonly Color Accent = Color.FromArgb(242,186,146);
    internal static readonly Color Line = Color.FromArgb(65,60,62);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wp,IntPtr lp);

    internal static void Setup(Form form,string name,int w,int h) {
        form.Text=name;
        form.StartPosition=FormStartPosition.CenterParent;
        form.FormBorderStyle=FormBorderStyle.None;
        form.MinimizeBox=form.MaximizeBox=false;
        form.ShowInTaskbar=false;
        form.Font=new Font("Segoe UI",10f);
        form.BackColor=Canvas;
        form.ForeColor=TextColor;
        form.AutoScaleDimensions=new SizeF(96,96);
        form.AutoScaleMode=AutoScaleMode.Dpi;
        form.ClientSize=new Size(w,h);
        form.Paint+=delegate(object sender,PaintEventArgs e) {
            using(var pen=new Pen(Line))e.Graphics.DrawRectangle(pen,0,0,form.ClientSize.Width-1,form.ClientSize.Height-1);
        };
        var band=Add(form,new Panel{BackColor=Canvas},1,1,w-2,35);
        var brand=Word(band,"Lumo Screen",17,0,145,35,9f,Muted,true);
        MouseEventHandler drag=delegate(object s,MouseEventArgs e){
            if(e.Button!=MouseButtons.Left)return;
            ReleaseCapture();SendMessage(form.Handle,0xA1,new IntPtr(2),IntPtr.Zero);
        };
        brand.MouseDown+=drag;band.MouseDown+=drag;
        var close=Button(band,"×",w-43,0,40,34,false);
        close.Name="LumoClose";
        close.BackColor=Canvas;close.FlatAppearance.BorderSize=0;
        close.Font=new Font("Segoe UI",13f);
        close.AccessibleName="Закрыть окно";
        close.TabStop=false;
        close.Click+=delegate {form.Close();};
    }
    internal static T Add<T>(Control parent,T c,int x,int y,int w,int h) where T:Control {
        c.SetBounds(x,y,w,h);parent.Controls.Add(c);return c;
    }
    internal static Label Word(Control p,string s,int x,int y,int w,int h,float points,Color color,bool bold) {
        return Add(p,new Label{Text=s,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,
            Font=new Font("Segoe UI",points,bold?FontStyle.Bold:FontStyle.Regular),ForeColor=color,UseMnemonic=false},x,y,w,h);
    }
    internal static Button Button(Control p,string s,int x,int y,int w,int h,bool primary) {
        var b=Add(p,new Button{Text=s,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,
            Font=new Font("Segoe UI",10f,primary?FontStyle.Bold:FontStyle.Regular),
            ForeColor=primary?Canvas:TextColor,BackColor=primary?Accent:Surface,UseVisualStyleBackColor=false},x,y,w,h);
        b.FlatAppearance.BorderSize=primary?0:1;b.FlatAppearance.BorderColor=Line;
        b.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(255,201,158):Color.FromArgb(54,48,50);
        b.FlatAppearance.MouseDownBackColor=primary?Color.FromArgb(220,162,124):Line;
        return b;
    }
}
