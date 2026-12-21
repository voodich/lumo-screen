using System;
using System.IO;
using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Globalization;
using System.Text.RegularExpressions;

public sealed class Capture : IDisposable
{
    Process proc;
    CaptureJob job;
    AudioCapture audio;
    string folder, ext, cache, output;
    int seconds;
    Timer prune;
    readonly object gate = new object();
    volatile string error;
    bool saving;
    string[] pinned;
    string tailOriginal, tailSnapshot, spare;
    int availability, availabilityTick;
    bool availabilityCached;
    public string Error { get { var a=audio; return a!=null && a.Failed ? a.Error : error; } }
    public bool Running { get { lock(gate) return proc!=null && !proc.HasExited && (audio==null || !audio.Failed); } }

    Process Launch(string args,string dir) {
        var next=CaptureJob.Create();
        try {
            var p=StartProcess(args,dir,true,captureJob:next);job=next;return p;
        } catch {next.Dispose();throw;}
    }
    Process StartProcess(string args, string dir, bool rememberError, bool progress=false, CaptureJob captureJob=null)
    {
        var info = new ProcessStartInfo(PortableMedia.Executable, "-hide_banner -loglevel error -n " + args) {
            WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = progress
        };
        var p = new Process { StartInfo = info };
        p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) {
            if (rememberError && !String.IsNullOrWhiteSpace(e.Data)) error = e.Data;
        };
        bool started=false;
        try {
            started=p.Start();
            if(captureJob!=null)captureJob.Assign(p);
            p.BeginErrorReadLine();
            return p;
        } catch {
            // Do not leave an uncontained capture running if assignment was rejected.
            try {
                if(started && captureJob!=null && !p.HasExited) {p.Kill();p.WaitForExit(3000);}
            } catch(InvalidOperationException) {} catch(Win32Exception) {}
            finally {p.Dispose();}
            throw;
        }
    }

    string Name(string prefix)
    {
        return Path.Combine(folder, prefix + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff", CultureInfo.InvariantCulture) + "." + ext);
    }

    public void Start(string folder,string format,int crf,int fps,bool replay,int seconds,string destination=null,CaptureAudioMode audioMode=CaptureAudioMode.Off,System.Drawing.Rectangle? captureBounds=null,string microphoneId=null,int microphoneVolume=100)
    {
        StartCore(folder,format,crf,fps,replay,seconds,destination,audioMode,DesktopInput(fps,captureBounds),mode => mode==CaptureAudioMode.SystemAndMicrophone ? AudioCapture.Open(mode,microphoneId,microphoneVolume) : AudioCapture.Open(mode),
            captureBounds);
    }
    internal static string DesktopInput(int fps,System.Drawing.Rectangle? captureBounds) {
        string input="-f gdigrab -framerate "+fps.ToString(CultureInfo.InvariantCulture);
        if(captureBounds.HasValue){var r=captureBounds.Value;
            if(r.Width<=0 || r.Height<=0)throw new ArgumentException("Некорректный размер экрана.");
            input+=String.Format(CultureInfo.InvariantCulture," -offset_x {0} -offset_y {1} -video_size {2}x{3}",r.Left,r.Top,r.Width,r.Height);
        }
        return input+" -i desktop";
    }
    // Limit the tested software-recording path only. Replay already uses a different,
    // low-latency threading model, and unknown/larger sources keep FFmpeg's defaults.
    internal static bool UseCompactRecording(bool replay,System.Drawing.Rectangle? bounds,int fps,int logicalProcessors) {
        if(replay || fps<1 || fps>60 || logicalProcessors<6 || !bounds.HasValue)return false;
        var r=bounds.Value;
        return r.Width>0 && r.Height>0 &&
            Math.Max(r.Width,r.Height)<=2560 && Math.Min(r.Width,r.Height)<=1440;
    }
    // Tests substitute ONLY the input and audio endpoint factory. All encoder, replay,
    // process ownership, file saving and cleanup paths are identical to the app.
    internal void StartCore(string folder,string format,int crf,int fps,bool replay,int seconds,string destination,CaptureAudioMode audioMode,string videoInput,Func<CaptureAudioMode,AudioCapture> openAudio,System.Drawing.Rectangle? captureBounds=null)
    {
        if (Running || saving) throw new InvalidOperationException();
        Dispose();
        if (!new[]{"mp4","mkv","mov"}.Contains(format) || fps<1 || seconds<1 || seconds>3600)
            throw new ArgumentException();
        this.folder = Path.GetFullPath(!replay && destination!=null ? Path.GetDirectoryName(Path.GetFullPath(destination)) : folder);
        Directory.CreateDirectory(this.folder);
        this.seconds=seconds; ext=format; error=null;
        output = replay ? null : VideoFiles.NewTarget(destination ?? Name("Screen_"),ext);
        try {
            // Resolve/extract the engine before opening any Windows audio devices.
            string engine=PortableMedia.Executable;
            audio=openAudio(audioMode);
            bool compact=UseCompactRecording(replay,captureBounds,fps,Environment.ProcessorCount);
            string args=(compact?"-filter_threads 2 ":"")+videoInput+" "+
                (audio==null?"":audio.InputArguments+" ")+AudioCapture.OutputArguments(audio)+" "+
                "-vf pad=ceil(iw/2)*2:ceil(ih/2)*2 -pix_fmt yuv420p -c:v libx264 "+(compact?"-threads:v 4 ":"")+"-preset ultrafast -crf "+crf+" -g "+fps+" -sc_threshold 0 ";
            if(replay) {
                cache=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"Replay_"+Guid.NewGuid().ToString("N"))).FullName;
                // Flush TS data as it is produced: a bookmark can snapshot already-written
                // frames even when no further frame arrives and the live segment never rolls.
                args+="-tune zerolatency -f segment -segment_format_options flush_packets=1 -segment_time 1 -reset_timestamps 1 %09d.ts";
            } else args+=Quote(output);
            proc=Launch(args,cache??this.folder);
            if(replay)prune=new Timer(Prune,cache,2000,2000);
        } catch { Dispose(); throw; }
    }

    static string Quote(string s){return "\""+s+"\"";}
    static string[] Parts(string path) {
        return Directory.GetFiles(path,"*.ts").Where(p=> {
            var n=Path.GetFileNameWithoutExtension(p);
            return n.Length==9 && n.All(c=>c>='0'&&c<='9');
        }).OrderByDescending(x=>x,StringComparer.Ordinal).ToArray();
    }
    public int ReplaySecondsAvailable {
        get {lock(gate) {
            if(cache==null || !Running)return 0;
            int now=Environment.TickCount;
            if(!availabilityCached || unchecked(now-availabilityTick)>=500) {
                try { availability=Math.Min(seconds,Math.Max(0,Parts(cache).Length-1)); }
                catch(IOException){availability=0;} catch(UnauthorizedAccessException){availability=0;}
                availabilityTick=now;availabilityCached=true;
            }
            return availability;
        }}
    }
    public bool HasReplay {get{return ReplaySecondsAvailable>0;}}

    void Prune(object path)
    {
        lock(gate) {
            if(cache!=(string)path)return;
            try {foreach(string part in Parts(cache).Skip(seconds+5).Except(pinned??new string[0])) File.Delete(part);}
            catch(IOException){} catch(UnauthorizedAccessException){}
        }
    }
    // Freeze just the prefix visible at keypress. Do not copy future frames while a
    // Save As dialog is open. An unwritten or locked tail is allowed; completed
    // segments are independently playable and don't need a subsequent segment.
    string SnapshotTail(string path) {
        string copy=Path.Combine(cache,"bookmark.ts");
        try {
            using(var src=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                long n=src.Length; n-=n%188;
                if(n<188*4)return null;
                using(var dst=new FileStream(copy,FileMode.CreateNew,FileAccess.Write,FileShare.Read)) {
                    byte[] buf=new byte[64*1024];
                    while(n>0){int k=src.Read(buf,0,(int)Math.Min(buf.Length,n));if(k<=0)throw new EndOfStreamException();dst.Write(buf,0,k);n-=k;}
                }
            }
            return copy;
        }catch(IOException){TryDelete(copy);return null;}catch(UnauthorizedAccessException){TryDelete(copy);return null;}
    }
    public void BookmarkClip() {
        lock(gate) {
            if(cache==null || !Running || saving || pinned!=null)throw new InvalidOperationException("Сначала включите повторы.");
            var all=Parts(cache);
            if(all.Length<2)throw new IOException("Повторы запускаются. Подождите пару секунд.");
            tailSnapshot=seconds==1?null:SnapshotTail(all[0]);
            tailOriginal=tailSnapshot==null?null:all[0];
            spare=tailOriginal==null?null:all.Skip(seconds).FirstOrDefault();
            pinned=(tailOriginal!=null?all.Take(seconds):all.Skip(1).Take(seconds)).ToArray();
        }
    }
    public void ReleaseClip(){lock(gate){if(!saving)DropBookmark();}}
    void DropBookmark(){pinned=null;tailOriginal=null;spare=null;TryDelete(tailSnapshot);tailSnapshot=null;}
    static void TryDelete(string path){if(path==null)return;try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}}

    // Match only names this app generates, regardless of selected duration/format.
    static readonly Regex clipName=new Regex(@"^Clip_([1-9][0-9]{0,3})s_([0-9]{3,18})\.(mp4|mov|mkv)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    long NextClipIndex() {
        long max=0;foreach(string f in Directory.EnumerateFiles(folder,"Clip_*.*")) {
            Match m=clipName.Match(Path.GetFileName(f));long n;int span;
            if(m.Success && Int32.TryParse(m.Groups[1].Value,out span) && span<=3600 &&
               Int64.TryParse(m.Groups[2].Value,NumberStyles.None,CultureInfo.InvariantCulture,out n) && n>max)max=n;
        }
        return max+1;
    }
    string CommitAuto(string staging,int duration) {
        long n=NextClipIndex();
        for(;;n++) {
            string target=Path.Combine(folder,"Clip_"+duration.ToString(CultureInfo.InvariantCulture)+"s_"+n.ToString("D3",CultureInfo.InvariantCulture)+"."+ext);
            try{File.Move(staging,target);return target;}
            catch(IOException){if(!File.Exists(target) && !Directory.Exists(target))throw;}
        }
    }
    int Mux(string staging, string[] chosen) {
        File.WriteAllLines(Path.Combine(cache,"list.txt"),chosen.Reverse().Select(f=>"file "+Path.GetFileName(f)),Encoding.ASCII);
        using(var mux=StartProcess("-nostats -progress pipe:1 -f concat -i list.txt -map 0:v:0 -map 0:a? -c copy "+Quote(staging),cache,true,true)) {
            long last=0;string row;
            while((row=mux.StandardOutput.ReadLine())!=null) {
                if(row.StartsWith("out_time_us=",StringComparison.Ordinal)){
                    long us;if(Int64.TryParse(row.Substring(12),NumberStyles.Integer,CultureInfo.InvariantCulture,out us)&&us>0)last=us;
                }
            }
            mux.WaitForExit();if(mux.ExitCode!=0 || !File.Exists(staging) || new FileInfo(staging).Length<64)
                throw new IOException(error??"Ошибка сохранения клипа");
            // No second media probe: final mux progress is the actual saved timeline.
            return last>0 ? (int)Math.Max(1,Math.Min(seconds,Math.Round(last/1000000.0,MidpointRounding.AwayFromZero))) : Math.Min(seconds,chosen.Length);
        }
    }
    public async Task<string> ClipAsync(string destination=null) {
        lock(gate) {
            if(cache==null || !Running || saving)throw new InvalidOperationException("Сначала включите повторы.");
            if(pinned==null)BookmarkClip();
            saving=true;
        }
        try {
            return await Task.Run(delegate {
                string dest=destination==null?null:VideoFiles.NewTarget(destination,ext);
                string parent=dest==null?folder:Path.GetDirectoryName(dest);
                string staging=Path.Combine(parent,".lumo-"+Guid.NewGuid().ToString("N")+".tmp."+ext);
                try {
                    string[] chosen=(string[])pinned.Clone();
                    if(tailSnapshot!=null) {
                        // A fully sealed, unchanged file is also safe to reference by its
                        // original basename. Otherwise the snapshot ends exactly at keypress.
                        bool sealedSame=false;
                        try {sealedSame=Parts(cache).FirstOrDefault()!=tailOriginal &&
                            new FileInfo(tailOriginal).Length==new FileInfo(tailSnapshot).Length;}catch(IOException){}
                        if(!sealedSame) {
                            // Transport packets can end mid-frame even at a valid 188-byte
                            // boundary. A stream-copy mux can report success for broken H.264.
                            // Validate only this optional <=1 s tail, never decode the full clip.
                            bool valid;
                            using(var probe=StartProcess("-nostdin -xerror -i "+Quote(tailSnapshot)+" -map 0:v:0 -map 0:a? -f null -",cache,false)) {
                                if(!probe.WaitForExit(3500) && !probe.HasExited){probe.Kill();probe.WaitForExit();valid=false;}
                                else valid=probe.ExitCode==0;
                            }
                            if(valid)chosen[0]=tailSnapshot;
                            else {chosen=chosen.Skip(1).ToArray();if(spare!=null&&File.Exists(spare))chosen=chosen.Concat(new[]{spare}).ToArray();}
                        }
                    }
                    int duration=Mux(staging,chosen);
                    if(dest==null)return CommitAuto(staging,duration);
                    File.Move(staging,dest);return dest;  // never replace an existing file
                } finally {TryDelete(staging);}
            }).ConfigureAwait(false);
        }finally{lock(gate){saving=false;DropBookmark();}}
    }

    public Task<string> StopAsync()
    {
        if(saving)throw new InvalidOperationException("Сохраняется клип");
        return Task.Run(() => {
            var p=proc;
            if(p==null)return (string)null;
            try{
                if(!p.HasExited){
                    try{p.StandardInput.WriteLine("q");p.StandardInput.Flush();}catch(IOException){}
                    if(!p.WaitForExit(15000) && !p.HasExited)p.Kill();
                }
                p.WaitForExit();
                if((audio!=null&&audio.Failed)||p.ExitCode!=0||(output!=null&&(!File.Exists(output)||new FileInfo(output).Length==0)))
                    throw new IOException(Error??"Не удалось записать экран");
                return output;
            }finally{lock(gate)proc=null;p.Dispose();Cleanup();}
        });
    }
    void Cleanup()
    {
        var j=job;job=null;if(j!=null)j.Dispose();
        if(prune!=null){prune.Dispose();prune=null;}
        var a=audio;audio=null;if(a!=null)a.Dispose();
        lock(gate) {
            DropBookmark();availability=0;availabilityCached=false;
            if(cache==null)return;
            try{Directory.Delete(cache,true);}catch(IOException){}catch(UnauthorizedAccessException){}
            cache=null;
        }
    }
    // Closing the last handle also stops the unattended encoder if Lumo is terminated
    // without running Dispose (crash, Task Manager, or shutdown).
    sealed class CaptureJob : Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid
    {
        public CaptureJob() : base(true) {}
        protected override bool ReleaseHandle() { return CloseHandle(handle); }

        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimits {
            public long ProcessTime, JobTime;
            public uint Flags;
            public UIntPtr MinWorkingSet, MaxWorkingSet;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct IoCounters {
            public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimits {
            public BasicLimits Basic;
            public IoCounters Io;
            public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }

        [DllImport("kernel32.dll", EntryPoint="CreateJobObjectW", SetLastError=true)]
        static extern CaptureJob CreateJobObject(IntPtr attributes, IntPtr name);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool SetInformationJobObject(CaptureJob job, int informationClass, ref ExtendedLimits limits, uint length);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool AssignProcessToJobObject(CaptureJob job, IntPtr process);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool CloseHandle(IntPtr handle);

        internal static CaptureJob Create() {
            var next=CreateJobObject(IntPtr.Zero,IntPtr.Zero);
            if(next.IsInvalid) {
                int err=Marshal.GetLastWin32Error();next.Dispose();throw new Win32Exception(err);
            }
            // JobObjectExtendedLimitInformation (9), JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE (0x2000).
            var limits=new ExtendedLimits();
            limits.Basic.Flags=0x2000;
            if(!SetInformationJobObject(next,9,ref limits,(uint)Marshal.SizeOf(typeof(ExtendedLimits)))) {
                int err=Marshal.GetLastWin32Error();next.Dispose();throw new Win32Exception(err);
            }
            return next;
        }
        internal void Assign(Process p) {
            if(!AssignProcessToJobObject(this,p.Handle))throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    public void Dispose()
    {
        if(proc!=null){try{StopAsync().GetAwaiter().GetResult();}catch(IOException){}}
        else Cleanup();
    }
}