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

    public void Configure(IWin32Window owner)
    {
        if(editing)return;
        editing=true;
        Clear();
        try {
            using(var form=new Form()){
                var mint=Color.FromArgb(110,235,191);
                var panel=Color.FromArgb(44,49,56);
                form.Text="Горячие клавиши";
                form.StartPosition=FormStartPosition.CenterParent;
                form.FormBorderStyle=FormBorderStyle.FixedDialog;
                form.MaximizeBox=form.MinimizeBox=false;
                form.ShowInTaskbar=false;
                form.Font=new Font("Segoe UI",10);
                form.BackColor=Color.FromArgb(24,27,32);
                form.ForeColor=Color.WhiteSmoke;
                form.ClientSize=new Size(500,310);
                form.AutoScaleDimensions=new SizeF(96,96);
                form.AutoScaleMode=AutoScaleMode.Dpi;
                form.Controls.Add(new Label {Left=24,Top=18,Width=456,Height=50,ForeColor=mint,
                    Text="Выберите поле и нажмите сочетание. Подойдут F1–F24 или Ctrl / Alt с буквой или цифрой. Можно добавить Shift."});
                var names=new[]{"Начать / остановить запись","Включить / выключить буфер","Сохранить последние секунды"};
                var draft=(Keys[])keys.Clone();
                for(int i=0;i<3;i++){
                    int index=i;
                    form.Controls.Add(new Label {Left=24,Top=82+i*49,Width=247,Height=26,Text=names[i]});
                    var field=new TextBox {Left=278,Top=79+i*49,Width=197,BackColor=panel,ForeColor=mint,
                        ReadOnly=true,ShortcutsEnabled=false,TextAlign=HorizontalAlignment.Center,Text=Display(draft[i])};
                    field.KeyDown+=(s,e)=>{
                        if(e.KeyCode==Keys.Escape||e.KeyCode==Keys.Tab)return;
                        e.SuppressKeyPress=true;
                        if(Valid(e.KeyData)){
                            draft[index]=e.KeyData;
                            field.Text=Display(e.KeyData);
                        }
                    };
                    form.Controls.Add(field);
                }
                var cancel=new Button {Text="Отмена",Left=200,Top=246,Width=125,Height=40,BackColor=panel,FlatStyle=FlatStyle.Flat,DialogResult=DialogResult.Cancel};
                var save=new Button {Text="Сохранить",Left=337,Top=246,Width=138,Height=40,BackColor=mint,ForeColor=form.BackColor,FlatStyle=FlatStyle.Flat};
                save.FlatAppearance.BorderSize=cancel.FlatAppearance.BorderSize=0;
                form.Controls.Add(cancel);
                form.Controls.Add(save);
                form.CancelButton=cancel;
                save.Click+=(s,e)=>{
                    int failed=Bind(draft);
                    if(failed>=0){
                        Clear();
                        MessageBox.Show(form,Display(draft[failed])+" уже занято. Выберите другое сочетание.","Горячие клавиши");
                        return;
                    }
                    try {
                        Directory.CreateDirectory(Path.GetDirectoryName(file));
                        File.WriteAllLines(file,Array.ConvertAll(draft,k=>((int)k).ToString()));
                    } catch(Exception ex){
                        Clear();
                        MessageBox.Show(form,ex.Message,"Не удалось сохранить");
                        return;
                    }
                    keys=draft;
                    form.DialogResult=DialogResult.OK;
                };
                form.ShowDialog(owner);
            }
        } finally {
            if(!active[0]) Bind(keys);
            editing=false;
        }
    }

    public void Dispose(){Clear();DestroyHandle();}
}
