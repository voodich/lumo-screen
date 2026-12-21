using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text;

public sealed class Capture : IDisposable
{
    readonly string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe");
    Process proc;
    string folder, ext, cache, output;
    int seconds;
    Timer prune;
    readonly object gate = new object();
    volatile string error;
    bool saving;
    public string Error { get { return error; } }
    public bool Running { get { lock (gate) return proc != null && !proc.HasExited; } }

    Process Launch(string args, string dir)
    {
        var info = new ProcessStartInfo(exe, "-hide_banner -loglevel error -n " + args) {
            WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardError = true
        };
        var p = new Process { StartInfo = info };
        p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) {
            if (!String.IsNullOrWhiteSpace(e.Data)) error = e.Data;
        };
        p.Start();
        p.BeginErrorReadLine();
        return p;
    }

    string Name(string prefix)
    {
        return Path.Combine(folder, prefix + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff") + "." + ext);
    }

    public void Start(string folder, string format, int crf, int fps, bool replay, int seconds)
    {
        if (Running || saving) throw new InvalidOperationException();
        Dispose();
        if (!new[]{"mp4","mkv","mov"}.Contains(format) || fps < 1 || seconds < 1)
            throw new ArgumentException();
        Directory.CreateDirectory(folder);
        this.folder = Path.GetFullPath(folder);
        this.seconds = seconds;
        ext = format;
        error = null;
        output = replay ? null : Name("Screen_");
        string args = "-f gdigrab -framerate " + fps + " -i desktop -an -vf pad=ceil(iw/2)*2:ceil(ih/2)*2 -pix_fmt yuv420p -c:v libx264 -preset ultrafast -crf " + crf + " -g " + fps + " -sc_threshold 0 ";
        if (replay)
        {
            cache = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Replay_" + Guid.NewGuid().ToString("N"))).FullName;
            args += "-f segment -segment_time 1 -reset_timestamps 1 %09d.ts";
        }
        else args += "\"" + output + "\"";
        try
        {
            proc = Launch(args, cache ?? this.folder);
            if (replay) prune = new Timer(Prune, cache, 2000, 2000);
        }
        catch { Dispose(); throw; }
    }

    static string[] Parts(string path)
    {
        return Directory.GetFiles(path, "*.ts").OrderByDescending(x => x, StringComparer.Ordinal).ToArray();
    }

    void Prune(object path)
    {
        lock (gate)
        {
            if (cache != (string)path || saving) return;
            try { foreach (string part in Parts(cache).Skip(seconds + 5)) File.Delete(part); }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
        }
    }

    public async Task<string> ClipAsync()
    {
        lock (gate)
        {
            if (cache == null || !Running || saving) throw new InvalidOperationException();
            saving = true;
        }
        try
        {
            // Wait for the segment containing the key press to close.
            string current = Parts(cache).FirstOrDefault();
            for (int i = 0; i < 80 && Running; i++)
            {
                await Task.Delay(100).ConfigureAwait(false);
                var parts = Parts(cache);
                if (parts.Length < 2 || parts[0] == current) continue;
                var selected = parts.Skip(1).Take(seconds).Reverse();
                File.WriteAllLines(Path.Combine(cache, "list.txt"),
                    selected.Select(f => "file " + Path.GetFileName(f)), Encoding.ASCII);
                string dest = Name("Clip_");
                using (var mux = Launch("-f concat -i list.txt -c copy \"" + dest + "\"", cache))
                {
                    await Task.Run(() => mux.WaitForExit()).ConfigureAwait(false);
                    if (mux.ExitCode != 0) throw new IOException(error ?? "Ошибка сохранения клипа");
                }
                return dest;
            }
            throw new IOException(error ?? "Буфер ещё не готов");
        }
        finally { lock (gate) saving = false; }
    }

    public Task<string> StopAsync()
    {
        if (saving) throw new InvalidOperationException("Сохраняется клип");
        return Task.Run(() => {
            var p = proc;
            if (p == null) return (string)null;
            try
            {
                if (!p.HasExited)
                {
                    try { p.StandardInput.WriteLine("q"); p.StandardInput.Flush(); }
                    catch (IOException) {}
                    if (!p.WaitForExit(15000) && !p.HasExited) p.Kill();
                }
                p.WaitForExit();
                if (p.ExitCode != 0 || (output != null && (!File.Exists(output) || new FileInfo(output).Length == 0)))
                    throw new IOException(error ?? "Не удалось записать экран");
                return output;
            }
            finally
            {
                lock (gate) proc = null;
                p.Dispose();
                Cleanup();
            }
        });
    }

    void Cleanup()
    {
        if (prune != null) { prune.Dispose(); prune = null; }
        lock (gate)
        {
            if (cache == null) return;
            try { Directory.Delete(cache, true); }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
            cache = null;
        }
    }

    public void Dispose()
    {
        if (proc != null)
        {
            try { StopAsync().GetAwaiter().GetResult(); }
            catch (IOException) {}
        }
        else Cleanup();
    }
}

