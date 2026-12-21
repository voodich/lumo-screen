using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Drawing;
internal static class SingleHotkeysTests
{
    static int checks;
    const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;
    static void Check(bool yes,string s){ if(!yes)throw new Exception(s);Console.WriteLine("OK "+s); checks++; }
    static Control[] Children(Control c){return c.Controls.Cast<Control>().SelectMany(a=>new[]{a}.Concat(Children(a))).ToArray();}
    static void Fire(Control c,string name,EventArgs e){typeof(Control).GetMethod(name,Internal).Invoke(c,new object[]{e});}
    static void Key(Control c,Keys k){Fire(c,"OnKeyDown",new KeyEventArgs(k));}
    static void Click(Control c){Fire(c,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,1,1,0));}
    static void Do(Control c){Fire(c,"OnClick",EventArgs.Empty);}
    static Keys[] Defaults(){return new[]{Keys.Control|Keys.Shift|Keys.F9,Keys.Control|Keys.Shift|Keys.F10,Keys.Control|Keys.Shift|Keys.F8};}
    [DllImport("user32.dll")] static extern uint GetRegisteredRawInputDevices([Out] Hotkeys.RawDevice[] devices,ref uint number,uint size);
    static Hotkeys.RawDevice[] Registered(){
        uint n=0, size=(uint)Marshal.SizeOf(typeof(Hotkeys.RawDevice));
        if(GetRegisteredRawInputDevices(null,ref n,size)==UInt32.MaxValue)throw new Exception("Raw Input registration query failed");
        var list=new Hotkeys.RawDevice[n];
        if(n>0&&GetRegisteredRawInputDevices(list,ref n,size)==UInt32.MaxValue)throw new Exception("Raw Input registration query failed");
        return list;
    }
    static void NativeRegistrationOnly(){
        // No HWND is foregrounded and no messages are pumped: only registration metadata
        // is queried. No player keystrokes are generated, captured, or inspected.
        string file=Path.Combine(Path.GetTempPath(),"Lumo-HotkeyTest-"+Guid.NewGuid().ToString("N")+".txt");
        try{
            File.WriteAllLines(file,new[]{"89","50","51"});
            using(var h=new Hotkeys(delegate{throw new Exception("Input dispatch is not part of this test");},file)){
                var actual=Registered().Single(x=>x.Page==1&&x.Usage==6);
                Check(actual.Flags==0x100&&actual.Target==h.Handle&&h.IsBareActive(0)&&h.IsBareActive(1)&&h.IsBareActive(2),"real Windows registers exactly one nonexclusive receiver for three bare keys");
            }
            Check(!Registered().Any(x=>x.Page==1&&x.Usage==6),"receiver is removed on dispose");
        }finally{if(File.Exists(file))File.Delete(file);}
    }
    [STAThread] static int Main(){
      try {
        Check(Hotkeys.IsBare(Keys.Y)&&Hotkeys.IsBare(Keys.D0)&&!Hotkeys.IsBare(Keys.F9)&&!Hotkeys.IsBare(Keys.Control|Keys.Y),"bare type only A-Z and 0-9");
        Check(Hotkeys.Valid(Keys.Y)&&Hotkeys.Valid(Keys.D0)&&Hotkeys.Valid(Keys.F24)&&Hotkeys.Valid(Keys.Control|Keys.Y)&&!Hotkeys.Valid(Keys.ControlKey)&&!Hotkeys.Valid(Keys.LWin)&&!Hotkeys.Valid(Keys.Shift|Keys.Y),"binding validation");
        var raw=new Hotkeys.BareKeyFilter();
        var opts=new[]{Keys.Control|Keys.Y,Keys.D2,Keys.Y};var bound=new[]{true,true,true};
        AssertRaw(raw,opts,bound);
        int seenCount=0;var requested=new[]{Keys.Y,Keys.Y,Keys.Control|Keys.Y};
        var staged=Hotkeys.BindStartup(requested,true,delegate(int i,Keys k){seenCount++;return true;},bound);
        Check(seenCount==2&&bound[0]&&!bound[1]&&bound[2]&&staged[1]==Keys.Y,"dedup exact only, not chord sharing letter");
        var reg=Hotkeys.RawRegistration(new IntPtr(123),false);
        Check(reg.Page==1&&reg.Usage==6&&reg.Flags==0x100&&reg.Target==new IntPtr(123),"register as nonconsuming keyboard INPUTSINK only");
        reg=Hotkeys.RawRegistration(new IntPtr(123),true);
        Check(reg.Flags==1&&reg.Target==IntPtr.Zero&&Marshal.SizeOf(typeof(Hotkeys.RawInputPacket))==(IntPtr.Size==8?40:32),"native keyboard packet and unregister layout");
        NativeRegistrationOnly();
        var src=Defaults();Keys[] seen=null;
        using(var f=Hotkeys.BuildEditor(src,delegate(Keys[] d){seen=(Keys[])d.Clone();return null;})) {
            var c=Children(f); var field=c.Single(x=>x.Name=="Shortcut2");var field0=c.Single(x=>x.Name=="Shortcut0");
            var yes=c.Single(x=>x.Name=="ShortcutYes");var no=c.Single(x=>x.Name=="ShortcutNo");
            var ask=c.Single(x=>x.Name=="ShortcutQuestion");var save=(Button)f.AcceptButton;
            Key(field,Keys.Y);Check(field.Text=="Ctrl+Shift+F8"&&save.Enabled,"idle field does not intercept key");
            Click(field);Check(field.Text.Contains("Нажми")&&!save.Enabled,"click arms listener, blocks unconfirmed save");
            Key(field,Keys.Control|Keys.ControlKey);Check(ask.Text.Contains("Нажми"),"modifier alone keeps listening");
            Key(field,Keys.Y);Check(ask.Text=="Назначить Y?"&&!save.Enabled&&src[2]==(Keys.Control|Keys.Shift|Keys.F8),"bare candidate awaits confirmation");
            Do(no);Check(field.Text=="Ctrl+Shift+F8"&&save.Enabled&&seen==null,"No discards candidate");
            Click(field);Key(field,Keys.Y);Do(yes);Check(field.Text=="Y"&&save.Enabled&&seen==null&&src[2]!=(Keys.Y),"Yes updates only editor draft");
            Click(field0);Key(field0,Keys.Y);Check(ask.Text.Contains("уже"),"duplicate shortcut blocked in editor");
            Key(field0,Keys.Control|Keys.Y);Check(ask.Text=="Назначить Ctrl+Y?","same letter with a modifier is independent");
            Do(yes);Do(save);Check(seen!=null&&seen[0]==(Keys.Control|Keys.Y)&&seen[2]==Keys.Y&&f.DialogResult==DialogResult.OK,"final Save commits approved draft only");
        }
        Console.WriteLine(checks+" passed");return 0;
      }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    static void AssertRaw(Hotkeys.BareKeyFilter raw,Keys[] o,bool[] b) {
        Check(raw.Feed(Keys.G,0,right:false,osModifier:false,keys:o,active:b)==-1,"unconfigured key ignored");
        Check(raw.Feed(Keys.Y,0,false,false,o,b)==2,"bare Y invokes mapped slot");
        Check(raw.Feed(Keys.Y,0,false,false,o,b)==-1,"autorepeat ignored");
        raw.Feed(Keys.Y,1,false,false,o,b);
        raw.Feed(Keys.ControlKey,0,false,false,o,b);
        Check(raw.Feed(Keys.Y,0,false,false,o,b)==-1,"Ctrl+Y never invokes bare Y");
        raw.Feed(Keys.ControlKey,1,false,false,o,b);
        Check(raw.Feed(Keys.Y,0,false,false,o,b)==-1,"no trigger after modifier released while key held");
        raw.Feed(Keys.Y,1,false,false,o,b);
        Check(raw.Feed(Keys.Y,0,false,true,o,b)==-1,"already held modifier suppresses on registration");
        raw.Feed(Keys.Y,1,false,false,o,b);
        Check(raw.Feed(Keys.D2,0,false,false,o,b)==1,"bare digit independent of prior modifier");
        raw.Feed(Keys.D2,1,false,false,o,b);b[1]=false;
        Check(raw.Feed(Keys.D2,0,false,false,o,b)==-1,"unbound keys ignored");
    }
}