using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
class UserControlsV13Tests {
  static int checks;
  static void Check(bool condition,string name) { if(!condition) throw new Exception(name); Console.WriteLine("OK "+name); ++checks; }
  static T Field<T>(object instance,string name) {
    var field=instance.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic);
    return field==null?default(T):(T)field.GetValue(instance);
  }
  static void Run(string name, Action test, ref int failures){
    try { test(); } catch(Exception e){ ++failures; Console.Error.WriteLine("FAIL "+name+": "+(e.InnerException??e).Message); }
  }
  [STAThread] static int Main() {
    int failures=0;
    Run("audio modes",()=>{
      using(var f=new Studio(false)){
        var a=Field<Button>(f,"audioChoice");
        Check(a!=null && a.Text=="Без звука","sound is off by default");
        var select=a.GetType().GetMethod("SelectItem");
        select.Invoke(a,new object[]{1}); Check(a.Text=="Звук ПК","loopback only");
        select.Invoke(a,new object[]{2}); Check(a.Text=="Звук ПК + микрофон","mic explicitly selected");
        typeof(Studio).GetField("mode",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(f,2);
        typeof(Studio).GetMethod("Sync",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,null);
        Check(!a.Enabled,"audio setup locked while replay captures");
      }
    },ref failures);
    Run("monitor picker",()=>{
      using(var f=new Studio(false)){
        var one=Screen.PrimaryScreen;
        var refresh=typeof(Studio).GetMethod("RefreshMonitors",BindingFlags.Instance|BindingFlags.NonPublic);
        Check(refresh!=null,"monitor settings respond to topology");
        refresh.Invoke(f,new object[]{new Screen[]{one}});
        var picker=Field<Button>(f,"monitorChoice");
        Check(!picker.Enabled,"one monitor is fixed, no pick available");
        var pref=typeof(Studio).GetField("preferredMonitor",BindingFlags.Instance|BindingFlags.NonPublic);
        pref.SetValue(f,@"\\.\DISPLAY999");
        var accepts=typeof(Studio).GetMethod("PreferredMonitorPresent",BindingFlags.Instance|BindingFlags.NonPublic);
        Check(accepts!=null&&!(bool)accepts.Invoke(f,new object[]{new Screen[]{one}}),"missing preferred monitor cannot silently switch to another");
        refresh.Invoke(f,new object[]{new Screen[]{one}});
        Check(Field<Button>(f,"monitorReset").Enabled,"explicitly accept the remaining screen after disconnection");
        pref.SetValue(f,null);
        var screens=Screen.AllScreens;
        if(screens.Length>1){
            refresh.Invoke(f,new object[]{screens});
            Check(picker.Enabled&&picker.Parent.Parent==Field<Panel>(f,"options"),"monitor picker is in settings only");
            var parsed=typeof(Studio).GetMethod("MonitorTitle",BindingFlags.NonPublic|BindingFlags.Static);
            Check((string)parsed.Invoke(null,new object[]{@"\\.\DISPLAY12",1})=="Монитор 12","Windows monitor number is retained");
        }
      }
    },ref failures);
    Run("shortcut conflicts",()=>{
      var method=typeof(Hotkeys).GetMethod("BindStartup",BindingFlags.Static|BindingFlags.NonPublic);
      Check(method!=null,"startup can rebind a contested default");
      Keys[] opts={Keys.Control|Keys.Shift|Keys.F9,Keys.Control|Keys.Shift|Keys.F10,Keys.Control|Keys.Shift|Keys.F8};
      bool[] active=new bool[3];
      Func<int,Keys,bool> os=(id,key)=>id!=0||key!=opts[0];
      var bound=(Keys[])method.Invoke(null,new object[]{opts,false,os,active});
      Check(active[0]&&bound[0]!=opts[0]&&bound[1]==opts[1]&&bound[2]==opts[2],"fallback only for contested default");
      bound=(Keys[])method.Invoke(null,new object[]{opts,true,os,active});
      Check(!active[0]&&bound[0]==opts[0]&&active[2],"custom user shortcuts are never silently remapped");
    },ref failures);
    Run("replay callback feedback",()=>{
      using(var f=new Studio(false)){
        var hot=typeof(Studio).GetMethod("RunHotkey",BindingFlags.Instance|BindingFlags.NonPublic);
        Check(hot!=null,"global hotkey has separate behavior from the save-as button");
        hot.Invoke(f,new object[]{2});
        Check(Field<Label>(f,"info").Text.Contains("Включи повторы"),"hotkey explains disabled replay");
      }
    },ref failures);
    Console.WriteLine(checks+" passed; "+failures+" groups failed"); return failures==0?0:1;
  }
}
