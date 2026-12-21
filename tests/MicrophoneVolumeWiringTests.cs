using System;
using System.IO;
using System.Reflection;

// Stops the entry point when it reaches the audio factory. No recorder, display, or audio endpoint is opened.
internal static class MicrophoneVolumeWiringTests {
    static void Check(bool yes,string message) { if(!yes)throw new Exception(message); }
    static void Run(MethodInfo start,string folder,CaptureAudioMode mode,string configured,string expected,bool replay,int? volume,int expectedVolume) {
        AudioCapture.LastId="not-called"; AudioCapture.Calls=0; AudioCapture.LastVolume=int.MinValue;
        using(var capture=new Capture()) {
            try {
                start.Invoke(capture,new object[]{folder,"mp4",20,30,replay,30,null,mode,null,configured,volume.HasValue ? (object)volume.Value : Type.Missing});
                throw new Exception("Test audio factory did not stop Start");
            } catch(TargetInvocationException ex) { if(!(ex.InnerException is TestFactoryStop))throw; }
        }
        Check(AudioCapture.Calls==1 && AudioCapture.LastMode==mode && AudioCapture.LastId==expected &&
                AudioCapture.LastVolume==expectedVolume, "Wrong ID or volume forwarded to audio factory");
        Console.WriteLine("OK "+mode+" "+(replay?"replay":"record")+" "+(expected??"default/no microphone")+" "+expectedVolume+"%");
    }
    static int Main(string[] args) {
        try {
            var start=typeof(Capture).GetMethod("Start");
            var parameters=start.GetParameters();
            Check(parameters.Length==11 && parameters[10].Name=="microphoneVolume" && parameters[10].IsOptional &&
                    object.Equals(parameters[10].DefaultValue,100), "Capture.Start is missing optional microphoneVolume defaulting to 100");
            Run(start,args[0],CaptureAudioMode.SystemAndMicrophone,"test-device-A","test-device-A",false,137,137);
            Run(start,args[0],CaptureAudioMode.SystemAndMicrophone,"test-device-B","test-device-B",true,200,200);
            Run(start,args[0],CaptureAudioMode.SystemAndMicrophone,"test-device-A","test-device-A",false,0,0);
            Run(start,args[0],CaptureAudioMode.SystemAndMicrophone,null,null,false,null,100);
            Run(start,args[0],CaptureAudioMode.SystemSound,"test-device-B",null,false,199,100);
            Run(start,args[0],CaptureAudioMode.Off,"test-device-B",null,true,20,100);
            return 0;
        } catch(Exception ex) { Console.Error.WriteLine(ex.Message);return 1; }
    }
}

public enum CaptureAudioMode { Off,SystemSound,SystemAndMicrophone }
internal sealed class TestFactoryStop : Exception {}
internal sealed class AudioCapture : IDisposable {
    internal static string LastId; internal static int Calls,LastVolume; internal static CaptureAudioMode LastMode;
    internal bool Failed { get {return false;} }
    internal string Error { get {return null;} }
    internal string InputArguments { get {throw new Exception("Unexpected encoder setup");} }
    internal static AudioCapture Open(CaptureAudioMode mode,string microphoneId=null,int microphoneVolume=100) {
        ++Calls;LastId=microphoneId;LastMode=mode;LastVolume=microphoneVolume;throw new TestFactoryStop();
    }
    internal static string OutputArguments(AudioCapture audio) { throw new Exception("Unexpected encoder setup"); }
    public void Dispose() {}
}
internal static class PortableMedia {
    public static string Executable {get {return "UNUSED-mock-encoder.exe";}}
}
internal static class VideoFiles {
    internal static string NewTarget(string dest,string ext) {return dest;}
}