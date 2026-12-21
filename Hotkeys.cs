using System;
using System.IO;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Runtime.InteropServices;

public sealed class Hotkeys : NativeWindow, IDisposable
{
    const int WmHotkey=0x312, WmInput=0xFF;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterRawInputDevices(ref RawDevice device,uint count,uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr handle,uint command,ref RawInputPacket input,ref uint size,uint headerSize);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    readonly Action<int> callback;
    readonly string file;
    readonly bool[] active = new bool[3], regular = new bool[3];
    readonly BareKeyFilter bare = new BareKeyFilter();
    Keys[] requested = { Keys.Control|Keys.Shift|Keys.F9, Keys.Control|Keys.Shift|Keys.F10, Keys.Control|Keys.Shift|Keys.F8 };
    Keys[] keys;
    bool editing, configured, rawRegistered;

    public Hotkeys(Action<int> callback) : this(callback,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumoRecorder","hotkeys.txt")) {}
    internal Hotkeys(Action<int> callback,string settingsFile)
    {
        this.callback=callback;
        file=settingsFile;
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) });
        try {
            string[] lines=File.ReadAllLines(file);
            var saved=new Keys[3];
            for(int i=0;i<3;i++){
                saved[i]=(Keys)int.Parse(lines[i]);
                if(!Valid(saved[i])) throw new FormatException();
            }
            requested=saved;
            configured=true;
        } catch(Exception) { }
        BindCurrent();
    }

    internal static bool IsBare(Keys k){
        int n=(int)k;return (n>=48&&n<=57)||(n>=65&&n<=90);
    }
    internal static bool Valid(Keys k)
    {
        const Keys modifiers=Keys.Control|Keys.Shift|Keys.Alt;
        if((k & ~(Keys.KeyCode|modifiers))!=0) return false;
        int code=(int)(k & Keys.KeyCode);
        return (code>=112 && code<=135) || IsBare(k) ||
            ((k & (Keys.Control|Keys.Alt))!=0 && (IsBare(k & Keys.KeyCode)||(code>=96 && code<=105)));
    }
    public bool IsBareActive(int id) { return id>=0 && id<active.Length && active[id] && IsBare(keys[id]); }

    [StructLayout(LayoutKind.Sequential)] internal struct RawDevice {
        internal ushort Page, Usage;
        internal uint Flags;
        internal IntPtr Target;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct RawInputHeader {
        internal uint Type, Size;
        internal IntPtr Device, WParam;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct RawInputPacket {
        internal RawInputHeader Header;
        internal ushort ScanCode, Flags, Reserved, VirtualKey;
        internal uint Message, ExtraInfo;
    }
    internal static RawDevice RawRegistration(IntPtr target,bool remove) {
        // No RIDEV_NOLEGACY or hook: the focused application still receives its key.
        return new RawDevice{Page=1,Usage=6,Flags=remove?1u:0x100u,Target=remove?IntPtr.Zero:target};
    }
    internal sealed class BareKeyFilter {
        int modifiers;
        readonly bool[] held=new bool[3];
        internal void Reset(){modifiers=0;Array.Clear(held,0,held.Length);}
        internal int Feed(Keys code,ushort flags,bool right,bool osModifier,Keys[] keys,bool[] active) {
            bool up=(flags&1)!=0;
            int modifier=0;
            switch(code){
                case Keys.ShiftKey: modifier=right?2:1;break;
                case Keys.LShiftKey:modifier=1;break;case Keys.RShiftKey:modifier=2;break;
                case Keys.ControlKey:modifier=right?8:4;break;
                case Keys.LControlKey:modifier=4;break;case Keys.RControlKey:modifier=8;break;
                case Keys.Menu:modifier=right?32:16;break;
                case Keys.LMenu:modifier=16;break;case Keys.RMenu:modifier=32;break;
                case Keys.LWin:modifier=64;break;case Keys.RWin:modifier=128;break;
            }
            if(modifier!=0) { if(up)modifiers &= ~modifier;else modifiers |= modifier; return -1; }
            for(int i=0;i<keys.Length;i++) if(active[i] && keys[i]==code && IsBare(code)) {
                bool wasHeld=held[i];held[i]=!up;
                return !up&&!wasHeld&&modifiers==0&&!osModifier?i:-1;
            }
            return -1;
        }
    }

    static uint Modifiers(Keys k){
        uint mods=0;
        if((k & Keys.Control)!=0) mods|=2;
        if((k & Keys.Shift)!=0) mods|=4;
        if((k & Keys.Alt)!=0) mods|=1;
        return mods;
    }
    bool TryRegister(int i, Keys k)
    {
        if(IsBare(k)){
            if(!rawRegistered){
                var raw=RawRegistration(Handle,false);
                rawRegistered=RegisterRawInputDevices(ref raw,1,(uint)Marshal.SizeOf(typeof(RawDevice)));
            }
            return rawRegistered;
        }
        regular[i]=RegisterHotKey(Handle,i+1,0x4000|Modifiers(k),(uint)(k & Keys.KeyCode));
        return regular[i];
    }

    // Try unchanged defaults first, then alternate shortcuts only for contested defaults.
    internal static Keys[] BindStartup(Keys[] wanted,bool userConfigured,Func<int,Keys,bool> tryBind,bool[] bound)
    {
        var effective=(Keys[])wanted.Clone();
        var used=new HashSet<Keys>();
        for(int i=0;i<effective.Length;i++) bound[i]=used.Add(effective[i])&&tryBind(i,effective[i]);
        if(userConfigured)return effective;
        for(int i=0;i<effective.Length;i++){
            if(bound[i])continue;
            var alternate=wanted[i]|Keys.Alt;
            if(used.Add(alternate)&&tryBind(i,alternate)){effective[i]=alternate;bound[i]=true;}
        }
        return effective;
    }

    void BindCurrent(){keys=BindStartup(requested,configured,TryRegister,active);}

    void Clear()
    {
        if(rawRegistered){
            var raw=RawRegistration(Handle,true);
            RegisterRawInputDevices(ref raw,1,(uint)Marshal.SizeOf(typeof(RawDevice)));
            rawRegistered=false;
        }
        bare.Reset();
        for(int i=0;i<3;i++){
            if(regular[i]) UnregisterHotKey(Handle,i+1);
            regular[i]=active[i]=false;
        }
    }
    static bool Down(int key){return GetAsyncKeyState(key)<0;}
    int ReadRaw(IntPtr h)
    {
        var data=new RawInputPacket();
        uint size=(uint)Marshal.SizeOf(typeof(RawInputPacket));
        if(GetRawInputData(h,0x10000003,ref data,ref size,(uint)Marshal.SizeOf(typeof(RawInputHeader)))!=size || data.Header.Type!=1)return -1;
        var k=(Keys)data.VirtualKey;
        bool matched=false;
        for(int i=0;i<keys.Length;i++) if(IsBareActive(i)&&keys[i]==k) {matched=true;break;}
        bool modifierHeld=matched&&(Down(0x10)||Down(0x11)||Down(0x12)||Down(0x5B)||Down(0x5C));
        return bare.Feed(k,data.Flags,k==Keys.ShiftKey?data.ScanCode==0x36:(data.Flags&2)!=0,modifierHeld,keys,active);
    }
    protected override void WndProc(ref Message m)
    {
        if(m.Msg==WmInput){
            int id=!editing&&rawRegistered?ReadRaw(m.LParam):-1;
            // Windows requires default handling of foreground WM_INPUT to free its packet.
            base.WndProc(ref m);
            m.Result=IntPtr.Zero;
            if(id>=0) callback(id);
            return;
        }
        if(m.Msg==WmHotkey){
            int id=m.WParam.ToInt32()-1;
            uint pair=unchecked((uint)m.LParam.ToInt64());
            if(!editing && id>=0 && id<3 && regular[id] &&
                (pair&7)==Modifiers(keys[id]) && (pair>>16)==(uint)(keys[id]&Keys.KeyCode)) callback(id);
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

    public string Label(int id){return Display(keys[id])+(active[id]?"":" (не зарегистрировано)");}
    public bool HasRegistrationWarning{
        get{for(int i=0;i<active.Length;i++)if(!active[i]||keys[i]!=requested[i])return true;return false;}
    }

    sealed class KeyField : TextBox {
        internal Func<Keys,bool> TakeCommand;
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
            return (TakeCommand!=null && TakeCommand(keyData)) || base.ProcessCmdKey(ref msg,keyData);
        }
    }

    // All changes are local to the dialog until the final Save button succeeds.
    internal static Form BuildEditor(Keys[] source,Func<Keys[],string> saveDraft)
    {
        var f=new Form();
        LumoToolSkin.Setup(f,"Горячие клавиши",508,423);
        LumoToolSkin.Word(f,"Горячие клавиши",24,43,460,35,19f,LumoToolSkin.TextColor,true);
        LumoToolSkin.Word(f,"Нажми поле, затем клавишу или сочетание.",25,83,454,23,10f,LumoToolSkin.Muted,false);
        var names=new[]{"Начать или остановить запись","Включить или выключить повторы","Сохранить последние секунды"};
        var draft=(Keys[])source.Clone();
        var rows=LumoToolSkin.Add(f,new Panel{BackColor=LumoToolSkin.Surface},24,120,460,144);
        var question=LumoToolSkin.Word(f,"Буквы и цифры без Ctrl/Alt могут сработать при вводе текста.",25,272,448,65,9.5f,LumoToolSkin.Muted,false);
        question.Name="ShortcutQuestion";
        string initialHint=question.Text;
        var yes=LumoToolSkin.Button(f,"Да",350,286,62,34,true);
        var no=LumoToolSkin.Button(f,"Нет",420,286,64,34,false);
        yes.Name="ShortcutYes"; no.Name="ShortcutNo";
        var cancel=LumoToolSkin.Button(f,"Отмена",220,356,110,42,false);
        var save=LumoToolSkin.Button(f,"Сохранить",340,356,144,42,true);
        cancel.DialogResult=DialogResult.Cancel;
        f.CancelButton=cancel; f.AcceptButton=save;
        var fields=new KeyField[3];
        var borders=new Panel[3];
        int listening=-1,pending=-1;
        Keys candidate=Keys.None;

        Action<string,bool> render=delegate(string hint,bool highlight) {
            for(int n=0;n<fields.Length;n++){
                fields[n].Text=n==listening?"Нажми клавишу…":Display(n==pending?candidate:draft[n]);
                borders[n].BackColor=(n==listening||n==pending||fields[n].Focused)?LumoToolSkin.Accent:LumoToolSkin.Line;
            }
            question.Text=hint;
            question.Width=pending<0?448:315;
            question.ForeColor=highlight?LumoToolSkin.Accent:LumoToolSkin.Muted;
            yes.Visible=no.Visible=pending>=0;
            save.Enabled=listening<0&&pending<0;
        };
        Action<int> begin=delegate(int i) {
            listening=i;pending=-1;candidate=Keys.None;
            render("Нажми клавишу или сочетание. Esc отменит выбор.",false);
        };
        Func<int,Keys,bool> take=delegate(int i,Keys k) {
            var code=k&Keys.KeyCode;
            if(pending>=0){
                if(code==Keys.Escape){pending=-1;candidate=Keys.None;render(initialHint,false);return true;}
                return code!=Keys.Tab;
            }
            if(listening!=i) {
                if(code==Keys.Enter||code==Keys.Space){begin(i);return true;}
                return false;
            }
            if(code==Keys.Escape){listening=-1;render(initialHint,false);return true;}
            if(code==Keys.Tab)return false;
            if(code==Keys.ControlKey||code==Keys.ShiftKey||code==Keys.Menu||
                code==Keys.LControlKey||code==Keys.RControlKey||code==Keys.LShiftKey||
                code==Keys.RShiftKey||code==Keys.LMenu||code==Keys.RMenu||code==Keys.LWin||code==Keys.RWin) return true;
            if(!Valid(k)){
                render("Подойдут буква, цифра, F1–F24 или Ctrl/Alt с буквой или цифрой.",true);
                return true;
            }
            for(int n=0;n<draft.Length;n++) if(n!=i && draft[n]==k){
                render(Display(k)+" уже назначена. Нажми другую клавишу.",true);
                return true;
            }
            candidate=k;pending=i;listening=-1;
            render("Назначить "+Display(k)+"?",true);
            return true;
        };

        for(int i=0;i<3;i++){
            int index=i;
            LumoToolSkin.Word(rows,names[i],12,48*i,248,48,10f,LumoToolSkin.TextColor,false);
            var border=borders[i]=LumoToolSkin.Add(rows,new Panel{BackColor=LumoToolSkin.Line},264,8+48*i,183,32);
            var inner=LumoToolSkin.Add(border,new Panel{BackColor=LumoToolSkin.Canvas},1,1,181,30);
            var field=fields[i]=LumoToolSkin.Add(inner,new KeyField{ReadOnly=true,ShortcutsEnabled=false,BorderStyle=BorderStyle.None,
                TextAlign=HorizontalAlignment.Center,BackColor=LumoToolSkin.Canvas,ForeColor=LumoToolSkin.Accent,Text=Display(draft[i]),
                AccessibleName=names[i],Name="Shortcut"+i},4,4,173,22);
            field.Cursor=Cursors.Hand;
            inner.MouseDown+=delegate(object s,MouseEventArgs e) {if(e.Button==MouseButtons.Left){field.Focus();begin(index);}};
            field.MouseDown+=delegate(object s,MouseEventArgs e) {if(e.Button==MouseButtons.Left)begin(index);};
            field.GotFocus+=delegate {border.BackColor=LumoToolSkin.Accent;field.SelectAll();};
            field.LostFocus+=delegate {
                if(index==listening){listening=-1;render(initialHint,false);}
                if(index!=pending)border.BackColor=LumoToolSkin.Line;
            };
            field.TakeCommand=k=>take(index,k);
            field.KeyDown+=(s,e)=>{if(take(index,e.KeyData))e.SuppressKeyPress=true;};
        }
        yes.Click+=delegate {if(pending<0)return;draft[pending]=candidate;pending=-1;candidate=Keys.None;render(initialHint,false);};
        no.Click+=delegate {if(pending<0)return;pending=-1;candidate=Keys.None;render(initialHint,false);};
        save.Click+=delegate{
            if(listening>=0||pending>=0)return;
            string error=saveDraft((Keys[])draft.Clone());
            if(!String.IsNullOrEmpty(error)) {render(error,true);return;}
            f.DialogResult=DialogResult.OK;
        };
        render(initialHint,false);
        return f;
    }

    public void Configure(IWin32Window owner)
    {
        if(editing)return;
        editing=true;
        Clear();
        bool saved=false;
        try {
            using(var form=BuildEditor(keys,delegate(Keys[] draft){
                Clear();
                var tried=BindStartup(draft,true,TryRegister,active);
                for(int i=0;i<active.Length;i++)if(!active[i]){
                    Clear();
                    return Display(draft[i])+" не удалось назначить. Выбери другое сочетание.";
                }
                try {
                    string parent=Path.GetDirectoryName(file);
                    if(!String.IsNullOrEmpty(parent))Directory.CreateDirectory(parent);
                    File.WriteAllLines(file,Array.ConvertAll(draft,k=>((int)k).ToString()));
                } catch(Exception ex){
                    Clear();
                    return "Не удалось сохранить: "+ex.Message;
                }
                keys=tried;
                requested=(Keys[])draft.Clone();
                saved=configured=true;
                return null;
            })) form.ShowDialog(owner);
        } finally {
            if(!saved){Clear();BindCurrent();}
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

