using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

public class Compress : Form
{
    readonly Color mint = Color.FromArgb(97,231,186);
    readonly Color panel = Color.FromArgb(43,47,55);
    TextBox file = new TextBox();
    ComboBox mode = new ComboBox();
    NumericUpDown size = new NumericUpDown();
    ProgressBar bar = new ProgressBar();
    Label status;
    Button choose, start;
    CancellationTokenSource job;
    string result;
    readonly string album;

    public Compress(string path,string folder)
    {
        album=folder;
        Text = "Сжатие видео";
        Font = new Font("Segoe UI", 10);
        BackColor = Color.FromArgb(24,26,32);
        ForeColor = Color.WhiteSmoke;
        ClientSize = new Size(536,343);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        var title = Put(new Label {Text="Сжать видео", Font=new Font("Segoe UI",17,FontStyle.Bold)},24,17,300,40);
        title.ForeColor = mint;
        Put(new Label {Text="MP4   /   H.264",TextAlign=ContentAlignment.MiddleRight},350,21,162,28);
        file.ReadOnly = true;
        file.BorderStyle = BorderStyle.FixedSingle;
        Put(file,24,71,368,30);
        choose = MakeButton("Выбрать…",403,67,109,33);
        choose.Click += delegate {
            using(var dlg = new OpenFileDialog { Filter="Видео|*.mp4;*.mov;*.mkv;*.webm;*.avi;*.m4v;*.ts|Все файлы|*.*" })
                if(dlg.ShowDialog(this)==DialogResult.OK) SelectPath(dlg.FileName);
        };
        Put(new Label {Text="Режим"},24,119,290,24);
        Put(new Label {Text="Размер, МБ ≈"},365,119,147,24);
        mode.DropDownStyle = ComboBoxStyle.DropDownList;
        mode.FlatStyle = FlatStyle.Flat;
        mode.Items.AddRange(new object[]{"Задать размер","Высокое качество","Баланс","Максимальное сжатие"});
        Put(mode,24,144,324,30);
        size.Minimum = 1;
        size.Maximum = 100000;
        size.Value = 25;
        Put(size,365,144,147,30);
        mode.SelectedIndexChanged += delegate {size.Enabled = mode.SelectedIndex==0;};
        mode.SelectedIndex = 2;
        Put(bar,24,200,488,8);
        status = Put(new Label {AutoEllipsis=true},24,220,488,45);
        start = MakeButton("Сжать",24,276,488,43);
        start.BackColor = mint;
        start.ForeColor = BackColor;
        start.Click += Run;
        FormClosing += delegate(object sender, FormClosingEventArgs e) {
            if(job!=null) { e.Cancel=true; job.Cancel(); }
        };
        SelectPath(path);
    }

    T Put<T>(T c,int x,int y,int w,int h) where T:Control
    {
        c.SetBounds(x,y,w,h);
        if(!(c is Label)) c.BackColor = panel;
        c.ForeColor = ForeColor;
        Controls.Add(c);
        return c;
    }

    Button MakeButton(string caption,int x,int y,int w,int h)
    {
        var b = Put(new Button {Text=caption,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand},x,y,w,h);
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    void SelectPath(string path)
    {
        file.Text = path;
        result = null;
        bar.Value = 0;
        start.Text = "Сжать";
        start.Enabled = File.Exists(path);
        status.Text = start.Enabled ? String.Format("Исходник — {0:0.##} МБ. Выберите, куда сохранить копию.",new FileInfo(path).Length/1e6) : "Выберите видео для сжатия.";
    }

    async void Run(object sender,EventArgs args)
    {
        if(job!=null) {job.Cancel(); return;}
        if(result!=null) {
            try {Process.Start("explorer.exe","/select,\""+result+"\"");}
            catch(Exception e) {status.Text=e.Message;}
            return;
        }
        string input = file.Text;
        string output;
        try{
            output=VideoFiles.Choose(this,"Куда сохранить сжатое видео?",album,Path.GetFileNameWithoutExtension(input)+" - сжато","mp4");
            if(output==null)return;
        }catch(Exception e){status.Text=e.Message;return;}
        job = new CancellationTokenSource();
        choose.Enabled = mode.Enabled = size.Enabled = false;
        start.Text = "Отменить";
        int preset = mode.SelectedIndex;
        int mb = (int)size.Value;
        bar.Value = 0;
        status.Text = "Проверяем видео…";
        try {
            var progress = new Progress<int>(v => {
                if(job!=null) { bar.Value=v; status.Text="Сжатие   "+v+" %"; }
            });
            result = await Task.Run(()=>Encode(input,output,preset,mb,job.Token,progress));
            bar.Value = 100;
            status.Text = String.Format("Готово   {0:0.##} → {1:0.##} МБ\n{2}",new FileInfo(input).Length/1e6,new FileInfo(result).Length/1e6,Path.GetFileName(result));
        }
        catch(OperationCanceledException) {status.Text="Сжатие отменено.";bar.Value=0;}
        catch(Exception e) {status.Text=e.Message;}
        finally {
            job.Dispose();
            job=null;
            choose.Enabled=mode.Enabled=true;
            size.Enabled=preset==0;
            start.Text=result==null ? "Сжать" : "Показать в папке";
        }
    }

    static string Execute(string args,CancellationToken token,Action<string> line)
    {
        token.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(PortableMedia.Executable,"-nostdin -hide_banner -nostats -n "+args) {
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardError=true,StandardErrorEncoding=Encoding.UTF8
        };
        using(var p = Process.Start(info))
        using(token.Register(delegate {try {p.Kill();} catch(Exception) {}})) {
            var log = new StringBuilder();
            string s;
            while((s=p.StandardError.ReadLine())!=null) {
                if(line!=null) line(s);
                if(log.Length<65536) log.AppendLine(s);
            }
            p.WaitForExit();
            token.ThrowIfCancellationRequested();
            if(line!=null && p.ExitCode!=0)
                throw new IOException("Сжатие не удалось. Проверьте формат видео и свободное место.");
            return log.ToString();
        }
    }

    static string Encode(string input,string output,int preset,int mb,CancellationToken token,IProgress<int> progress)
    {
        output=VideoFiles.NewTarget(output,"mp4");
        string source = "-i \""+input+"\" ";
        string meta = Execute(source,token,null);
        var match = Regex.Match(meta,@"Duration: (\d+):(\d+):([\d.]+)");
        if(!match.Success) throw new IOException("Не удалось определить длительность видео.");
        double duration = int.Parse(match.Groups[1].Value)*3600 + int.Parse(match.Groups[2].Value)*60 + double.Parse(match.Groups[3].Value,CultureInfo.InvariantCulture);
        if(duration<=0) throw new IOException("Пустое видео.");
        bool audio = meta.Contains("Audio:");
        int rate = (int)Math.Min(500000,mb*7840.0/duration) - (audio ? 128 : 0);
        if(preset==0 && rate<100) throw new IOException("Для такой длительности выберите больший размер.");
        string prefix = Path.Combine(Path.GetDirectoryName(output),Guid.NewGuid().ToString("N"));
        string temp = prefix+".mp4";
        try {
            int passes = preset==0 ? 2 : 1;
            int last=-1;
            for(int i=1;i<=passes;i++) {
                string options = source+"-map 0:V:0 -vf pad=ceil(iw/2)*2:ceil(ih/2)*2 -c:v libx264 -pix_fmt yuv420p -preset veryfast -progress pipe:2 ";
                options += preset==0 ? "-b:v "+rate+"k -pass "+i+" -passlogfile \""+prefix+"\" " : "-crf "+new int[]{0,21,26,32}[preset]+" ";
                options += i<passes ? "-an -f null NUL" : "-map 0:a:0? -c:a aac -b:a 128k -movflags +faststart \""+temp+"\"";
                Execute(options,token,delegate(string s) {
                    long us;
                    if(s.StartsWith("out_time_us=") && long.TryParse(s.Substring(12),out us)) {
                        int percent = (int)Math.Min(99,100*(i-1+us/1e6/duration)/passes);
                        if(percent>last) progress.Report(last=percent);
                    }
                });
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp,output);
            return output;
        }
        finally {
            foreach(string suffix in new[]{".mp4","-0.log","-0.log.mbtree","-0.log.temp","-0.log.mbtree.temp"})
                try {File.Delete(prefix+suffix);} catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
    }
}

