using System;
using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
class PortableSmoke
{
    static string Q(string p) { return "\""+p+"\""; }
    const BindingFlags Pub=BindingFlags.Public | BindingFlags.Instance, Hidden=BindingFlags.Instance | BindingFlags.NonPublic;
    static Type capture;
    static Assembly app;
    static string dir;
    static string CaptureOutput(string filename) { return Path.Combine(dir,filename); }
    static void Check(bool ok,string s) {if(!ok) throw new Exception(s);Console.WriteLine("OK "+s);}
    static void Set(object o,string field,object value){capture.GetField(field,Hidden).SetValue(o,value);}
    static object Call(object o,string name,params object[] values){return capture.GetMethod(name,Pub|Hidden).Invoke(o,values);}
    static void MakeFixture(string p) {
        byte[] frame = new byte[96*64*3];
        using(var s=File.Open(p,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            for(int i=0;i<20;i++) {for(int j=0;j<frame.Length;j++)frame[j]=(byte)((i*27+j/4)%250);s.Write(frame,0,frame.Length);}
    }
    static void CheckMovie(string exe,string movie) {
        using(var p=Process.Start(new ProcessStartInfo(exe,"-hide_banner -loglevel error -nostdin -i "+Q(movie)+" -map 0:v:0 -f null -") {UseShellExecute=false,CreateNoWindow=true})) {
            p.WaitForExit(); Check(p.ExitCode==0 && new FileInfo(movie).Length>128,"decode "+Path.GetFileName(movie));
        }
    }
    static void CheckGui(string image,string dir) {
        if(Environment.GetEnvironmentVariable("LUMO_TEST_SKIP_GUI")=="1") {Console.WriteLine("GUI SKIP: background-only test");return;} if(Process.GetProcessesByName("LumoScreen").Length!=0) {Console.WriteLine("GUI SKIP: existing user instance");return;}
        using(var ui=Process.Start(new ProcessStartInfo(image) {WorkingDirectory=dir,UseShellExecute=false,WindowStyle=ProcessWindowStyle.Hidden})) {
            try {
                if(!ui.WaitForInputIdle(10000)) throw new Exception("No input idle");
                // EnumWindows also sees a main window if started hidden; do not capture its contents.
                IntPtr handle=IntPtr.Zero;
                for(int i=0;i<40 && handle==IntPtr.Zero;i++) {
                    EnumWindows(delegate(IntPtr h, IntPtr x){uint owner; GetWindowThreadProcessId(h,out owner); if(owner==(uint)ui.Id){
                        var t=new StringBuilder(160); GetWindowText(h,t,t.Capacity); if(t.ToString()=="Lumo Screen"){handle=h; return false;}
                    }return true;},IntPtr.Zero);
                    if(handle==IntPtr.Zero)Thread.Sleep(100);
                }
                Check(handle!=IntPtr.Zero,"actual GUI: Lumo Screen main window");
                PostMessage(handle,0x10,IntPtr.Zero,IntPtr.Zero);
                Check(ui.WaitForExit(6000)&&ui.ExitCode==0,"GUI closes normally");
            } finally {if(!ui.HasExited) {ui.Kill(); ui.WaitForExit();}}
        }
    }
    delegate bool WindowVisitor(IntPtr h,IntPtr ctx);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visitor, IntPtr ctx);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
    static void CheckFirstUse(string root) {
        string profile=Directory.CreateDirectory(Path.Combine(root,"First run")).FullName;
        string videos=Directory.CreateDirectory(Path.Combine(profile,"Videos")).FullName;
        string local=Directory.CreateDirectory(Path.Combine(profile,"Local")).FullName;
        string wanted=Path.Combine(videos,"Lumo Screen");
        if (Directory.Exists(wanted)) throw new Exception("Test profile wasn't empty");
        var vf=app.GetType("VideoFiles",true);
        var init=vf.GetMethod("InitialFolder",BindingFlags.Static|BindingFlags.NonPublic,null,
            new Type[]{typeof(string),typeof(string),typeof(string),typeof(string)},null);
        object chosen=init.Invoke(null,new object[]{null,videos,profile,local});
        Check(String.Equals(wanted,chosen as string,StringComparison.OrdinalIgnoreCase) && Directory.Exists(wanted),"fresh test profile creates Videos/Lumo Screen");
        var media=app.GetType("PortableMedia",true);
        var resolve=media.GetMethod("Resolve",BindingFlags.Static|BindingFlags.NonPublic);
        var field=media.GetField("imageLock",BindingFlags.Static|BindingFlags.NonPublic);
        string file=(string)resolve.Invoke(null,new object[]{local});
        long bytes=new FileInfo(file).Length;
        Check(bytes>1024*1024 && file.StartsWith(local+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"first use self-extracts FFmpeg into an empty per-user cache");
        ((FileStream)field.GetValue(null)).Dispose();field.SetValue(null,null);
        File.WriteAllText(file,"deliberately damaged fixture",Encoding.ASCII);
        string restored=(string)resolve.Invoke(null,new object[]{local});
        Check(restored==file && new FileInfo(file).Length==bytes,"damaged private cache automatically repaired and checksum reverified");
        ((FileStream)field.GetValue(null)).Dispose();field.SetValue(null,null);
        File.Delete(restored); // Only our disposable private cache fixture.
    }
    static int Main(string[] args) {
        try {
            string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"Lumo-test-"+Guid.NewGuid().ToString("N"))).FullName;
            string clean=Directory.CreateDirectory(Path.Combine(root,"clean")).FullName;
            dir=Directory.CreateDirectory(Path.Combine(root,"Видео с пробелами")).FullName;
            string image=Path.Combine(clean,"LumoScreen.exe");File.Copy(Path.GetFullPath(args[0]),image);
            Environment.CurrentDirectory=clean; Environment.SetEnvironmentVariable("PATH","");
            Environment.SetEnvironmentVariable("HTTPS_PROXY","http://127.0.0.1:1");
            Environment.SetEnvironmentVariable("HTTP_PROXY","http://127.0.0.1:1");
            Check(Directory.GetFiles(clean).Length==1,"clean folder holds only the release EXE; empty PATH");
            CheckGui(image,clean);
            app=Assembly.Load(File.ReadAllBytes(image));capture=app.GetType("Capture",true); CheckFirstUse(root);
            string engine=(string)app.GetType("PortableMedia").GetProperty("Executable").GetValue(null,null);
            Check(File.Exists(engine) && Path.GetFileName(engine)=="ffmpeg.exe" && !engine.StartsWith(clean,StringComparison.OrdinalIgnoreCase),"verified embedded backend outside application folder");
            // Exercise the real Windows GDI device against ONLY a blank hidden window owned
            // by this test process. The frame is discarded; no user desktop or file is captured.
            using (var dummy=new System.Windows.Forms.Form()) {
                dummy.Text="Lumo synthetic capture fixture";dummy.ShowInTaskbar=false;
                dummy.ClientSize=new System.Drawing.Size(96,64);
                dummy.StartPosition=System.Windows.Forms.FormStartPosition.Manual;
                dummy.Location=new System.Drawing.Point(-16000,-16000);
                string probe="-v error -nostdin -f gdigrab -draw_mouse 0 -framerate 10 -i hwnd="+dummy.Handle.ToInt64()
                    +" -frames:v 1 -vf pad=ceil(iw/2)*2:ceil(ih/2)*2 -pix_fmt yuv420p -c:v libx264 -preset ultrafast -f null -";
                using(var p=Process.Start(new ProcessStartInfo(engine,probe){UseShellExecute=false,CreateNoWindow=true})) {
                    if(!p.WaitForExit(10000)) {p.Kill(); throw new Exception("GDI timed out");}
                    Check(p.ExitCode==0,"real GDI acquires and encodes a frame ONLY from our blank hidden test window");
                }
            }
            string fixture=Path.Combine(root,"input.rgb");MakeFixture(fixture);
            string source="-re -stream_loop -1 -f rawvideo -pix_fmt rgb24 -s 96x64 -framerate 10 -i "+Q(fixture)+" -an -vf pad=ceil(iw/2)*2:ceil(ih/2)*2 -pix_fmt yuv420p -c:v libx264 -preset ultrafast -crf 21 -g 10 -sc_threshold 0 ";
            string recording=CaptureOutput("Моя запись.mp4");var output=Activator.CreateInstance(capture);
            Set(output,"output",recording);Set(output,"folder",dir);Set(output,"ext","mp4");
            var child=(Process)Call(output,"Launch",source+Q(recording),dir);Set(output,"proc",child);Thread.Sleep(2300);
            Check(((Task<string>)Call(output,"StopAsync")).GetAwaiter().GetResult()==recording,"recording stops/saves selected filename");
            CheckMovie(engine,recording);
            // Exercise the non-MP4 output containers and actual audio preservation, without capturing any user's screen.
            foreach (string ext in new[]{"mkv","mov"}) {
                string av=CaptureOutput("Тест со звуком."+ext);
                string gen="-hide_banner -loglevel error -nostdin -f rawvideo -pix_fmt rgb24 -s 96x64 -framerate 10 -i "+Q(fixture)
                    +" -f lavfi -i sine=frequency=440:duration=1 -t 1 -c:v libx264 -pix_fmt yuv420p -c:a aac "+Q(av);
                using(var p=Process.Start(new ProcessStartInfo(engine,gen){UseShellExecute=false,CreateNoWindow=true})) {
                    p.WaitForExit(); Check(p.ExitCode==0,"mux H.264/AAC into "+ext);
                }
                CheckMovie(engine,av);
                if(ext=="mkv") {
                    string small=CaptureOutput("Со звуком сжато.mp4");
                    app.GetType("Compress").GetMethod("Encode",BindingFlags.Static|BindingFlags.NonPublic)
                        .Invoke(null,new object[]{av,small,2,1,CancellationToken.None,new Progress<int>()});
                    using(var p=Process.Start(new ProcessStartInfo(engine,"-v error -nostdin -i "+Q(small)+" -map 0:a:0 -f null -"){UseShellExecute=false,CreateNoWindow=true})) {
                        p.WaitForExit(); Check(p.ExitCode==0,"existing audio survives compression and decodes");
                    }
                }
            }
            string cache=Directory.CreateDirectory(Path.Combine(root,"segments")).FullName;
            string clip=CaptureOutput("Мой клип.mp4");var replay=Activator.CreateInstance(capture);
            Set(replay,"cache",cache);Set(replay,"folder",dir);Set(replay,"ext","mp4");Set(replay,"seconds",2);
            var replayProc=(Process)Call(replay,"Launch",source+"-f segment -segment_time 1 -reset_timestamps 1 %09d.ts",cache);
            Set(replay,"proc",replayProc);
            try {
                for(int i=0;i<100 && Directory.GetFiles(cache,"*.ts").Length<3;i++) Thread.Sleep(100);
                Call(replay,"BookmarkClip");Thread.Sleep(1400);
                Check(((Task<string>)Call(replay,"ClipAsync",clip)).GetAwaiter().GetResult()==clip,"bookmark + save replay to chosen destination");
            } finally {((Task<string>)Call(replay,"StopAsync")).GetAwaiter().GetResult();}
            CheckMovie(engine,clip);
            foreach(var preset in new[]{2,0}) {
                string compressed=CaptureOutput("Сжато "+preset+".mp4");
                string result=(string)app.GetType("Compress").GetMethod("Encode",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{recording,compressed,preset,1,CancellationToken.None,new Progress<int>()});
                Check(result==compressed,"compress returns chosen filename preset "+preset);
                CheckMovie(engine,compressed);
            }
            Check(Directory.GetFiles(clean).Length==1 && File.Exists(Path.Combine(Path.GetDirectoryName(engine),"FFmpeg-LICENSE.txt")),"license installed, clean app directory still single EXE");
            File.Delete(image); File.Delete(fixture); // Retain just the small generated media as evidence.
            Console.WriteLine("Synthetic videos in "+dir);return 0;
        } catch(Exception e) {while(e.InnerException!=null)e=e.InnerException;Console.Error.WriteLine(e);return 1;}
    }
}
