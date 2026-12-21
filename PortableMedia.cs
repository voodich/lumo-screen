using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

// A separate ffmpeg process, unpacked solely from resources in this executable.
// No downloader, PATH search, working-directory DLL/executable probe, or installer.
internal static class PortableMedia
{
    static readonly object Gate = new object();
    static FileStream imageLock;
    static string path;
    static Assembly Package { get { return typeof(PortableMedia).Assembly; } }

    public static string Executable {
        get { return Resolve(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)); }
    }
    static string Resolve(string local) {
            lock (Gate) {
                if (imageLock != null) return path;
                if (String.IsNullOrEmpty(local)) throw new IOException("Недоступна локальная папка пользователя.");
                string digest;
                using (var rd = new StreamReader(Resource("Lumo.Media.SHA256"), Encoding.ASCII))
                    digest = rd.ReadToEnd().Trim().ToUpperInvariant();
                if (digest.Length != 64 || Array.Exists(digest.ToCharArray(), c => !Uri.IsHexDigit(c)))
                    throw new InvalidDataException("Повреждена контрольная сумма видеодвижка.");
                string root = local;
                foreach (string part in new[] {"LumoScreen", "Engines", digest}) {
                    root = Path.Combine(root, part);
                    Directory.CreateDirectory(root);
                    RejectLink(root);
                }
                // Place licenses alongside the on-disk executable. All are embedded in the EXE as well.
                WriteNotice(root, "FFmpeg-LICENSE.txt", "Lumo.Media.License");
                WriteNotice(root, "FFmpeg-NOTICE.txt",  "Lumo.Media.Notice");
                path = Path.Combine(root, "ffmpeg.exe");
                imageLock = OpenValid(path, digest);
                if (imageLock != null) return path;
                string temp = Temp(root);
                try {
                    using (var raw = Resource("Lumo.Media.FFmpegGzip"))
                    using (var gz = new GZipStream(raw, CompressionMode.Decompress))
                    using (var dest = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                        gz.CopyTo(dest);
                        dest.Flush(true);
                    }
                    using (var test = OpenValid(temp, digest)) {
                        if (test == null) throw new InvalidDataException("Повреждён встроенный FFmpeg. Скачайте Lumo Screen заново.");
                    }
                    try { Install(temp, path); }
                    catch (IOException) {
                        // Another instance may have finished the identical unpack first.
                        imageLock = OpenValid(path, digest);
                        if (imageLock == null) throw;
                    }
                    if (imageLock == null) imageLock = OpenValid(path, digest);
                    if (imageLock == null) throw new InvalidDataException("Не удалось проверить FFmpeg.");
                    return path;
                } finally { RemoveTemp(temp); }
            }
    }

    static Stream Resource(string name) {
        Stream s = Package.GetManifestResourceStream(name);
        if (s == null) throw new InvalidDataException("Не найден встроенный компонент: " + name);
        return s;
    }
    static string Temp(string dir) { return Path.Combine(dir, "." + Guid.NewGuid().ToString("N") + ".tmp"); }
    static void RejectLink(string file) {
        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Папка или файл видеодвижка является ссылкой: " + file);
    }
    static FileStream OpenValid(string file, string expected) {
        if (!File.Exists(file)) return null;
        RejectLink(file);
        // Keep this verified handle open, disallowing modifications/replacements as long as Lumo runs.
        var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        try {
            using (var sha = SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "") == expected) return f;
        } catch { f.Dispose(); throw; }
        f.Dispose(); return null;
    }
    static void Install(string temp, string file) {
        if (File.Exists(file)) { RejectLink(file); File.Replace(temp, file, null); }
        else File.Move(temp, file);
    }
    static void RemoveTemp(string temp) {
        try { File.Delete(temp); } catch (IOException) {} catch (UnauthorizedAccessException) {}
    }
    static void WriteNotice(string dir, string filename, string name) {
        string file = Path.Combine(dir, filename);
        using (var embedded = Resource(name)) {
            if (File.Exists(file)) {
                RejectLink(file);
                using (var sha = SHA256.Create()) {
                    byte[] expected = sha.ComputeHash(embedded);
                    using (var actual = File.OpenRead(file))
                        if (Convert.ToBase64String(sha.ComputeHash(actual)) == Convert.ToBase64String(expected)) return;
                    embedded.Position = 0;
                }
            }
            string temp = Temp(dir);
            try {
                using (var dest = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    embedded.CopyTo(dest);
                try { Install(temp, file); }
                catch (IOException) { if (!File.Exists(file)) throw; RejectLink(file); }
            } finally { RemoveTemp(temp); }
        }
    }
}
