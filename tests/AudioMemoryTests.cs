using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

internal static class AudioMemoryTests
{
    static readonly PcmFormat Stereo=new PcmFormat(48000,2,16,false,4,0);
    static readonly PcmFormat Mono44=new PcmFormat(44100,1,16,false,2,0);
    const long Epoch=20000000;
    static long Timestamp(long frame){return Epoch+frame*10000000/48000;}
    static long RingBytes(AudioTimeline ring){
        long n=0;
        foreach(var f in typeof(AudioTimeline).GetFields(BindingFlags.Instance|BindingFlags.NonPublic))
            if(f.FieldType==typeof(float[])) n+=sizeof(float)*((float[])f.GetValue(ring)).LongLength;
        return n;
    }
    static void Check(bool yes,string s){if(!yes)throw new Exception(s);}
    static byte[] Frames(int n,int channels,int phase) {
        byte[] bytes=new byte[n*channels*2];
        for(int i=0;i<n;i++)for(int c=0;c<channels;c++){
            short level=(short)((int)(Math.Sin((phase+i)*(.057+c*.030))*9000));
            int p=(i*channels+c)*2;bytes[p]=(byte)level;bytes[p+1]=(byte)(level>>8);
        }
        return bytes;
    }
    static void Write(AudioTimeline desktop,AudioTimeline mic,Stream to,int frames){
        byte[] b=new byte[480*4];
        while(frames>0){
            int n=Math.Min(480,frames);
            desktop.Render(b,n,mic);to.Write(b,0,n*4);frames-=n;
        }
    }
    static int Main(string[] args){
      try{
        bool optimizedRequired=args.Length>0&&args[0]=="--optimized";
        var desk=new AudioTimeline();var mic=new AudioTimeline();
        long one=RingBytes(desk),pair=RingBytes(desk)+RingBytes(mic),steady;
        string digest;
        using(var pcm=new MemoryStream())using(var sha=SHA256.Create()){
            for(int tick=0;tick<600;tick++){ // Six seconds of packet jitter, silence and stereo mix.
                long t=tick*480L;
                if(tick%9!=0) desk.Add(Frames(480,2,tick*480),480,Stereo,Timestamp(t+10),Epoch,.72);
                if(tick%7!=0) mic.Add(Frames(441,1,tick*441),441,Mono44,Timestamp(t-33),Epoch,2.4);
                if(tick>=7) Write(desk,mic,pcm,480);
            }
            steady=RingBytes(desk)+RingBytes(mic);
            Write(desk,mic,pcm,4093); // place both heads mid-ring, then wrap/grow.
            long head=desk.Head;
            desk.Add(Frames(721,2,40),721,Stereo,Timestamp(head-37),Epoch,.72);
            mic.Add(Frames(730,2,180),730,Stereo,Timestamp(head+11331),Epoch,2.4);
            desk.Add(Frames(533,2,70),533,Stereo,Timestamp(head+15013),Epoch,.72);
            mic.Add(Frames(530,2,108),530,Stereo,Timestamp(head+47031),Epoch,3.8);
            desk.Add(Frames(1200,2,136),1200,Stereo,Timestamp(head+191401),Epoch,.72); // tail beyond old cap is clipped.
            desk.Add(Frames(480,2,146),480,Stereo,Timestamp(head+202040),Epoch,.72); // entirely beyond the old cap.
            Write(desk,mic,pcm,192480);
            Check(desk.Head==mic.Head,"desktop and mic timeline drifted");
            pcm.Position=0;digest=BitConverter.ToString(sha.ComputeHash(pcm)).Replace("-","");
        }
        Console.WriteLine("SINGLE_INITIAL="+one);
        Console.WriteLine("DUAL_INITIAL="+pair);
        Console.WriteLine("DUAL_STEADY="+steady);
        Console.WriteLine("DUAL_LAG_STRESS="+(RingBytes(desk)+RingBytes(mic)));
        Console.WriteLine("PCM_SHA256="+digest);
        if(optimizedRequired){
            Check(one==96000&&steady<=192000,"normal stereo timelines exceed the 250ms memory budget");
            Check(RingBytes(desk)<=1536000&&RingBytes(mic)<=1536000,"hard four-second limit changed");
        }
        return 0;
      }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}