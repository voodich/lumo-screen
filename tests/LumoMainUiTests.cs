using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;

class LumoMainUiTests {
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static int checks;
    static void Check(bool yes,string s){if(!yes)throw new Exception(s);Console.WriteLine("OK "+s);checks++;}
    static T Field<T>(Studio f,string n){return (T)typeof(Studio).GetField(n,Hidden).GetValue(f);}
    static void Set(Studio f,string n,object v){typeof(Studio).GetField(n,Hidden).SetValue(f,v);}
    static object Call(Studio f,string n,params object[] args){return typeof(Studio).GetMethod(n,Hidden).Invoke(f,args);}
    static void BoundsOk(Control p){
        foreach(Control c in p.Controls){
            if(!c.Visible||c is UpDownBase)continue;
            if(!p.ClientRectangle.Contains(c.Bounds))throw new Exception("outside: "+c.GetType()+" "+c.Text+" "+c.Bounds+" parent="+p.ClientSize);
            BoundsOk(c);
        }
    }
    static void Save(Studio f,string name){
        using(var b=new Bitmap(f.ClientSize.Width,f.ClientSize.Height)){f.DrawToBitmap(b,new Rectangle(Point.Empty,f.ClientSize));b.Save(name,ImageFormat.Png);
            Check(b.GetPixel(7,7).R<42,"dark custom title "+Path.GetFileName(name));}
    }
    [STAThread] static int Main(string[] args){
        try{
            Application.EnableVisualStyles();
            using(var f=new Studio(false)){
                f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-30000,-30000);f.Show();f.Update();
                Check(f.FormBorderStyle==FormBorderStyle.None,"no native white frame");
                Check(Field<Button>(f,"rec").Text=="Начать запись"&&Field<Button>(f,"rec").Enabled,"record ready");
                Check(!Field<Panel>(f,"options").Visible&&!Field<Button>(f,"clip").Visible,"advanced controls and saving replay hidden by default");
                Check(Field<Label>(f,"location").Text=="Видео / Lumo Screen","friendly default path");
                Check(Field<Hotkeys>(f,"keys")==null&&!Field<NotifyIcon>(f,"tray").Visible,"test has no global hotkeys or tray icon");
                BoundsOk(f);Save(f,Path.Combine(args[0],"LumoScreen-main.png"));
                Field<Button>(f,"nav").PerformClick();Check(Field<Panel>(f,"options").Visible&&!Field<Panel>(f,"home").Visible&&Field<Button>(f,"format").Visible,"settings navigation");
                BoundsOk(f);Save(f,Path.Combine(args[0],"LumoScreen-settings.png"));
                var picker=Field<Button>(f,"format");picker.GetType().GetMethod("SelectItem").Invoke(picker,new object[]{1});
                Check(picker.Text=="MKV","format control exposes chosen recording format");
                var process=picker.GetType().GetMethod("ProcessCmdKey",BindingFlags.Instance|BindingFlags.NonPublic);
                process.Invoke(picker,new object[]{new Message(),Keys.Right});Check(picker.Text=="MOV","format can be changed without a mouse");
                process.Invoke(picker,new object[]{new Message(),Keys.Home});Check(picker.Text=="MP4","Home restores first format option");
                var duration=Field<NumericUpDown>(f,"seconds");var field=duration.Parent;
                Button plus=null,minus=null;foreach(Control c in field.Controls){if(c.Text=="+")plus=c as Button;if(c.Text=="−")minus=c as Button;}
                plus.PerformClick();Check(duration.Value==31&&Field<Label>(f,"replaySummary").Text.Contains("31"),"increase duration updates home summary");
                minus.PerformClick();Check(duration.Value==30,"decrease duration restores 30 seconds");
                Field<Button>(f,"nav").PerformClick();
                Set(f,"mode",2);Call(f,"Sync");
                Check(Field<Button>(f,"clip").Visible&&!Field<Button>(f,"clip").Enabled&&!Field<Button>(f,"rec").Enabled,"replay: save visible but warming, recording locked");
                Set(f,"mode",1);Call(f,"Sync");Check(Field<Button>(f,"rec").Text=="Остановить запись"&&!Field<Button>(f,"buf").Enabled,"recording: stop visible, replay disabled");
                Set(f,"busy",true);Call(f,"Sync");Check(!Field<Button>(f,"rec").Enabled&&!Field<Button>(f,"clip").Enabled,"saving locks actions");
                Set(f,"mode",0);Set(f,"busy",false);Call(f,"Sync");
                Set(f,"folder",@"D:\Игры\Мои видео\Очень длинное имя папки для записи и повтора");Call(f,"SetLocation");
                Check(Field<Label>(f,"location").AutoEllipsis&&Field<ToolTip>(f,"tips").GetToolTip(Field<Label>(f,"location")).Contains("Мои видео"),"custom path ellipsized with full tooltip");
                f.Scale(new SizeF(1.25f,1.25f));BoundsOk(f);Call(f,"SetPage",true);BoundsOk(f);Check(true,"home and settings bounds after 125% layout scaling");
                f.Close();
            }
            Console.WriteLine(checks+" UI checks passed");return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
