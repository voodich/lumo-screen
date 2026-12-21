using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
public class AudioEngineTests {
  static int checks;
  static void Check(bool yes,string s){if(!yes)throw new Exception(s);Console.WriteLine("OK "+s); checks++;}
  class Tone : IAudioEndpoint {
    readonly int hz; long origin; int sent; public Tone(bool mic){hz=mic?880:440;}
    public void Start(){origin=AudioCapture.Clock100ns();}
    public void Pump(AudioTimeline line,long epoch,double gain){
      int now=(int)((AudioCapture.Clock100ns()-origin)*48000/10000000);
      for(;sent+480<=now;sent+=480){byte[] b=new byte[960];
        for(int n=0;n<480;n++){short x=(short)(9000*Math.Sin(2*Math.PI*hz*(sent+n)/48000.0));b[n*2]=(byte)x;b[n*2+1]=(byte)(x>>8);}
        line.Add(b,480,new PcmFormat(48000,1,16,false,2,0),origin+sent*10000000L/48000,epoch,gain);
      }
    }
    public void Dispose(){}
  }
  static double Level(byte[] data,int pos,int count,int hz){double x=0,y=0;for(int i=0;i<count;i++){double s=BitConverter.ToInt16(data,pos+4*i)/32768.0;double angle=2*Math.PI*hz*i/48000.0;x+=s*Math.Cos(angle);y+=s*Math.Sin(angle);}return 2*Math.Sqrt(x*x+y*y)/count;}
  static int Main(string[] args){try{
    Check(AudioCapture.Open(CaptureAudioMode.Off)==null,"no sound opens no device");
    Check(AudioCapture.OutputArguments(null).Trim()=="-an","no audio map");
    bool requestedMic=false;bool refused=false;
    try{using(var a=AudioCapture.OpenForTest(CaptureAudioMode.SystemAndMicrophone,delegate(bool m){requestedMic|=m;if(m)throw new IOException("fake denial");return new Tone(false);})){}}
    catch(IOException){refused=true;}Check(requestedMic&&refused,"mic open failure reported, no silent fallback");
    for(int mode=1;mode<=2;mode++){int requests=0;int m=mode;
      using(var a=AudioCapture.OpenForTest((CaptureAudioMode)m,delegate(bool mic){requests++;return new Tone(mic);}))
      {
        string output=Path.Combine(args[1],"test-mode"+mode+".wav");
        var p=new Process();p.StartInfo=new ProcessStartInfo(args[0],"-hide_banner -loglevel error -n "+a.InputArguments+" -map 0:a:0 -t 1.0 -c:a pcm_s16le \""+output+"\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};p.Start();if(!p.WaitForExit(9000)){p.Kill();throw new Exception("named pipe timeout");}
        Check(p.ExitCode==0,"bundled ffmpeg reads named pipe "+mode+" "+p.StandardError.ReadToEnd());p.Dispose();
        Thread.Sleep(120);Check(!a.Failed,"normal reader close is not an audio device failure: "+a.Error);Check(requests==mode,"only explicitly selected endpoints opened");
        var data=File.ReadAllBytes(output);int offset=-1;for(int i=0;i<200;i++)if(data[i]==100&&data[i+1]==97&&data[i+2]==116&&data[i+3]==97){offset=i+8;break;}
        Check(offset>0&&data.Length-offset>=48000*4,"stereo frames");
        double desk=Level(data,offset+9600*4,24000,440),micLevel=Level(data,offset+9600*4,24000,880);
        Check(desk>0.08 && (mode==1?micLevel<0.015:micLevel>0.08),"PC/mic spectral isolation "+mode+" "+desk+" "+micLevel);
      }
    }
    string picture=Path.Combine(args[1],"test.bmp");using(var image=new System.Drawing.Bitmap(64,64)){image.SetPixel(0,0,System.Drawing.Color.Blue);image.Save(picture,System.Drawing.Imaging.ImageFormat.Bmp);}
    foreach(string extension in new string[]{"mp4","mkv","mov","ts"}) {
        using(var audio=AudioCapture.OpenForTest(CaptureAudioMode.SystemAndMicrophone,delegate(bool m){return new Tone(m);})) {
            string dest=Path.Combine(args[1],"mux."+extension);
            string cli="-hide_banner -loglevel error -n -loop 1 -framerate 10 -i \""+picture+"\" "+audio.InputArguments+" "+AudioCapture.OutputArguments(audio)+" -c:v libx264 -preset ultrafast -t 1.0 \""+dest+"\"";
            using(var mux=Process.Start(new ProcessStartInfo(args[0],cli){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true})){if(!mux.WaitForExit(9000)){mux.Kill();throw new Exception("mux timeout");}Check(mux.ExitCode==0,"portable mux "+extension+" "+mux.StandardError.ReadToEnd());}
            string decode=Path.Combine(args[1],extension+"-decoded.wav");using(var p=Process.Start(new ProcessStartInfo(args[0],"-hide_banner -loglevel error -n -i \""+dest+"\" -map 0:a:0 -c:a pcm_s16le \""+decode+"\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true})){if(!p.WaitForExit(8000)){p.Kill();throw new Exception("decode timeout");}Check(p.ExitCode==0,"decode from "+extension+" "+p.StandardError.ReadToEnd());}
            var data=File.ReadAllBytes(decode);int off=Array.IndexOf(data,(byte)100);int k=0;
            for(;k+8<data.Length;k++)if(data[k]==100&&data[k+1]==97&&data[k+2]==116&&data[k+3]==97){off=k+8;break;}
            Check(Level(data,off+10000*4,14400,440)>.08&&Level(data,off+10000*4,14400,880)>.08,"decoded both channels in "+extension);
        }
    }
    var conv=new AudioTimeline(); var floats=new byte[441*8];
    for(int i=0;i<441;i++){Array.Copy(BitConverter.GetBytes(0.5f),0,floats,i*8,4);Array.Copy(BitConverter.GetBytes(-0.25f),0,floats,i*8+4,4);}
    conv.Add(floats,441,new PcmFormat(44100,2,32,true,8,3),100000,100000,1);
    byte[] pcm=new byte[480*4];conv.Render(pcm,480); Check(BitConverter.ToInt16(pcm,0)==16384&&BitConverter.ToInt16(pcm,pcm.Length-2)==-8192,"44.1k stereo floats -> 48k stereo PCM");
    var surround=new PcmFormat(48000,6,16,false,12,63);byte[] surroundBuf=new byte[12];surroundBuf[5]=64;float left,right;surround.Stereo(surroundBuf,0,out left,out right);Check(left>.34f&&right>.34f,"center dialog routed to both ears");
    var q=new AudioTimeline();byte[] hi=new byte[]{255,127};for(int i=0;i<2;i++)q.Add(hi,1,new PcmFormat(48000,1,16,false,2,0),1000000,1000000,1.0);byte[] oq=new byte[4];q.Render(oq,1);Check(BitConverter.ToInt16(oq,0)==32767,"overload saturates rather than wrapping");
    var empty=new AudioTimeline();byte[] silence=new byte[1920];empty.Render(silence,480);Check(Array.TrueForAll(silence,x=>x==0),"idle engine renders silence, not a stalled buffer");
    Console.WriteLine(checks+" passed");return 0;
  }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}