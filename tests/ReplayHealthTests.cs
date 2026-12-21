// Production ClipAsync with a real FFmpeg backend, but only generated video/audio.
using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;

internal static class ReplayHealthTests {
 static void Check(bool yes,string s){if(!yes)throw new Exception(s);Console.WriteLine("OK "+s);}
 const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
 static void Set(object o,string name,object v){o.GetType().GetField(name,Hidden).SetValue(o,v);}
 static string Q(string p){return "\""+p+"\"";}
 static string Run(string exe,string args,bool ok){using(var p=Process.Start(new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true})){
    string log=p.StandardError.ReadToEnd(); p.WaitForExit(); if(ok && p.ExitCode!=0)throw new Exception(log);return log;
 }}
 static void Verify(string engine,string file,bool audio,int lo,int hi){
    string probe=Run(engine,"-hide_banner -nostdin -i "+Q(file),false);
    Check(probe.Contains("Video: h264") && probe.Contains("Audio: aac")==audio,"stream layouts "+Path.GetExtension(file)+" "+audio);
    var m=Regex.Match(probe,@"Duration:\s*(\d+):(\d+):([\d.]+)");
    double d=m.Success?double.Parse(m.Groups[3].Value,CultureInfo.InvariantCulture):-1;
    Check(d>=lo && d<=hi,"duration "+d+" requested window "+lo+".."+hi);
    Run(engine,"-v error -xerror -nostdin -i "+Q(file)+" -map 0:v:0 "+(audio?"-map 0:a:0 ":"")+"-f null -",true);
 }
 static int Main(string[] args){try{Go(args);Console.WriteLine("PASS");return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}}
 static void Go(string[] args){string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"LumoClipQA-"+Guid.NewGuid().ToString("N"))).FullName;
 string engine=args[0],image=args[1]; Assembly app=Assembly.Load(File.ReadAllBytes(image));Type cap=app.GetType("Capture");
 string raw=Path.Combine(root,"fixture.rgb");File.WriteAllBytes(raw,Enumerable.Range(0,32*32*3*10).Select(n=>(byte)(n*79)).ToArray());
 foreach(string ext in new[]{"mp4","mov","mkv"}){
 string cache=Directory.CreateDirectory(Path.Combine(root,"parts-"+ext)).FullName, pattern=Q(Path.Combine(cache,"%09d.ts"));
 bool sound=ext!="mov";Run(engine,"-hide_banner -loglevel error -nostdin -f rawvideo -pix_fmt rgb24 -s 32x32 -framerate 10 -stream_loop -1 -i "+Q(raw)+(sound?" -f lavfi -i sine=frequency=660:sample_rate=48000":"")+" -t 34 -pix_fmt yuv420p -c:v libx264 -preset ultrafast -g 10 -sc_threshold 0 "+(sound?"-c:a aac":"-an")+" -f segment -segment_time 1 -reset_timestamps 1 "+pattern,true);
 var segments=Directory.GetFiles(cache,"*.ts").OrderBy(x=>x,StringComparer.Ordinal).ToArray();Check(segments.Length==34,"34 generated complete pieces");
 string tail=Path.Combine(cache,"000000034.ts");File.WriteAllBytes(tail,new byte[0]);
 if(ext=="mp4") {File.WriteAllText(Path.Combine(root,"Clip_15s_041.mkv"),"prior"); File.WriteAllText(Path.Combine(root,"Clip_4s_bad.mp4"),"ignore"); File.WriteAllText(Path.Combine(root,"Clip_9001s_999.mp4"),"ignore");}
 object rec=Activator.CreateInstance(cap);using(var own=Process.GetCurrentProcess()){Set(rec,"proc",own);Set(rec,"cache",cache);Set(rec,"folder",root);Set(rec,"ext",ext);Set(rec,"seconds",30);
 try{
 var watch=Stopwatch.StartNew();cap.GetMethod("BookmarkClip").Invoke(rec,null);
 string path=Path.Combine(root,"Клип без ожидания "+ext+"."+ext);var task=(Task<string>)cap.GetMethod("ClipAsync").Invoke(rec,new object[]{path}); string got=task.GetAwaiter().GetResult();
 Check(got==path && watch.ElapsedMilliseconds<4000,"no future segment needed"); Verify(engine,got,sound,29,31);
 // A second key press while the active segment has data: clip remains anchored if the picker is slow.
 File.Copy(segments[33],tail,true); cap.GetMethod("BookmarkClip").Invoke(rec,null);
 string later=Path.Combine(cache,"000000035.ts");File.Copy(segments[33],later);
 string named=Path.Combine(root,"Второй "+ext+"."+ext);
 ((Task<string>)cap.GetMethod("ClipAsync").Invoke(rec,new object[]{named})).GetAwaiter().GetResult();
 Verify(engine,named,sound,29,31);
 if(ext=="mp4"){ string auto1=((Task<string>)cap.GetMethod("ClipAsync").Invoke(rec,new object[]{null})).GetAwaiter().GetResult();
  Check(Path.GetFileName(auto1)=="Clip_30s_042.mp4","serial number across durations and formats");
  string auto2=((Task<string>)cap.GetMethod("ClipAsync").Invoke(rec,new object[]{null})).GetAwaiter().GetResult();Check(Path.GetFileName(auto2)=="Clip_30s_043.mp4","two rapid consecutive saves without overwriting");
 Check(File.ReadAllText(Path.Combine(root,"Clip_15s_041.mkv"))=="prior","existing clip not overwritten");
 Check(!Directory.EnumerateFiles(root,".lumo-*").Any(),"no partially exported clip remains");
 string broken=Path.Combine(cache,"000000036.ts");File.WriteAllBytes(broken,File.ReadAllBytes(segments[33]).Take(5*188).ToArray());
 string safe=((Task<string>)cap.GetMethod("ClipAsync").Invoke(rec,new object[]{null})).GetAwaiter().GetResult();
 Verify(engine,safe,sound,28,31); Check(true,"incomplete first H.264 frame in open tail does not spoil a playable clip");
 }
 }finally {Set(rec,"proc",null);Set(rec,"cache",null);}
 }}
 }
}