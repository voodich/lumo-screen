using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Linq;
internal static class MicrophoneVolumeTests {
    static int checks;
    static void Check(bool yes,string s){if(!yes)throw new Exception(s);Console.WriteLine("OK "+s); checks++;}
    sealed class Tone : IAudioEndpoint {
        readonly int frequency,level; long origin;int sent;
        internal Tone(bool mic){frequency=mic?880:440;level=mic?980:3270;}
        public void Start(){origin=AudioCapture.Clock100ns();}
        public void Pump(AudioTimeline line,long epoch,double gain){
            int now=(int)((AudioCapture.Clock100ns()-origin)*48000/10000000);
            for(;sent+480<=now;sent+=480){
                byte[] b=new byte[960];
                for(int i=0;i<480;i++){
                    short x=(short)(level*Math.Sin(2*Math.PI*frequency*(sent+i)/48000.0));b[2*i]=(byte)x;b[2*i+1]=(byte)(x>>8);
                }
                line.Add(b,480,new PcmFormat(48000,1,16,false,2,0),origin+sent*10000000L/48000,epoch,gain);
            }
        }
        public void Dispose(){}
    }
    static double Level(byte[] data,int pos,int count,int hz){
        double x=0,y=0;
        for(int i=0;i<count;i++){double s=BitConverter.ToInt16(data,pos+4*i)/32768.0;double angle=2*Math.PI*hz*i/48000.0;x+=s*Math.Cos(angle);y+=s*Math.Sin(angle);}
        return 2*Math.Sqrt(x*x+y*y)/count;
    }
    static double[] Run(string[] args,CaptureAudioMode mode,int level,bool micExpected){
        int micRequests=0;
        using(var audio=AudioCapture.OpenForTest(mode,"unit microphone ID",level,(isMic,id)=>{
            if(isMic){if(id!="unit microphone ID")throw new Exception("selected microphone changed");micRequests++;}
            return new Tone(isMic);
        })){
            string path=Path.Combine(args[1],mode+"_"+level+".wav");
            var p=Process.Start(new ProcessStartInfo(args[0],"-hide_banner -loglevel error -n "+audio.InputArguments+" -map 0:a:0 -t 0.8 -c:a pcm_s16le \""+path+"\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true});
            using(p){if(!p.WaitForExit(9000)){p.Kill();throw new Exception("Synthetic named pipe timeout");}if(p.ExitCode!=0)throw new Exception(p.StandardError.ReadToEnd());}
            Check(micRequests==(micExpected?1:0),"expected mic open count "+mode+" at "+level+"%");
            byte[] wave=File.ReadAllBytes(path);
            int k=0;
            for(;k+8<wave.Length;k++)if(wave[k]==100&&wave[k+1]==97&&wave[k+2]==116&&wave[k+3]==97)break;
            return new double[]{Level(wave,k+8+7200*4,19200,440),Level(wave,k+8+7200*4,19200,880)};
        }
    }
    static bool Near(double a,double b){return Math.Abs(a-b)<0.0015;}
    static short PeakSample(short pc,short mic,double gain){
        var m=new AudioTimeline();var v=new AudioTimeline();
        var fmt=new PcmFormat(48000,1,16,false,2,0);
        m.Add(BitConverter.GetBytes(pc),1,fmt,0,0,1.0);v.Add(BitConverter.GetBytes(mic),1,fmt,0,0,gain);
        byte[] pcm=new byte[4];m.Render(pcm,1,v);
        if(m.Head!=1||v.Head!=1)throw new Exception("timeline cursor drift");
        return BitConverter.ToInt16(pcm,0);
    }
    static int Main(string[] args){try {
        Check(AudioCapture.OpenForTest(CaptureAudioMode.Off,"unused ID",800,(mic,id)=>{throw new Exception("No audio requested");})==null,"no-sound ignores the slider");
        foreach(int bad in new[]{-1,801}){
            bool rejected=false;try{AudioCapture.OpenForTest(CaptureAudioMode.SystemAndMicrophone,null,bad,(mic,id)=>{throw new Exception("Invalid value opened input");});}catch(ArgumentOutOfRangeException){rejected=true;}
            Check(rejected,"range rejects "+bad);
        }
        var system=Run(args,CaptureAudioMode.SystemSound,800,false);
        var zero=Run(args,CaptureAudioMode.SystemAndMicrophone,0,false);
        var normal=Run(args,CaptureAudioMode.SystemAndMicrophone,100,true);
        var boosted=Run(args,CaptureAudioMode.SystemAndMicrophone,250,true);
        var maximum=Run(args,CaptureAudioMode.SystemAndMicrophone,800,true);
        Check(Near(system[0],3270/32768.0)&&Near(system[1],0),"system-only remains at unity and has no mic spectrum");
        Check(Near(zero[0],normal[0])&&Near(zero[1],0),"zero silences mic while retaining original PC mix level");
        Check(Near(normal[0],3270/32768.0*0.72)&&Near(normal[1],980/32768.0*0.72),"100% is unchanged");
        Check(Near(boosted[0],normal[0])&&Near(maximum[0],normal[0]),"PC level is unchanged regardless of the mic slider");
        Check(Near(boosted[1],2.5*normal[1])&&Near(maximum[1],8.0*normal[1]),"250/800% give correct voice gain when there is headroom");
        short hi=PeakSample(24100,32760,8),lo=PeakSample(-24100,-32760,8);
        Check(hi>24100&&hi<32765&&lo<-24100&&lo>-32766,"boosted loud input fits without PCM rail saturation or overflow");
        Check(PeakSample(0,1000,2)==2000&&PeakSample(14000,0,8)==14000,"limiter leaves quiet mic and PC-only waveform untouched");
        Console.WriteLine(checks+" passed; synthetic audio only");return 0;
    } catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}