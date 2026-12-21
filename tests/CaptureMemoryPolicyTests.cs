using System;
using System.Drawing;
using System.Reflection;

// Pure policy checks; the test does not open a monitor, microphone, or encoder.
internal static class CaptureMemoryPolicyTests {
    static MethodInfo policy;
    static void Check(bool enabled,bool replay,Rectangle? bounds,int fps,int cpu,string scenario) {
        bool actual=(bool)policy.Invoke(null,new object[]{replay,bounds,fps,cpu});
        if(actual!=enabled)throw new Exception("Wrong encoder policy: "+scenario);
        Console.WriteLine("OK "+scenario);
    }
    static int Main() {
        try {
            policy=typeof(Capture).GetMethod("UseCompactRecording",BindingFlags.Static|BindingFlags.NonPublic);
            if(policy==null)throw new Exception("No compact recording thread policy");
            var hd=new Rectangle(-1920,200,1920,1080);
            var qhd=new Rectangle(0,0,2560,1440);
            Check(true,false,hd,30,6,"1080p30 normal recording");
            Check(true,false,hd,60,6,"1080p60 normal recording");
            Check(true,false,qhd,60,12,"1440p60 normal recording");
            Check(true,false,new Rectangle(0,0,1440,2560),60,8,"1440p60 rotated monitor");
            Check(false,true,hd,60,6,"replay keeps previous tuning");
            Check(false,false,new Rectangle(0,0,3840,2160),60,12,"4K keeps previous tuning");
            Check(false,false,new Rectangle(0,0,3440,1080),60,12,"untested ultrawide resolution keeps previous tuning");
            Check(false,false,hd,120,12,"high output frame rate keeps previous tuning");
            Check(false,false,hd,60,4,"lower-core CPU keeps previous tuning");
            Check(false,false,null,60,12,"unknown source dimensions keep previous tuning");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
    }
}