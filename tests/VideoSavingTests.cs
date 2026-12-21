// Compile in a separate test executable. No desktop or real microphone is captured.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Threading;

internal static class PortableMedia { public static string Executable; }
internal static class VideoSavingTests {
    static int checks;
    static void Check(bool yes,string msg){if(!yes)throw new Exception(msg);Console.WriteLine("OK "+msg);checks++;}
    static void Throws(Action a,string msg){try{a();}catch(IOException){Check(true,msg);return;}throw new Exception(msg);}
    static readonly BindingFlags priv=BindingFlags.NonPublic|BindingFlags.Instance;
    static void Set(Capture cap,string field,object value){typeof(Capture).GetField(field,priv).SetValue(cap,value);}
    static void SetParts(Capture cap,string cache,int n){Set(cap,"cache",cache);Set(cap,"seconds",n);Set(cap,"ext","mp4");}
    static void Prune(Capture cap,string cache){typeof(Capture).GetMethod("Prune",priv).Invoke(cap,new object[]{cache});}
    static void Media(string args){
        using(var p=Process.Start(new ProcessStartInfo(PortableMedia.Executable,"-loglevel error -nostdin -n "+args){UseShellExecute=false,CreateNoWindow=true})){
            if(!p.WaitForExit(20000)||p.ExitCode!=0)throw new Exception("Test media command failed");
        }
    }
    static string Q(string path){return "\""+path+"\"";}
    static object Encode(string input,string output){
        return typeof(Compress).GetMethod("Encode",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{
            input,output,2,25,CancellationToken.None,new Progress<int>()});
    }
    [STAThread] static int Main(string[] args){
        if(args.Contains("gdigrab")){
            // This process stands in for FFmpeg only for the public Start/Stop path.
            if(!args.Contains("desktop"))return 3;
            using(var f=new FileStream(args.Last(),FileMode.CreateNew)){f.WriteByte(42);}
            return Console.ReadLine()=="q"?0:2;
        }
        try{Run(args[0],args[1]);Console.WriteLine(checks+" passed");return 0;}
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    static void Run(string root,string real){
        string videos=Directory.CreateDirectory(Path.Combine(root,"Videos")).FullName;
        string folder=VideoFiles.InitialFolder(null,videos,root,root);
        Check(folder==Path.Combine(videos,"Lumo Screen")&&Directory.Exists(folder),"default album created immediately");
        string custom=Path.Combine(root,"Custom");
        Check(VideoFiles.InitialFolder(custom,videos,root,root)==custom&&Directory.Exists(custom),"existing custom preference retained");
        string blocked=Path.Combine(root,"blocked");File.WriteAllText(blocked,"keep");
        Check(VideoFiles.InitialFolder(blocked,videos,root,root)==folder,"unusable custom location falls back without deleting it");
        string name=Path.Combine(custom,"Тест с пробелами.mp4");
        string cancel=VideoFiles.Choose(null,"Saved?",folder,"Screen_123","mp4",d=>{
            Check(d.DefaultExt=="mp4"&&d.InitialDirectory==folder&&d.FileName=="Screen_123.mp4"&&d.AddExtension,"native dialog configured with sensible name and album");
            return DialogResult.Cancel;});
        Check(cancel==null&&!File.Exists(Path.Combine(folder,"Screen_123.mp4")),"cancel creates nothing");
        string dest=VideoFiles.Choose(null,"Saved?",folder,"Screen_123","mp4",d=>{d.FileName=name;return DialogResult.OK;});
        Check(dest==name,"selected Unicode filename and other folder retained");
        Throws(()=>VideoFiles.NewTarget(Path.ChangeExtension(name,".exe"),"mp4"),"wrong extension rejected");
        PortableMedia.Executable=Assembly.GetExecutingAssembly().Location;
        using(var cap=new Capture()){
            cap.Start(folder,"mp4",21,30,false,3,name);
            string closed=cap.StopAsync().GetAwaiter().GetResult();
            Check(closed==name&&File.ReadAllBytes(name).SequenceEqual(new byte[]{42}),"public recording start/stop honors the chosen destination (synthetic encoder)");
            Throws(()=>cap.Start(folder,"mp4",21,30,false,3,name),"recording cannot replace a prior clip");
        }
        PortableMedia.Executable=real;
        string sample=Path.Combine(root,"sample.ts");
        Media("-f lavfi -i color=red:s=64x64:r=10 -t 1 -c:v libx264 -an -f mpegts "+Q(sample));
        string outMp4=Path.Combine(custom,"Копия маленькая.mp4");
        Check((string)Encode(sample,outMp4)==outMp4&&new FileInfo(outMp4).Length>128,"real synthetic-video compression writes to chosen name and folder");
        Media("-i "+Q(outMp4)+" -f null NUL");
        try{Encode(outMp4,outMp4);throw new Exception("Expected protected original");}
        catch(TargetInvocationException ex){Check(ex.InnerException is IOException,"compression refuses replacing its own source");}
        string cache=Directory.CreateDirectory(Path.Combine(root,"synthetic-cache")).FullName;
        Func<int,string> seg=n=>Path.Combine(cache,n.ToString("D9")+".ts");
        for(int i=0;i<3;i++)File.Copy(sample,seg(i));
        var rec=new Capture();
        using(var sentinel=Process.GetCurrentProcess()){
            Set(rec,"proc",sentinel);SetParts(rec,cache,2);
            try{
                rec.BookmarkClip();
                for(int i=3;i<15;i++)File.Copy(sample,seg(i));
                Prune(rec,cache);
                Check(!File.Exists(seg(0))&&File.Exists(seg(1))&&File.Exists(seg(2))&&!File.Exists(seg(4)),"selected moment stays pinned while old unrelated buffer files are pruned");
                string clip=Path.Combine(custom,"Повтор 1.mp4");
                Check(rec.ClipAsync(clip).GetAwaiter().GetResult()==clip&&new FileInfo(clip).Length>128,"real replay mux writes chosen path");
                Check(File.ReadAllLines(Path.Combine(cache,"list.txt")).SequenceEqual(new[]{"file 000000001.ts","file 000000002.ts"}),"replay is from keypress, not confirmation time");
                rec.BookmarkClip();
                string skipped=VideoFiles.Choose(null,"clip",folder,"Clip","mp4",d=>DialogResult.Cancel);
                rec.ReleaseClip();
                Check(skipped==null&&rec.Running,"canceling replay selection leaves rolling buffer active");
                Prune(rec,cache);
                Check(!File.Exists(seg(1))&&!File.Exists(seg(2)),"bookmarked segments released after the dialog");
            }finally{Set(rec,"proc",null);Set(rec,"cache",null);}
        }
    }
}
