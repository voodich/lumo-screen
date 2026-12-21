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
    readonly ComboBox mode=new ComboBox();
    readonly NumericUpDown size=new NumericUpDown();
    readonly ProgressBar bar=new ProgressBar();
    readonly ToolTip tips=new ToolTip();
    Label fileName,fileInfo,sizeTitle,status;
    Button choose,start;
    CancellationTokenSource job;
    string inputPath,result;
    readonly string album;

    public Compress(string path,string folder)
    {
        album=folder;
        LumoToolSkin.Setup(this,"Сжатие видео",508,423);
        LumoToolSkin.Word(this,"Сжать видео",24,43,460,35,19f,LumoToolSkin.TextColor,true);
        LumoToolSkin.Word(this,"Сохрани копию поменьше. Исходное видео не изменится.",25,83,459,24,10f,LumoToolSkin.Muted,false);
        var source=LumoToolSkin.Add(this,new Panel{BackColor=LumoToolSkin.Surface},24,120,460,68);
        fileName=LumoToolSkin.Word(source,"",14,7,297,27,11f,LumoToolSkin.TextColor,true);
        fileInfo=LumoToolSkin.Word(source,"",14,35,296,22,9f,LumoToolSkin.Muted,false);
        choose=LumoToolSkin.Button(source,"Выбрать…",318,16,128,36,false);
        choose.AccessibleName="Выбрать исходное видео";
        choose.Click+=delegate {
            using(var dlg=new OpenFileDialog{Title="Выбери видео для сжатия",Filter="Видео|*.mp4;*.mov;*.mkv;*.webm;*.avi;*.m4v;*.ts|Все файлы|*.*"})
                if(dlg.ShowDialog(this)==DialogResult.OK)SelectPath(dlg.FileName);
        };

        LumoToolSkin.Word(this,"Как сжать",25,203,285,23,10f,LumoToolSkin.TextColor,true);
        sizeTitle=LumoToolSkin.Word(this,"Примерно, МБ",342,203,142,23,10f,LumoToolSkin.TextColor,true);
        mode.DropDownStyle=ComboBoxStyle.DropDownList;mode.FlatStyle=FlatStyle.Flat;
        mode.BackColor=LumoToolSkin.Surface;mode.ForeColor=LumoToolSkin.TextColor;
        mode.AccessibleName="Режим сжатия";
        mode.Items.AddRange(new object[]{"До нужного размера","Сохранить больше деталей","Баланс размера и качества","Самый маленький файл"});
        LumoToolSkin.Add(this,mode,24,232,303,30);
        size.Minimum=1;size.Maximum=100000;size.Value=25;size.BorderStyle=BorderStyle.FixedSingle;
        size.BackColor=LumoToolSkin.Surface;size.ForeColor=LumoToolSkin.TextColor;
        size.AccessibleName="Желаемый размер в мегабайтах";
        LumoToolSkin.Add(this,size,341,232,143,30);
        mode.SelectedIndexChanged+=delegate{size.Visible=sizeTitle.Visible=mode.SelectedIndex==0;};
        mode.SelectedIndex=2;

        bar.AccessibleName="Ход сжатия";bar.Visible=false;
        LumoToolSkin.Add(this,bar,24,279,460,6);
        status=LumoToolSkin.Word(this,"",25,290,458,53,10f,LumoToolSkin.Muted,false);
        start=LumoToolSkin.Button(this,"Сжать видео",24,356,460,43,true);
        start.Click+=Run;
        AcceptButton=start;
        FormClosing+=delegate(object sender,FormClosingEventArgs e){
            if(job!=null){e.Cancel=true;job.Cancel();}
        };
        SelectPath(path);
    }

    protected override bool ProcessCmdKey(ref Message msg,Keys key){
        if(key==Keys.Escape && !mode.DroppedDown){Close();return true;}
        return base.ProcessCmdKey(ref msg,key);
    }

    protected override void Dispose(bool disposing){
        if(disposing)tips.Dispose();
        base.Dispose(disposing);
    }

    void SelectPath(string path)
    {
        inputPath=path;result=null;bar.Value=0;bar.Visible=false;
        start.Text="Сжать видео";
        start.Enabled=File.Exists(path);
        fileName.Text=start.Enabled?Path.GetFileName(path):"Видео не выбрано";
        fileInfo.Text=start.Enabled?String.Format("Исходный файл · {0:0.##} МБ",new FileInfo(path).Length/1e6):"MP4, MOV, MKV и другие форматы";
        tips.SetToolTip(fileName,start.Enabled?path:"");
        status.Text=start.Enabled?"Куда сохранить копию, выберешь на следующем шаге.":"Сначала выбери видео. Готовая копия будет в MP4.";
    }

    async void Run(object sender,EventArgs args)
    {
        if(job!=null){job.Cancel();return;}
        if(result!=null){
            try {Process.Start("explorer.exe","/select,\""+result+"\"");}
            catch(Exception e){status.Text=e.Message;}
            return;
        }
        string input=inputPath;
        string output;
        try{
            output=VideoFiles.Choose(this,"Куда сохранить сжатое видео?",album,Path.GetFileNameWithoutExtension(input)+" - сжато","mp4");
            if(output==null)return;
        }catch(Exception e){status.Text=e.Message;return;}
        job=new CancellationTokenSource();
        choose.Enabled=mode.Enabled=size.Enabled=false;
        start.Text="Отменить сжатие";
        int preset=mode.SelectedIndex;
        int mb=(int)size.Value;
        bar.Value=0;bar.Visible=true;
        status.Text="Проверяем видео…";
        try {
            var progress=new Progress<int>(v=>{
                if(job!=null){bar.Value=v;status.Text="Сжимаем видео: "+v+" %";}
            });
            result=await Task.Run(()=>Encode(input,output,preset,mb,job.Token,progress));
            bar.Value=100;
            status.Text=String.Format("Готово: {0:0.##} → {1:0.##} МБ\n{2}",new FileInfo(input).Length/1e6,new FileInfo(result).Length/1e6,Path.GetFileName(result));
        }
        catch(OperationCanceledException){status.Text="Сжатие отменено.";bar.Value=0;}
        catch(Exception e){status.Text=e.Message;}
        finally{
            job.Dispose();
            job=null;
            choose.Enabled=mode.Enabled=size.Enabled=true;
            bar.Visible=result!=null;
            start.Text=result==null?"Сжать видео":"Показать в папке";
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

