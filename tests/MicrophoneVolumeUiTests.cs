using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

internal static class MicrophoneVolumeUiTests{
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static int checks;
    static void Check(bool ok,string s){if(!ok)throw new Exception(s);Console.WriteLine("OK "+s);checks++;}
    static T Get<T>(object f,string n){return (T)f.GetType().GetField(n,Hidden).GetValue(f);}
    static void Set(Studio f,string n,object x){typeof(Studio).GetField(n,Hidden).SetValue(f,x);}
    static object Call(object f,string n,params object[] args){return f.GetType().GetMethod(n,Hidden).Invoke(f,args);}
    static V Prop<V>(object x,string p){return (V)x.GetType().GetProperty(p).GetValue(x,null);}
    static void Put(object x,string p,object v){x.GetType().GetProperty(p).SetValue(x,v,null);}
    static void Offscreen(Form f){
        f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-30000,-30000);f.Show();f.Update();
    }
    static void Pump(int ms){
        var watch=Stopwatch.StartNew();
        do{Application.DoEvents();Thread.Sleep(5);}while(watch.ElapsedMilliseconds<ms);
        Application.DoEvents();
    }
    static Studio Preview(bool animate){
        var ctor=typeof(Studio).GetConstructor(Hidden,null,new[]{typeof(bool),typeof(Func<bool>)},null);
        return (Studio)ctor.Invoke(new object[]{false,new Func<bool>(()=>animate)});
    }
    static void Snapshot(Studio f,string file){
        using(var b=new Bitmap(f.ClientSize.Width,f.ClientSize.Height)){
            f.DrawToBitmap(b,new Rectangle(Point.Empty,f.ClientSize));
            b.Save(file,ImageFormat.Png);
        }
    }
    static void VerifyBounds(Control parent){
        foreach(Control c in parent.Controls){
            if(!c.Visible||c is UpDownBase)continue;
            if(!parent.ClientRectangle.Contains(c.Bounds))throw new Exception("outside: "+c.GetType()+" "+c.Text+" "+c.Bounds+" parent="+parent.ClientSize);
            VerifyBounds(c);
        }
    }
    static bool Running(Studio f){return Prop<bool>(Get<object>(f,"animation"),"Running");}
    static void Key(Control c,Keys k){var e=new KeyEventArgs(k);Call(c,"OnKeyDown",e);Check(e.Handled,"slider key: "+k);}
    static void Mouse(Control c,string n,int x){Call(c,n,new MouseEventArgs(MouseButtons.Left,1,x,c.Height/2,0));}
    static void CheckAnimation(Studio f){
        var rec=Get<Button>(f,"rec");var buf=Get<Button>(f,"buf");var nav=Get<Button>(f,"nav");
        Pump(200);
        Check(!Running(f),"animation clock idle on settled window");
        Call(rec,"OnMouseEnter",EventArgs.Empty);Check(Running(f),"hover starts animation clock");
        var clock=Get<object>(f,"animation");var timer=Get<System.Windows.Forms.Timer>(clock,"timer");
        Call(rec,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,1,1,0));Call(rec,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,1,1,0));
        Call(rec,"OnMouseLeave",EventArgs.Empty);Call(buf,"OnMouseEnter",EventArgs.Empty);
        Check(Object.ReferenceEquals(timer,Get<System.Windows.Forms.Timer>(clock,"timer"))&&timer.Enabled,"multiple controls share a single active timer");
        Pump(220);Check(!Running(f),"animation timer stops after short transition");
        Set(f,"mode",2);Call(f,"Sync");Check(Running(f),"replay switch animates");
        Pump(215);Check(!Running(f),"replay never schedules idle ticks");
        Set(f,"mode",0);Call(f,"Sync");Pump(215);
        Set(f,"mode",1);Call(f,"Sync");Check(Running(f),"record action animates state change");
        Set(f,"mode",0);Call(f,"Sync");Pump(215);
        Call(f,"SetPage",true);Check(Running(f),"settings indicator animates");
        f.Hide();Check(!Running(f),"hiding window stops pending animations");
    }
    [STAThread] static int Main(string[] args){
        try{
            Application.EnableVisualStyles();
            using(var baseUi=new Studio(false)){
                var baseMic=Get<Control>(baseUi,"microphoneVolume");
                Check(!(baseMic is TrackBar),"microphone slider is Lumo themed (not native Windows TrackBar)");
            }
            using(var f=Preview(false)){
                var mic=Get<Control>(f,"microphoneVolume");
                Check(mic.Parent.Parent==Get<Panel>(f,"options"),"gain is in Settings only");
                Check(Prop<int>(mic,"Minimum")==0&&Prop<int>(mic,"Maximum")==800&&Prop<int>(mic,"Value")==100,"unity default with 0–800 percent range");
                var label=Get<Label>(f,"microphoneVolumeValue");
                Check(label.Text=="100%"&&mic.AccessibilityObject.Role==AccessibleRole.Slider&&mic.AccessibilityObject.Value=="100%"&&mic.AccessibilityObject.Name=="Громкость микрофона","initial feedback and accessible name/role/value");
                Put(mic,"Value",250);Check(label.Text=="250%","visible gain follows slider");
                Offscreen(f);var home=f.ClientSize.Height;Call(f,"SetPage",true);
                Check(!Running(f),"settings motion disabled by preference");
                Call(mic,"OnMouseEnter",EventArgs.Empty);Check(!Running(f),"slider hover respects disabled motion");
                Key(mic,Keys.Right);Check(label.Text=="275%","arrow increments by 25");
                Key(mic,Keys.PageUp);Check(label.Text=="375%","page increments by 100");
                Key(mic,Keys.End);Check(label.Text=="800%","end selects maximum");
                Key(mic,Keys.Home);Check(label.Text=="0%","home selects mute");
                Mouse(mic,"OnMouseDown",mic.Width/2);Check(Prop<int>(mic,"Value")==400&&label.Text=="400%","click moves thumb to clicked location");
                Mouse(mic,"OnMouseMove",mic.Width+28);Mouse(mic,"OnMouseUp",mic.Width+28);Check(label.Text=="800%","drag clamps at end of track");
                if(args.Length>0){Put(mic,"Value",100);Snapshot(f,Path.Combine(args[0],"LumoScreen-mic-settings.png"));}
                Set(f,"mode",2);Call(f,"Sync");
                mic.AccessibilityObject.Value="550%";
                Check(!mic.Enabled&&mic.AccessibilityObject.State.HasFlag(AccessibleStates.Unavailable)&&label.Text==(args.Length>0?"100%":"800%"),"gain remains locked during capture including accessibility setters");
                Set(f,"mode",0);Call(f,"Sync");Check(mic.Enabled,"gain returns to editable");
                mic.AccessibilityObject.Value="350%";Check(label.Text=="350%","accessible value changes update visual feedback");
                Check(mic.Visible&&f.ClientSize.Height>home&&mic.Parent.ClientRectangle.Contains(mic.Bounds),"settings expand to fit extra row");
                var selector=Get<Button>(f,"microphoneChoice");
                Check(!mic.Bounds.IntersectsWith(selector.Bounds)&&!mic.Bounds.IntersectsWith(label.Bounds),"gain, value and device controls do not overlap");
                VerifyBounds(f);f.Scale(new SizeF(1.25f,1.25f));VerifyBounds(f);
                Check(mic.Parent.ClientRectangle.Contains(mic.Bounds)&&!mic.Bounds.IntersectsWith(selector.Bounds)&&!mic.Bounds.IntersectsWith(label.Bounds),"microphone controls fit at 125 percent scale");
                if(args.Length>0){Put(mic,"Value",100);Snapshot(f,Path.Combine(args[0],"LumoScreen-mic-settings-125.png"));}
                Call(f,"SetPage",false);
                Check(!mic.Visible&&f.ClientSize.Height==Get<Panel>(f,"home").Bottom+1,"home shrinks to original content");
                f.Close();
            }
            using(var f=Preview(true)){Offscreen(f);CheckAnimation(f);f.Close();}
            Console.WriteLine(checks+" passed");return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}