// Compile together with Capture.cs, AudioCapture.cs, Studio.cs et al.; never capture personal data.
using System; using System.IO; using System.Linq; using System.Diagnostics; using System.Threading; using System.Windows.Forms; using System.Drawing;
internal static class ReplayInputTests {
 static void Check(bool yes,string s){if(!yes)throw new Exception(s);Console.WriteLine("OK "+s);}
 sealed class Tone:IAudioEndpoint {readonly double hz;long at;
   public Tone(bool mic){hz=mic?1040:440;}public void Start(){} public void Dispose(){}
   public void Pump(AudioTimeline line,long origin,double gain){long now=(AudioCapture.Clock100ns()-origin)*48000/10000000;
    while(at+480<=now) { byte[] b=new byte[960];for(int i=0;i<480;i++){short n=(short)(9000*Math.Sin(2*Math.PI*hz*(at+i)/48000.0));b[2*i]=(byte)n;b[2*i+1]=(byte)(n>>8);}
    line.Add(b,480,new PcmFormat(48000,1,16,false,2,0),origin+at*10000000/48000,origin,gain);at+=480;}
   }}
 static AudioCapture Audio(CaptureAudioMode mode){return AudioCapture.OpenForTest(mode,m=>new Tone(m));}
 static string Q(string s){return "\""+s+"\"";}
 static string Ffmpeg(string args,bool ok){using(var proc=Process.Start(new ProcessStartInfo(PortableMedia.Executable,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true})){
   string log=proc.StandardError.ReadToEnd();proc.WaitForExit();if(ok&&proc.ExitCode!=0)throw new Exception(log);return log;}}
 static int Main(){try{Go();Console.WriteLine("PASS");return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}}
 static void Go(){
 string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"LumoClipInput-"+Guid.NewGuid().ToString("N"))).FullName;
 Check(Capture.DesktopInput(30,null)=="-f gdigrab -framerate 30 -i desktop","whole desktop args unchanged");
 Check(Capture.DesktopInput(60,new Rectangle(-1920,-100,1920,1080))=="-f gdigrab -framerate 60 -offset_x -1920 -offset_y -100 -video_size 1920x1080 -i desktop","negative-origin secondary monitor args");
 Check(Capture.DesktopInput(30,new Rectangle(1920,100,2560,1440)).Contains("-offset_x 1920 -offset_y 100 -video_size 2560x1440 -i desktop"),"right secondary monitor args");
 using(var win=new Form()){win.Text="Lumo synthetic off-screen HWND";win.StartPosition=FormStartPosition.Manual;win.Location=new Point(-16000,-16000);win.ClientSize=new Size(96,64);win.ShowInTaskbar=false;
    string input="-f gdigrab -draw_mouse 0 -framerate 10 -i hwnd="+win.Handle.ToInt64();
    foreach(CaptureAudioMode mode in new[]{CaptureAudioMode.Off,CaptureAudioMode.SystemSound,CaptureAudioMode.SystemAndMicrophone}){
     using(var cap=new Capture()){
       cap.StartCore(root,"mp4",21,10,true,30,null,mode,input,Audio);
       var wait=Stopwatch.StartNew();
       while(!cap.HasReplay&&cap.Running&&wait.ElapsedMilliseconds<12000)Thread.Sleep(100);
       Check(cap.Running && cap.HasReplay,"actual offscreen GDI recording + real FFmpeg for "+mode+" "+cap.Error);
       Check(cap.ReplaySecondsAvailable>0&&cap.ReplaySecondsAvailable<30,"warm partial history");
       Thread.Sleep(520);
       cap.BookmarkClip();string dest=cap.ClipAsync().GetAwaiter().GetResult();Check(File.Exists(dest),"auto-save while capturing "+mode);
       Check(!Path.GetFileName(dest).StartsWith("Clip_30s_")&&System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(dest),@"^Clip_[1-9][0-9]?s_[0-9]{3}\.mp4$"),"automatic warmup name reflects actual retained duration: "+Path.GetFileName(dest));
       Check(cap.Running && cap.HasReplay,"continues after saving "+mode);
       cap.StopAsync().GetAwaiter().GetResult();
       string info=Ffmpeg("-hide_banner -nostdin -i "+Q(dest),false);
       Check(info.Contains("Video: h264")&&info.Contains("Audio: aac")== (mode!=CaptureAudioMode.Off),"stream metadata "+mode);
       Ffmpeg("-v error -xerror -nostdin -i "+Q(dest)+" -map 0:v:0 "+(mode!=CaptureAudioMode.Off?"-map 0:a:0 ":"")+"-f null -",true);
       Check(!cap.HasReplay && cap.ReplaySecondsAvailable==0,"reset availability after stop "+mode);
     }
    }
 }
 }}