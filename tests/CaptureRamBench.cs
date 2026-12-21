using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
class CaptureRamBench {
    static string Q(string s){return "\""+s+"\"";}
    static void Fixture(string file,int width,int height) {
        if(File.Exists(file)&&new FileInfo(file).Length==(long)width*height*4*12)return;
        var pixels=new byte[width*height*4];var rnd=new Random(13812);
        using(var fout=File.Open(file,FileMode.Create)) {
            for(int t=0;t<12;t++) {
                int dx=t*24,dy=t*15;
                for(int y=0;y<height;y++) {
                    int i=y*width*4;
                    for(int x=0;x<width;x++,i+=4) {
                        int ux=x+dx,uy=y+dy, checker=((ux/31)^(uy/17))&15;
                        int noise=((x>width/3&&x<2*width/3&&y>height/3&&y<2*height/3)?rnd.Next(0,20):0);
                        pixels[i]=(byte)(ux/2+checker*8+noise);
                        pixels[i+1]=(byte)(uy/3+checker*11+noise/2);
                        pixels[i+2]=(byte)(((ux+uy)/4)^((checker*16)+noise));
                    }
                }
                fout.Write(pixels,0,pixels.Length);
            }
        }
    }
    static void Bench(string ff,string root,int width,int height,int fps,int frames,string profile,bool replay,int filter,int enc,bool realtime) {
        string fixture=Path.Combine(root,"synthetic-"+width+"x"+height+".raw"); Fixture(fixture,width,height);
        string dest=Path.Combine(root,"result-"+profile+"-"+width+"x"+height+"-"+(replay?"replay":"record")+"-"+DateTime.Now.Ticks.ToString());Directory.CreateDirectory(dest);
        string args="-hide_banner -loglevel info -nostdin -nostats -progress pipe:1 "
            +(filter>0?"-filter_threads "+filter+" ":"")
            +(realtime?"-re ":"")+"-f rawvideo -pixel_format bgr0 -video_size "+width+"x"+height+" -framerate "+fps+" -stream_loop -1 -i "+Q(fixture)
            +" -frames:v "+frames+" -an -vf pad=ceil(iw/2)*2:ceil(ih/2)*2 -pix_fmt yuv420p -c:v libx264 "
            +(enc>0?"-threads:v "+enc+" ":"")+"-preset ultrafast -crf 21 -g "+fps+" -sc_threshold 0 -x264-params psnr=1:ssim=1 "
            +(replay?"-tune zerolatency -f segment -segment_format_options flush_packets=1 -segment_time 1 -reset_timestamps 1 %09d.ts":"video.mp4");
        var logs=new StringBuilder(); var stdout=new StringBuilder(); var data=new System.Collections.Generic.List<long>();
        using(var p=new Process {StartInfo=new ProcessStartInfo(ff,args){WorkingDirectory=dest,CreateNoWindow=true,UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true}}) {
            var sw=Stopwatch.StartNew();
            p.OutputDataReceived+=delegate(object o,DataReceivedEventArgs e){if(e.Data!=null)stdout.AppendLine(e.Data);};
            p.ErrorDataReceived+=delegate(object o,DataReceivedEventArgs e){if(e.Data!=null)logs.AppendLine(e.Data);};
            p.Start();try{p.PriorityClass=ProcessPriorityClass.BelowNormal;}catch{};p.BeginOutputReadLine();p.BeginErrorReadLine();
            long priv=0,ws=0;int threads=0;double cpu=0;
            while(!p.WaitForExit(30)) {p.Refresh();try{long n=p.PrivateMemorySize64;priv=Math.Max(priv,n);ws=Math.Max(ws,p.WorkingSet64);threads=Math.Max(threads,p.Threads.Count);cpu=p.TotalProcessorTime.TotalSeconds;data.Add(n);}catch(InvalidOperationException){};if(sw.Elapsed.TotalSeconds>55){p.Kill();break;}}
            p.WaitForExit();sw.Stop();
            if(p.ExitCode!=0)throw new Exception(logs.ToString()+"\n"+args);
            var stat=logs.ToString();var progress=stdout.ToString();
            string pf=Regex.Matches(progress,@"(?m)^frame=(\d+)").Cast<Match>().Last().Groups[1].Value;
            if(int.Parse(pf)!=frames)throw new Exception("Unexpected final frame count "+pf);
            string psnr=Regex.Matches(stat,@"Global:([\d.]+)").Cast<Match>().LastOrDefault()==null?"n/a":Regex.Matches(stat,@"Global:([\d.]+)").Cast<Match>().Last().Groups[1].Value;
            Match sm=Regex.Match(stat,@"SSIM Mean Y:([\d.]+)");
            long bytes=Directory.GetFiles(dest).Sum(f=>new FileInfo(f).Length);
            var values=new object[]{profile,width,height,fps,replay,realtime,filter,enc,Math.Round(priv/1048576d,1),Math.Round(ws/1048576d,1),threads,Math.Round(cpu,2),Math.Round(sw.Elapsed.TotalSeconds,2),Math.Round(frames/sw.Elapsed.TotalSeconds,1),psnr,sm.Success?sm.Groups[1].Value:"n/a",bytes,pf};
            Console.WriteLine(string.Join("|",values.Select(v=>Convert.ToString(v,CultureInfo.InvariantCulture))));
            File.WriteAllText(Path.Combine(dest,"run.txt"),stat+"\n"+progress);
        }
    }
    static int Main(string[] a){
        try {
            string ff=a[0],root=a[1];Directory.CreateDirectory(root);
            int w=int.Parse(a[2]),h=int.Parse(a[3]),fps=int.Parse(a[4]),frames=int.Parse(a[5]);bool rt=a.Contains("--re");
            Console.WriteLine("variant|width|height|selectedfps|replay|realtime|filterthreads|encoderthreads|peakprivateMiB|peakwsMiB|peakthreads|cpusecs|wallsecs|effectivefps|psnr|ssim|bytes|frames");
            foreach(string item in a.Skip(6).Where(s=>s!="--re")) {
                var x=item.Split('/');Bench(ff,root,w,h,fps,frames,item,x[0]=="replay",int.Parse(x[1]),int.Parse(x[2]),rt);
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}