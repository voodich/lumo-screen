using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
internal static class MicrophoneSettingsTests{
 const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
 static int checks;
 static void Check(bool ok,string s){if(!ok)throw new Exception(s);Console.WriteLine("OK "+s);checks++;}
 static T Get<T>(Studio f,string n){return (T)typeof(Studio).GetField(n,Hidden).GetValue(f);}
 static void Set(Studio f,string n,object x){typeof(Studio).GetField(n,Hidden).SetValue(f,x);}
 static void Call(Studio f,string n,params object[] args){typeof(Studio).GetMethod(n,Hidden).Invoke(f,args);}
 [STAThread] static int Main(){
  try{
   Application.EnableVisualStyles();
   using(var f=new Studio(false)){
    var m=typeof(Studio).GetMethod("UpdateMicrophoneChoices",Hidden);
    Check(m!=null,"microphone picker exists in settings");
    var btn=Get<Button>(f,"microphoneChoice");
    Check(btn.Parent.Parent==Get<Panel>(f,"options"),"microphone picker appears only in settings");
    Check(btn.Enabled&&btn.Text=="Микрофон по умолчанию","Windows default can be selected before recording");
    var ids=new string[]{null,"mic-fake-one","mic-fake-two"};
    var names=new[]{"Микрофон по умолчанию","Тестовый USB","Тестовая гарнитура"};
    m.Invoke(f,new object[]{ids,names});
    btn.GetType().GetMethod("SelectItem").Invoke(btn,new object[]{2});
    Check(Get<string>(f,"preferredMicrophone")=="mic-fake-two","device choice stores stable endpoint id");
    m.Invoke(f,new object[]{new string[]{null,"mic-fake-two","mic-fake-one"},new[]{names[0],"Гарнитура (переименована)",names[1]}});
    Check(btn.Text=="Гарнитура (переименована)"&&Get<string>(f,"preferredMicrophone")=="mic-fake-two","renaming and reordered devices preserve selected id");
    m.Invoke(f,new object[]{new string[]{null,"mic-fake-one"},new[]{names[0],names[1]}});
    Check(btn.Text.Contains("недоступен")&&Get<string>(f,"preferredMicrophone")=="mic-fake-two","disconnected selected device never silently changes");
    btn.GetType().GetMethod("SelectItem").Invoke(btn,new object[]{0});
    Check(Get<string>(f,"preferredMicrophone")==null&&btn.Text==names[0],"user can return to Windows default");
    Set(f,"mode",2);Call(f,"Sync");
    Check(!btn.Enabled,"input locked during capture");
    Set(f,"mode",0);Call(f,"Sync");
    f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-30000,-30000);f.Show();f.Update();
    Call(f,"SetPage",true);
    Check(btn.Visible&&btn.Parent.ClientRectangle.Contains(btn.Bounds),"settings layout displays microphone");
    var mon=Get<Button>(f,"monitorChoice");
    Check(!btn.Bounds.IntersectsWith(mon.Bounds),"monitor and microphone controls do not overlap");
    f.Scale(new SizeF(1.25f,1.25f));
    Check(btn.Parent.ClientRectangle.Contains(btn.Bounds)&&!btn.Bounds.IntersectsWith(mon.Bounds),"settings controls fit at 125 percent scale");
    f.Close();
   }
   Console.WriteLine(checks+" passed");return 0;
  }catch(Exception e){Console.Error.WriteLine((e.InnerException??e).Message);return 1;}
 }
}
