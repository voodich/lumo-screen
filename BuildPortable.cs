using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Diagnostics;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

class BuildPortable
{
    static string Hash(string file) {
        using (var s = File.OpenRead(file)) using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "");
    }
    static string Q(string arg) { return "\"" + arg + "\""; }
    static int Main(string[] args) {
        if(args.Length<1 || args.Length>3) { Console.Error.WriteLine("Usage: build.cmd [ffmpeg.exe [output.exe]]"); return 1; }
        string work = null;
        try {
            string root = Path.GetFullPath(args[0]);
            string ff = args.Length>1 ? Path.GetFullPath(args[1]) : Path.Combine(root,"build-input","ffmpeg.exe");
            string output = args.Length>2 ? Path.GetFullPath(args[2]) : Path.Combine(root,"dist","LumoScreen.exe");
            var spec = new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(Path.Combine(root,"media-backend.json")));
            string license = Path.Combine(root,"third-party","FFmpeg-LICENSE.txt");
            string notice = Path.Combine(root,"third-party","FFmpeg-NOTICE.txt");
            string sum = Hash(ff);
            if (!sum.Equals(spec["sha256"], StringComparison.OrdinalIgnoreCase)) throw new IOException("Unexpected FFmpeg SHA-256: "+sum);
            if (!Hash(license).Equals(spec["licenseSha256"], StringComparison.OrdinalIgnoreCase)) throw new IOException("FFmpeg license hash mismatch");
            if (!Hash(notice).Equals(spec["noticeSha256"], StringComparison.OrdinalIgnoreCase)) throw new IOException("FFmpeg notices hash mismatch");
            work = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"Lumo-build-"+Guid.NewGuid().ToString("N"))).FullName;
            string payload=Path.Combine(work,"payload.gz"), digest=Path.Combine(work,"hash.txt"), target=Path.Combine(work,"LumoScreen.exe");
            File.WriteAllText(digest,sum,Encoding.ASCII);
            using(var src=File.OpenRead(ff)) using(var dest=File.Open(payload,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var gz=new GZipStream(dest,CompressionMode.Compress)) src.CopyTo(gz);
            var options = new List<string> {"/nologo", "/reference:Accessibility.dll", "/target:winexe", "/platform:x64", "/optimize+", "/codepage:65001",
                Q("/out:"+target), Q("/win32icon:"+Path.Combine(root,"LumoScreen.ico")), Q("/win32manifest:"+Path.Combine(root,"LumoScreen.manifest")), Q("/resource:"+payload+",Lumo.Media.FFmpegGzip"),Q("/resource:"+digest+",Lumo.Media.SHA256"),
                Q("/resource:"+license+",Lumo.Media.License"),Q("/resource:"+notice+",Lumo.Media.Notice")};
            foreach (var name in new[]{"Studio.cs","Capture.cs","AudioCapture.cs","Compress.cs","Hotkeys.cs","PortableMedia.cs","VersionInfo.cs"}) options.Add(Q(Path.Combine(root,name)));
            string compiler = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Microsoft.NET","Framework64","v4.0.30319","csc.exe");
            using(var p = Process.Start(new ProcessStartInfo(compiler,String.Join(" ",options)){UseShellExecute=false})) {
                p.WaitForExit(); if(p.ExitCode!=0) return p.ExitCode;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            File.Copy(target,output,true);
            Console.WriteLine("Built: {0}\nBytes: {1}\nSHA256: {2}",output,new FileInfo(output).Length,Hash(output));
            return 0;
        } catch(Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        finally { if(work!=null) {
            foreach(var name in new[]{"payload.gz","hash.txt","LumoScreen.exe"}) File.Delete(Path.Combine(work,name));
            Directory.Delete(work,false);
        }}
    }
}
