// Standalone console harness; only synthetic files/controls. No screen capture,
// global hotkey registration, preference changes, network or visible windows.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

internal static class DialogLookTests {
    static int checks;
    const BindingFlags Internal=BindingFlags.NonPublic|BindingFlags.Instance;
    static void Check(bool q,string label){if(!q)throw new Exception(label);Console.WriteLine("OK "+label);checks++;}
    static bool Shown(Control c){return (bool)typeof(Control).GetMethod("GetState",Internal).Invoke(c,new object[]{2});}
    static Control[] Children(Control p){return p.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(Children(c))).ToArray();}
    static void Event(Control c,string name,EventArgs e){typeof(Control).GetMethod(name,Internal).Invoke(c,new object[]{e});}
    static void Frame(Form f){
        var all=Children(f);
        Check(f.FormBorderStyle==FormBorderStyle.None && f.BackColor.ToArgb()==Color.FromArgb(23,22,24).ToArgb(),"no system white caption: "+f.Text);
        Check(all.Any(c=>c.Name=="LumoClose" && c.AccessibleName=="Закрыть окно"),"accessible close: "+f.Text);
        using(var image=new Bitmap(f.Width,f.Height)) {
            f.DrawToBitmap(image,new Rectangle(Point.Empty,f.Size));
            Check(image.GetPixel(f.Width/2,8).ToArgb()==f.BackColor.ToArgb(),"rendered dark caption: "+f.Text);
        }
        foreach(var c in all) if(Shown(c)){
            var parent=c.Parent;
            if(c.Left<0 || c.Top<0 || c.Right>parent.ClientSize.Width+1 || c.Bottom>parent.ClientSize.Height+1)
                throw new Exception("Outside parent: "+c.GetType()+" "+c.Text+" "+c.Bounds+" / "+parent.ClientSize);
        }
        Check(true,"all visible controls within parents: "+f.Text);
    }
    static void MainCore() {
        using(var f=new Compress(null,Path.GetTempPath())){
            var all=Children(f);
            var combo=all.OfType<ComboBox>().Single();
            var size=all.OfType<NumericUpDown>().Single();
            var go=(Button)f.AcceptButton;
            Check(!go.Enabled && combo.SelectedIndex==2 && combo.Items.Count==4,"no default input, balanced default + all 4 presets");
            Check(!Shown(size) && !Shown(all.OfType<ProgressBar>().Single()),"no unused target-size or idle progress bar");
            combo.SelectedIndex=0;
            Check(Shown(size)&&size.Value==25&&size.Minimum==1&&size.Maximum==100000,"target-size mode editable");
            combo.SelectedIndex=3;
            Check(!Shown(size),"target size disappears when irrelevant");
            Frame(f);
            f.Scale(new SizeF(1.25f,1.25f));Frame(f);
        }
        string temp=Path.Combine(Path.GetTempPath(),"Lumo-test-"+Guid.NewGuid().ToString("N")+".mp4");
        try{
            File.WriteAllBytes(temp,new byte[]{1,2});
            using(var f=new Compress(temp,Path.GetTempPath())){
                Check(((Button)f.AcceptButton).Enabled && Children(f).Any(c=>c.Text==Path.GetFileName(temp)),"preselected source shows basename and enables action");
            }
        }finally{if(File.Exists(temp))File.Delete(temp);}
        var old=new[]{Keys.Control|Keys.Shift|Keys.F9,Keys.Control|Keys.F10,Keys.Alt|Keys.F8};
        Keys[] seen=null;
        using(var f=Hotkeys.BuildEditor(old,delegate(Keys[] d){seen=(Keys[])d.Clone();return d[0]==d[1]?"Это сочетание занято.":null;})){
            var all=Children(f);var fields=all.OfType<TextBox>().OrderBy(c=>c.Name).ToArray();
            Check(fields.Length==3 && (f.CancelButton as Button).DialogResult==DialogResult.Cancel,"all three shortcuts and Escape/cancel");
            Check(fields[0].Text=="Ctrl+Shift+F9","existing modifier display");
            Event(fields[0],"OnKeyDown",new KeyEventArgs(Keys.B));
            Check(fields[0].Text=="Ctrl+Shift+F9","invalid unmodified letter rejected");
            Event(fields[0],"OnKeyDown",new KeyEventArgs(Keys.Control|Keys.F10));
            Check(fields[0].Text=="Ctrl+F10" && old[0]==(Keys.Control|Keys.Shift|Keys.F9),"editing does not mutate live bindings");
            Event((Button)f.AcceptButton,"OnClick",EventArgs.Empty);
            Check(seen!=null && seen[0]==seen[1] && f.DialogResult!=DialogResult.OK && all.Any(c=>c.Text=="Это сочетание занято."),"collision feedback keeps editor open");
            Event(fields[0],"OnKeyDown",new KeyEventArgs(Keys.Alt|Keys.Y));
            Event((Button)f.AcceptButton,"OnClick",EventArgs.Empty);
            Check(f.DialogResult==DialogResult.OK && seen[0]==(Keys.Alt|Keys.Y),"valid binding accepted");
            Frame(f);f.Scale(new SizeF(1.25f,1.25f));Frame(f);
        }
    }
    [STAThread] static int Main(){
        try{MainCore();Console.WriteLine(checks+" passed");return 0;}
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
