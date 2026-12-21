using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

public enum CaptureAudioMode { Off, SystemSound, SystemAndMicrophone }

public sealed class AudioMicrophone {
    public string Id { get; private set; }
    public string Name { get; private set; }
    public AudioMicrophone(string id,string name){Id=id;Name=name;}
    public override string ToString(){return Name;}
}

// The capture worker owns every WASAPI interface from activation through release.
// Windows loopback is the shared mix of the default render endpoint: it does not
// depend on a vendor's Stereo Mix driver, and never opens a microphone by itself.
public sealed class AudioCapture : IDisposable
{
    const int Rate = 48000, Block = 480;
    readonly object state = new object();
    readonly Thread worker;
    readonly string pipeName = "LumoAudio-" + Guid.NewGuid().ToString("N");
    readonly CaptureAudioMode mode;
    readonly Func<bool, string, IAudioEndpoint> make;
    readonly string microphoneId;
    readonly int microphoneVolume;
    readonly ManualResetEvent stopping = new ManualResetEvent(false);
    bool initialized, disposed, ended;
    volatile string error;
    public string Error { get { return error; } }
    public bool Failed { get { return error != null; } }
    public string InputArguments { get {
        // WAV is supported in the bundled minimal binary; its raw s16le demuxer is not.
        return "-probesize 32 -analyzeduration 0 -f wav -ignore_length 1 -i \"\\\\.\\pipe\\" + pipeName + "\"";
    } }
    public static string OutputArguments(AudioCapture a) {
        return a == null ? "-an" : "-map 0:v:0 -map 1:a:0 -c:a aac -b:a 160k";
    }
    public static AudioMicrophone[] ListMicrophones(){return MicrophoneDevices.List();}
    public static AudioCapture Open(CaptureAudioMode mode) { return Open(mode,null); }
    public static AudioCapture Open(CaptureAudioMode mode,string microphoneId) { return Open(mode,microphoneId,100); }
    public static AudioCapture Open(CaptureAudioMode mode,string microphoneId,int microphoneVolume) {
        return OpenForTest(mode,microphoneId,microphoneVolume,delegate(bool mic,string id){return new WasapiEndpoint(mic,id);});
    }
    internal static AudioCapture OpenForTest(CaptureAudioMode mode, Func<bool, IAudioEndpoint> make) {
        return OpenForTest(mode,null,delegate(bool mic,string id){return make(mic);});
    }
    internal static AudioCapture OpenForTest(CaptureAudioMode mode,string microphoneId,Func<bool,string,IAudioEndpoint> make) {
        return OpenForTest(mode,microphoneId,100,make);
    }
    internal static AudioCapture OpenForTest(CaptureAudioMode mode,string microphoneId,int microphoneVolume,Func<bool,string,IAudioEndpoint> make) {
        if (mode == CaptureAudioMode.Off) return null;
        if (mode != CaptureAudioMode.SystemSound && mode != CaptureAudioMode.SystemAndMicrophone) throw new ArgumentOutOfRangeException("mode");
        if (mode==CaptureAudioMode.SystemAndMicrophone && (microphoneVolume<0||microphoneVolume>800))
            throw new ArgumentOutOfRangeException("microphoneVolume");
        var a = new AudioCapture(mode,microphoneId,microphoneVolume,make);
        try {
            lock(a.state) {
                var timer=Stopwatch.StartNew();
                while(!a.initialized&&!a.ended&&timer.ElapsedMilliseconds<5000) Monitor.Wait(a.state,100);
                if (!a.initialized) throw new IOException(a.error ?? "Устройство звука не ответило. Проверьте устройства в настройках Windows.");
            }
            return a;
        } catch { a.Dispose(); throw; }
    }
    AudioCapture(CaptureAudioMode m,string id,int volume,Func<bool,string,IAudioEndpoint> f) {
        mode=m; make=f; microphoneId=String.IsNullOrEmpty(id)?null:id; microphoneVolume=volume;
        worker=new Thread(Run){Name="Lumo Windows Audio",IsBackground=true};
        worker.SetApartmentState(ApartmentState.MTA); worker.Start();
    }
    internal static long Clock100ns() {
        long t=Stopwatch.GetTimestamp(), f=Stopwatch.Frequency;
        return (t/f)*10000000+(t%f)*10000000/f;
    }
    internal static byte[] Header() {
        using(var m=new MemoryStream())using(var w=new BinaryWriter(m)){
            w.Write(0x46464952);w.Write(UInt32.MaxValue);w.Write(0x45564157);w.Write(0x20746d66);w.Write(16);w.Write((short)1);
            w.Write((short)2);w.Write(Rate);w.Write(Rate*4);w.Write((short)4);w.Write((short)16);w.Write(0x61746164);w.Write(UInt32.MaxValue);
            return m.ToArray();
        }
    }
    static NamedPipeServerStream NewPipe(string name) {
        var acl=new PipeSecurity();
        acl.SetAccessRuleProtection(true,false);
        using(var who=WindowsIdentity.GetCurrent())
            acl.AddAccessRule(new PipeAccessRule(who.User,PipeAccessRights.FullControl,AccessControlType.Allow));
        return new NamedPipeServerStream(name,PipeDirection.Out,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,0,131072,acl);
    }
    void Run() {
        string stage="Не удалось открыть устройство вывода звука. Проверьте колонки или наушники в настройках Windows.";
        try {
            using(var desktop=make(false,null)) {
                bool combined=mode==CaptureAudioMode.SystemAndMicrophone;
                bool useMic=combined&&microphoneVolume>0;
                if(useMic) stage=microphoneId==null?
                    "Не удалось открыть микрофон. Проверьте устройство по умолчанию и доступ к микрофону для классических приложений в Windows.":
                    "Выбранный микрофон недоступен. Подключите его или выберите другой в настройках Lumo Screen.";
                using(var mic=useMic?make(true,microphoneId):null)
                using(var pipe=NewPipe(pipeName)) {
                    var conn=pipe.BeginWaitForConnection(null,null);
                    lock(state){initialized=true;Monitor.PulseAll(state);}
                    if(WaitHandle.WaitAny(new WaitHandle[]{stopping,conn.AsyncWaitHandle})==0) return;
                    pipe.EndWaitForConnection(conn);conn.AsyncWaitHandle.Close();
                    stage="Прервалась запись звука. Проверьте устройство вывода или микрофон и запустите запись заново.";
                    // Timing origin is shared with both endpoints; a quiet or idle
                    // render device still emits silence so the video and replay ring advance.
                    long origin=Clock100ns();
                    desktop.Start(); if(mic!=null)mic.Start();
                    var pipeWriteWait=new WaitHandle[]{stopping,null};
                    byte[] header=Header(); if(!Write(pipe,header,pipeWriteWait))return;
                    byte[] bytes=new byte[Block*4];var line=new AudioTimeline();
                    // Boosted mic samples are kept separate until mixing so the
                    // limiter can reduce only the mic, never game/desktop audio.
                    var boostedVoice=useMic&&microphoneVolume>100?new AudioTimeline():null;
                    double desktopGain=combined?0.72:1.0, voiceGain=0.72*(microphoneVolume/100.0);
                    while(!stopping.WaitOne(0)){
                        desktop.Pump(line,origin,desktopGain);
                        if(mic!=null)mic.Pump(boostedVoice??line,origin,voiceGain);
                        long due=(Clock100ns()-origin)*Rate/10000000-Rate/16;
                        if(due-line.Head>Rate*4) throw new IOException("Кодировщик не успевает принимать звук.");
                        while(line.Head+Block<=due){
                            line.Render(bytes,Block,boostedVoice);if(!Write(pipe,bytes,pipeWriteWait))return;
                        }
                        if(stopping.WaitOne(4))return;
                    }
                }
            }
        } catch(Exception e) {
            lock(state){if(!disposed)error=stage+" ("+e.Message+")";}
        } finally {
            lock(state){ended=true;Monitor.PulseAll(state);}
            stopping.Close();
        }
    }
    bool Write(NamedPipeServerStream pipe,byte[] buf,WaitHandle[] wait) {
        try {
            var write=pipe.BeginWrite(buf,0,buf.Length,null,null);
            // Do not block forever if a stalled/failed encoder has stopped reading.
            if(!write.IsCompleted){
                wait[1]=write.AsyncWaitHandle;
                bool stop=WaitHandle.WaitAny(wait)==0;
                wait[1]=null;
                if(stop)return false;
            }
            pipe.EndWrite(write); return true;
        } catch(IOException e) {
            // The encoder normally closes its read handle when "q" is received.
            int win32=e.HResult&65535;
            if(win32==109||win32==232||win32==233) return false;
            throw;
        }
    }
    public void Dispose() {
        lock(state){
            if(disposed)return;disposed=true;
            if(!ended)stopping.Set();
        }
        if(Thread.CurrentThread!=worker)worker.Join(1500);
    }
}

internal interface IAudioEndpoint : IDisposable {
    void Start();
    void Pump(AudioTimeline line,long origin,double gain);
}

internal struct PcmFormat {
    internal readonly int Rate, Channels, Bits, Align, Mask;
    internal readonly bool Float;
    internal PcmFormat(int rate,int channels,int bits,bool fp,int align,int mask) {
        if(rate<8000||rate>384000||channels<1||channels>32||align<channels*(bits/8)||
            (fp?bits!=32:bits!=8&&bits!=16&&bits!=24&&bits!=32))
            throw new NotSupportedException("Неподдерживаемый формат устройства звука.");
        Rate=rate;Channels=channels;Bits=bits;Float=fp;Align=align;Mask=mask;
    }
    internal static PcmFormat Read(IntPtr p) {
        int tag=(ushort)Marshal.ReadInt16(p),channels=(ushort)Marshal.ReadInt16(p,2),rate=Marshal.ReadInt32(p,4);
        int bits=(ushort)Marshal.ReadInt16(p,14),align=(ushort)Marshal.ReadInt16(p,12),mask=0;
        if(tag==65534){
            if((ushort)Marshal.ReadInt16(p,16)<22)throw new NotSupportedException("Некорректный формат устройства.");
            mask=Marshal.ReadInt32(p,20);
            Guid g=(Guid)Marshal.PtrToStructure(IntPtr.Add(p,24),typeof(Guid));
            if(g==new Guid("00000003-0000-0010-8000-00aa00389b71"))tag=3;
            else if(g==new Guid("00000001-0000-0010-8000-00aa00389b71"))tag=1;else throw new NotSupportedException("Неизвестный PCM-формат устройства.");
        }
        if(tag!=1&&tag!=3)throw new NotSupportedException("Устройство вывода не поддерживает PCM.");
        return new PcmFormat(rate,channels,bits,tag==3,align,mask);
    }
    internal float Sample(byte[] b,int at) {
        if(Float){float v=BitConverter.ToSingle(b,at);return float.IsNaN(v)||float.IsInfinity(v)?0:v;}
        if(Bits==8)return (b[at]-128)/128f;
        if(Bits==16)return BitConverter.ToInt16(b,at)/32768f;
        if(Bits==24)return ((b[at]<<8)|(b[at+1]<<16)|(b[at+2]<<24))/2147483648f;
        return BitConverter.ToInt32(b,at)/2147483648f;
    }
    internal void Stereo(byte[] b,int at,out float l,out float r){
        l=Sample(b,at); if(Channels==1){r=l;return;}
        r=Sample(b,at+Bits/8);if(Channels==2)return;
        // Front center and surrounds matter for 5.1/7.1 game/dialog audio.
        int mask=Mask!=0?Mask:(Channels==6?0x3f:Channels==8?0x63f:0);
        if(mask==0)return;
        l=r=0;int channel=0;
        for(int bit=0;bit<31&&channel<Channels;bit++)if((mask&(1<<bit))!=0) {
            float s=Sample(b,at+(channel++)*(Bits/8));
            switch(bit){case 0:l+=s;break;case 1:r+=s;break;case 4:case 6:case 9:l+=.707f*s;break;
            case 5:case 7:case 10:r+=.707f*s;break; case 3:break;default:l+=.707f*s;r+=.707f*s;break;}
        }
    }
}
// Each source packet has an absolute WASAPI QPC timestamp. Place it in the same
// 48 kHz stereo timeline instead of concatenating independent endpoint clocks.
internal sealed class AudioTimeline {
    // Normal packets sit about 62.5 ms ahead of playback. A short physical
    // ring is enough normally; keep the same four-second logical limit so
    // delayed or larger packets survive a slow encoder without new gaps.
    const int InitialFrames=48000/4, MaxFrames=48000*4;
    float[] l=new float[InitialFrames],r=new float[InitialFrames];
    internal long Head;
    void EnsureCapacity(int frames){
        int oldSize=l.Length;
        if(frames<=oldSize)return;
        int newSize=oldSize;
        while(newSize<frames)newSize*=2;
        var left=new float[newSize];var right=new float[newSize];
        for(int copied=0;copied<oldSize;){
            int src=(int)((Head+copied)%oldSize), dst=(int)((Head+copied)%newSize);
            int chunk=Math.Min(oldSize-copied,Math.Min(oldSize-src,newSize-dst));
            Array.Copy(l,src,left,dst,chunk); Array.Copy(r,src,right,dst,chunk);
            copied+=chunk;
        }
        l=left;r=right;
    }
    internal void Add(byte[] b,int frames,PcmFormat fmt,long qpc,long origin,double gain){
        long start=(long)Math.Round((qpc-origin)*0.0048);
        int n=(int)Math.Round(frames*(48000.0/fmt.Rate));
        long first=Math.Max(0,Head-start),end=Math.Min(n,Head+MaxFrames-start);
        if(first>=end)return;
        EnsureCapacity((int)(start+end-Head));
        int size=l.Length,slot=(int)((start+first)%size);
        for(int i=(int)first;i<(int)end;i++){
            double offset=i*(fmt.Rate/48000.0);int a=Math.Min(frames-1,(int)offset);float t=(float)(offset-a);
            float al,ar;fmt.Stereo(b,a*fmt.Align,out al,out ar);
            if(t>0&&a<frames-1){float bl,br;fmt.Stereo(b,(a+1)*fmt.Align,out bl,out br);al+=(bl-al)*t;ar+=(br-ar)*t;}
            l[slot]+=(float)(al*gain);r[slot]+=(float)(ar*gain);
            if(++slot==size)slot=0;
        }
    }
    internal void Render(byte[] bytes,int frames,AudioTimeline boostedVoice=null){
        int size=l.Length,s=(int)(Head%size);
        int voiceSize=boostedVoice==null?0:boostedVoice.l.Length;
        int v=boostedVoice==null?0:(int)(boostedVoice.Head%voiceSize);
        for(int i=0;i<frames;i++){
            float left=l[s],right=r[s];
            if(boostedVoice!=null){
                float vl=boostedVoice.l[v],vr=boostedVoice.r[v];
                double scale=Math.Min(VoiceHeadroom(left,vl),VoiceHeadroom(right,vr));
                if(scale>0){left+=(float)(vl*scale);right+=(float)(vr*scale);}
                boostedVoice.l[v]=boostedVoice.r[v]=0;
                if(++v==voiceSize)v=0;
            }
            short a=Quantize(left),b=Quantize(right);
            bytes[4*i]=(byte)a;bytes[4*i+1]=(byte)(a>>8);bytes[4*i+2]=(byte)b;bytes[4*i+3]=(byte)(b>>8);
            l[s]=r[s]=0;
            if(++s==size)s=0;
        }
        Head+=frames;
        if(boostedVoice!=null)boostedVoice.Head+=frames;
    }
    static double VoiceHeadroom(float desktop,float voice){
        if(voice==0)return 1;
        if(float.IsNaN(voice)||float.IsInfinity(voice)||float.IsNaN(desktop))return 0;
        const double ceiling=0.995; // below either 16-bit PCM rail
        double room=ceiling-(voice>0?desktop:-desktop);
        if(room<=0)return 0;
        double level=Math.Abs(voice),knee=0.75*room;
        if(level<=knee)return 1;
        double tail=room-knee;
        return (knee+tail*(1-Math.Exp(-(level-knee)/tail)))/level;
    }
    static short Quantize(float s){return float.IsNaN(s)?(short)0:(short)Math.Max(-32768,Math.Min(32767,Math.Round(s*32768.0)));}
}

internal sealed class WasapiEndpoint : IAudioEndpoint {
    IAudioClientLumo client; IAudioCaptureLumo capture;
    PcmFormat fmt; byte[] bytes=new byte[0]; bool started; long nextStamp;
    static void Check(int h){if(h<0)Marshal.ThrowExceptionForHR(h);}
    static void Free(object o){if(o!=null&&Marshal.IsComObject(o))Marshal.ReleaseComObject(o);}
    internal WasapiEndpoint(bool mic,string microphoneId){
        IMMEnumeratorLumo enumerator=null; IMMDeviceLumo device=null; IntPtr format=IntPtr.Zero;
        try{
            enumerator=MicrophoneDevices.Enumerator();
            device=MicrophoneDevices.Resolve(enumerator,mic,microphoneId);
            Guid id=typeof(IAudioClientLumo).GUID; object obj;
            Check(device.Activate(ref id,23,IntPtr.Zero,out obj)); client=(IAudioClientLumo)obj;
            Check(client.GetMixFormat(out format));fmt=PcmFormat.Read(format);
            Check(client.Initialize(0,mic?0u:0x20000u,2000000,0,format,IntPtr.Zero));
            id=typeof(IAudioCaptureLumo).GUID;Check(client.GetService(ref id,out obj));capture=(IAudioCaptureLumo)obj;
        }catch{Dispose();throw;}
        finally{if(format!=IntPtr.Zero)Marshal.FreeCoTaskMem(format);Free(device);Free(enumerator);}
    }
    public void Start(){Check(client.Start());started=true;}
    public void Pump(AudioTimeline line,long origin,double gain) {
        uint count;Check(capture.GetNextPacketSize(out count));
        while(count!=0) {
            IntPtr data;uint frames,flags;ulong devicePos,qpc;int h=capture.GetBuffer(out data,out frames,out flags,out devicePos,out qpc);Check(h);
            if(h==0x08890001||frames==0)break;
            long stamp=(long)qpc;
            if((flags&4)!=0||qpc==0)stamp=nextStamp!=0?nextStamp:AudioCapture.Clock100ns()-(long)frames*10000000/fmt.Rate;
            // Small timestamp jitter is not a gap. Preserve continuity; correct real drift/gaps.
            if((flags&1)==0&&nextStamp!=0&&Math.Abs(stamp-nextStamp)<1200)stamp=nextStamp;
            nextStamp=stamp+(long)frames*10000000/fmt.Rate;
            bool silent=(flags&2)!=0;int length=checked((int)frames*fmt.Align);
            try{if(!silent){if(bytes.Length<length)bytes=new byte[length];Marshal.Copy(data,bytes,0,length);}}
            finally{Check(capture.ReleaseBuffer(frames));}
            if(!silent)line.Add(bytes,(int)frames,fmt,stamp,origin,gain);
            Check(capture.GetNextPacketSize(out count));
        }
    }
    public void Dispose(){
        if(started&&client!=null){client.Stop();started=false;}
        Free(capture);capture=null;Free(client);client=null;
    }
}

[ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMEnumeratorLumo {
    [PreserveSig]int EnumAudioEndpoints(int flow,uint mask,out IMMDeviceCollectionLumo collection);
    [PreserveSig]int GetDefaultAudioEndpoint(int flow,int role,out IMMDeviceLumo device);
    [PreserveSig]int GetDevice([MarshalAs(UnmanagedType.LPWStr)]string id,out IMMDeviceLumo device);
}
[ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceLumo {
    [PreserveSig]int Activate(ref Guid iid,int ctx,IntPtr props,[MarshalAs(UnmanagedType.IUnknown)]out object obj);
    [PreserveSig]int OpenPropertyStore(uint flags,out IPropertyStoreLumo store);
    [PreserveSig]int GetId(out IntPtr id);
    [PreserveSig]int GetState(out uint state);
}
[ComImport,Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClientLumo {
    [PreserveSig]int Initialize(int share,uint flags,long duration,long periodicity,IntPtr format,IntPtr session);
    [PreserveSig]int GetBufferSize(out uint frames);[PreserveSig]int GetStreamLatency(out long latency);
    [PreserveSig]int GetCurrentPadding(out uint frames);[PreserveSig]int IsFormatSupported(int share,IntPtr format,out IntPtr closest);
    [PreserveSig]int GetMixFormat(out IntPtr format);[PreserveSig]int GetDevicePeriod(out long normal,out long minimum);
    [PreserveSig]int Start();[PreserveSig]int Stop();[PreserveSig]int Reset();[PreserveSig]int SetEventHandle(IntPtr e);
    [PreserveSig]int GetService(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object service);
}
[ComImport,Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioCaptureLumo {
    [PreserveSig]int GetBuffer(out IntPtr bytes,out uint frames,out uint flags,out ulong position,out ulong qpc);
    [PreserveSig]int ReleaseBuffer(uint frames);[PreserveSig]int GetNextPacketSize(out uint frames);
}

internal static class MicrophoneDevices {
    const int Render=0,Capture=1,Multimedia=1;
    const uint Active=1;
    static readonly Guid ClsidEnumerator=new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
    static readonly Guid FriendlyNameFormat=new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0");
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref DevicePropVariant value);
    static void Check(int hr){if(hr<0)Marshal.ThrowExceptionForHR(hr);}
    internal static void Free(object o){if(o!=null&&Marshal.IsComObject(o))Marshal.ReleaseComObject(o);}
    internal static IMMEnumeratorLumo Enumerator(){
        return (IMMEnumeratorLumo)Activator.CreateInstance(Type.GetTypeFromCLSID(ClsidEnumerator,true));
    }

    // IMMDevice wrappers and metadata do not read audio. Activation stays exclusively
    // in the recorder, after a fresh validation of the chosen endpoint.
    internal static IMMDeviceLumo Resolve(IMMEnumeratorLumo enumerator,bool mic,string id){
        IMMDeviceLumo device=null;
        try {
            if(mic && !String.IsNullOrEmpty(id)){
                Check(enumerator.GetDevice(id,out device));
                uint state; Check(device.GetState(out state));
                if(state!=Active)throw new IOException("Устройство отключено.");
                int flow;Check(((IMMEndpointLumo)device).GetDataFlow(out flow));
                if(flow!=Capture)throw new IOException("Устройство не является микрофоном.");
            } else {
                Check(enumerator.GetDefaultAudioEndpoint(mic?Capture:Render,Multimedia,out device));
            }
            return device;
        }catch{Free(device);throw;}
    }

    static string DeviceName(IMMDeviceLumo device) {
        IPropertyStoreLumo store=null;
        var value=new DevicePropVariant();
        try {
            if(device.OpenPropertyStore(0,out store)<0||store==null)return null; // STGM_READ
            var key=new DevicePropertyKey{Format=FriendlyNameFormat,Id=14}; // PKEY_Device_FriendlyName
            if(store.GetValue(ref key,out value)<0||value.Type!=31||value.Pointer==IntPtr.Zero)return null; // VT_LPWSTR
            return Marshal.PtrToStringUni(value.Pointer);
        }finally{
            PropVariantClear(ref value);
            Free(store);
        }
    }

    internal static AudioMicrophone[] List(){
        IMMEnumeratorLumo enumerator=null;IMMDeviceCollectionLumo collection=null;
        try {
            enumerator=Enumerator();
            Check(enumerator.EnumAudioEndpoints(Capture,Active,out collection));
            uint count;Check(collection.GetCount(out count));
            var matches=new List<AudioMicrophone>();
            var ids=new HashSet<string>(StringComparer.Ordinal);
            for(uint i=0;i<count;i++){
                IMMDeviceLumo device=null;IntPtr idPtr=IntPtr.Zero;
                try {
                    // A device can be unplugged while Windows is enumerating it.
                    if(collection.Item(i,out device)<0||device==null||device.GetId(out idPtr)<0||idPtr==IntPtr.Zero) continue;
                    string id=Marshal.PtrToStringUni(idPtr);
                    if(String.IsNullOrEmpty(id)||!ids.Add(id))continue;
                    string name=DeviceName(device);
                    matches.Add(new AudioMicrophone(id,String.IsNullOrWhiteSpace(name)?"Микрофон "+(i+1):name));
                }finally{
                    if(idPtr!=IntPtr.Zero)Marshal.FreeCoTaskMem(idPtr);
                    Free(device);
                }
            }
            matches.Sort(delegate(AudioMicrophone a,AudioMicrophone b){
                int byName=StringComparer.CurrentCultureIgnoreCase.Compare(a.Name,b.Name);
                return byName!=0?byName:StringComparer.Ordinal.Compare(a.Id,b.Id);
            });
            matches.Insert(0,new AudioMicrophone(null,"Микрофон по умолчанию"));
            return matches.ToArray();
        }catch(COMException e){
            throw new IOException("Не удалось получить список микрофонов Windows.",e);
        }finally{Free(collection);Free(enumerator);}
    }
}

[StructLayout(LayoutKind.Sequential)] internal struct DevicePropertyKey {
    internal Guid Format; internal uint Id;
}
[StructLayout(LayoutKind.Sequential)] internal struct DevicePropVariant {
    internal ushort Type, Reserved1, Reserved2, Reserved3;
    internal IntPtr Pointer, ReservedUnion;
}
[ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollectionLumo {
    [PreserveSig]int GetCount(out uint count);
    [PreserveSig]int Item(uint index,out IMMDeviceLumo device);
}
[ComImport,Guid("1BE09788-6894-4089-8586-9A2A6C265AC5"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMEndpointLumo {
    [PreserveSig]int GetDataFlow(out int flow);
}
[ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPropertyStoreLumo {
    [PreserveSig]int GetCount(out uint count);
    [PreserveSig]int GetAt(uint index,out DevicePropertyKey key);
    [PreserveSig]int GetValue(ref DevicePropertyKey key,out DevicePropVariant value);
}



