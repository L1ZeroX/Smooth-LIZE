// Smooth LIZE Setup | 2026-12-27 | GPL-3.0-only
using System;
using System.IO;
using System.Threading;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Dialog=System.Windows.Forms.FolderBrowserDialog;
[assembly:AssemblyTitle("Smooth LIZE セットアップ")]
[assembly:AssemblyProduct("Smooth LIZE")]
[assembly:AssemblyDescription("Smooth LIZE 0.6.7 非公式カスタム版の日本語セットアップ")]
[assembly:AssemblyVersion("0.6.7.0")]
[assembly:AssemblyFileVersion("0.6.7.0")]

class Setup {
    const string M="msi.dll";
    [DllImport(M, CharSet=CharSet.Unicode)] static extern uint MsiInstallProduct(string pkg,string options);
    [DllImport(M, CharSet=CharSet.Unicode)] static extern int MsiQueryProductState(string product);
    [DllImport(M, CharSet=CharSet.Unicode)] static extern int MsiGetComponentPath(string product,string component,StringBuilder path,ref uint capacity);
    [DllImport(M)] static extern int MsiSetInternalUI(int level,IntPtr wnd);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int id,ref int value,int size);
#if QA
    const string Product="{CA1C482D-6FD6-4747-BCD5-8D3485BE77CC}", App="Smooth LIZE QA 07";
    const string Upgrade="{BA1A6205-6456-4A77-A9F2-5924554344D2}", Component="{B06926CE-405C-447F-A701-B6B5EABB3CA7}";
#else
    const string Product="{96B9C9CA-AC0B-445F-97EB-F99F8AAE108F}", App="Smooth LIZE";
    const string Upgrade="{0AA4B2DE-7C97-43AB-AA6A-FCF3D35428B1}", Component="{C9B57780-44BC-4A9B-A06B-59230D7873A2}";
#endif
    static readonly string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string home=Path.Combine(local,"Programs","SmoothLIZE");
#if QA
    static readonly string cfg=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"qa-profile","config.toml");
#else
    static readonly string cfg=Path.Combine(Environment.GetEnvironmentVariable("SMOOTH_HOME")??Path.Combine(local,"Smooth"),"config.toml");
#endif
    [DllImport(M, CharSet=CharSet.Unicode)]
    static extern uint MsiEnumRelatedProducts(string code,uint zero,uint index,StringBuilder product);
    static string FindPrevious(){
        var value=new StringBuilder(39);
        for(uint i=0;i<32;i++) {
            uint result=MsiEnumRelatedProducts(Upgrade,0,i,value);
            if(result==259)break;
            if(result!=0)throw new Exception("インストール情報を確認できません。");
            if(!Same(value.ToString(),Product)&&MsiQueryProductState(value.ToString())==5)return value.ToString();
        }
        return Guid.Empty.ToString("B");
    }
    static readonly string Previous=FindPrevious();
    static bool Released(string file) {
        if(!File.Exists(file))return true;
        try { using(var h=File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None))return true; }
        catch(IOException){return false;}
    }
    static int UpdateInstalled(int pid,string dir) {
        var binary=Path.Combine(dir,"smooth.exe");
        var menu=Path.Combine(dir,"SmoothMenu.exe");
        bool desktop=File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),App+".lnk"));
        if(pid>0) {
            try { using(var old=Process.GetProcessById(pid)){
                if(!old.HasExited&&Same(old.MainModule.FileName,binary)&&!old.WaitForExit(15000))
                    throw new Exception("Smooth LIZE の終了を待っています。しばらくしてから再試行してください。");
            }}catch(ArgumentException){} catch(InvalidOperationException){}
        }
        for(int i=0;!Released(binary)||!Released(menu);i++) {
            if(i>=150)throw new Exception("ファイルを使用中です。Smooth LIZE を終了してから再試行してください。");
            Thread.Sleep(100);
        }
        try {Install(dir,desktop);}
        finally {
#if !QA
            if(File.Exists(binary))Process.Start(new ProcessStartInfo(binary){WorkingDirectory=dir,UseShellExecute=false});
#endif
        }
        return 0;
    }
    static string PreviousPath() {
        if(MsiQueryProductState(Previous)!=5)return null;
        uint len=512;var b=new StringBuilder((int)len);
        if(MsiGetComponentPath(Previous,Component,b,ref len)!=3 || !File.Exists(b.ToString()))
            throw new Exception("以前の Smooth LIZE の場所を確認できません。Windows の「インストールされているアプリ」をご確認ください。");
        return Path.GetDirectoryName(b.ToString());
    }
    static bool Same(string a,string b){return string.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static void FirstSettings() {
        if(File.Exists(cfg))return;
        Directory.CreateDirectory(Path.GetDirectoryName(cfg));
        // Never change an existing profile or a file created while setup was open.
        try {
            using(var f=new FileStream(cfg,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var w=new StreamWriter(f,new UTF8Encoding(false)))
                using(var reader=new StreamReader(Asset("defaults"),Encoding.UTF8))w.Write(reader.ReadToEnd());
        } catch(IOException) when(File.Exists(cfg)&&new FileInfo(cfg).Length>0) {}
    }
    readonly string previous=PreviousPath();
    bool defaultsFailed;
    static readonly string[] pageNames={"はじめに","インストール先","内容の確認","完了"};
    static Stream Asset(string id) {return Assembly.GetExecutingAssembly().GetManifestResourceStream(id);}
    static bool Running() {
        int session=Process.GetCurrentProcess().SessionId;
        foreach(var p in Process.GetProcessesByName("smooth")) using(p) {
            try {if(p.SessionId==session && !p.HasExited)return true;} catch(InvalidOperationException){}
        }
        return false;
    }
    Window win;
    TextBox folder,confirm;
    Button next,back,cancel;
    CheckBox desk;
    TextBlock error;
    RadioButton trial,normal,later;
    bool busy;
    int page;
    string target;
    T E<T>(string id) where T:FrameworkElement {return (T)win.FindName(id);}
    static Brush ColorOf(string value){return (Brush)new BrushConverter().ConvertFromString(value);}
    void ShowPage(int p,bool animate=true) {
        page=p;
        error.Text="";
        for(int i=0;i<4;i++) {
            var active=i==p;
            E<StackPanel>("Page"+i).Visibility=active?Visibility.Visible:Visibility.Collapsed;
            E<Border>("B"+i).Background=ColorOf(active?"#25FFFFFF":"Transparent");
            var name=E<TextBlock>("T"+i);
            name.Text=(i<p?"✓  ":"0"+(i+1))+"     "+pageNames[i];
            name.FontWeight=active?FontWeights.Bold:FontWeights.Normal;
            name.Foreground=ColorOf(active?"White":(i<p?"#C7E6EB":"#BDBFD6"));
        }
        next.Content=new[]{"次へ","次へ",previous==null?"インストール":"更新する","完了"}[p];
        back.Visibility=p==1||p==2?Visibility.Visible:Visibility.Collapsed;
        cancel.Visibility=p==3?Visibility.Collapsed:Visibility.Visible;
        if(p==2) {
            confirm.Text=target;
            E<TextBlock>("Links").Text="スタートメニュー"+(desk.IsChecked==true?"   ＋   デスクトップ":"");
            E<TextBlock>("Keep").Text=File.Exists(cfg)
              ?"Smooth の現在の設定を引き継ぎます。起動中の別の Smooth は終了してからご利用ください。"
              :"日本語の2列スタートで開きます。Smooth フォルダーは初期設定でオフです。";
        }
        if(p==3 && Running()) {
            trial.IsEnabled=normal.IsEnabled=false;later.IsChecked=true;
            E<TextBlock>("After").Text="既に Smooth が動いています。現在の Smooth を終了してから、スタートメニューの「Smooth LIZE」を開いてください。";
        }
        if(p==3 && defaultsFailed)
            E<TextBlock>("DoneInfo").Text="初期設定を保存できませんでした。起動後に Settings → General → Language から日本語を選んでください。";
        if(animate && SystemParameters.ClientAreaAnimation) {
            var view=E<Grid>("Pages");
            var shift=new TranslateTransform(); view.RenderTransform=shift;
            var speed=TimeSpan.FromMilliseconds(210);
            shift.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(13,0,speed){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
            view.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.16,1,speed));
        }
        if(animate) next.Focus();
    }
    static string CheckPath(string text,bool desktop) {
        string path=text.Trim().Replace('/','\\');
        if(path.Length<4||path[1]!=':'||path[2]!='\\'||path.IndexOfAny(new[]{'"',';','*','?','<','>','|'})!=-1||path.LastIndexOf(':')!=1)
            throw new Exception("ドライブ名から始まる保存先を入力してください。例  D:\\Apps\\SmoothLIZE");
        path=Path.GetFullPath(path).TrimEnd('\\');
        if(path.Length<4 || path.Length>200 || path.Split('\\').Any(s=>s.EndsWith(".")||s.EndsWith(" ")))
            throw new Exception("保存先はドライブ直下を避け、200文字以内で指定してください。");
        var drive=new DriveInfo(Path.GetPathRoot(path));
        if(drive.DriveType!=DriveType.Fixed || !drive.IsReady)
            throw new Exception("この PC のローカルドライブを選んでください。");
        if(drive.AvailableFreeSpace<64L*1024*1024)
            throw new Exception("このドライブに 64 MB 以上の空き容量を用意してください。");
        string previous=PreviousPath();
        if(previous!=null && !Same(previous,path))
            throw new Exception("以前の Smooth LIZE と同じフォルダーを選んでください。");
        if(previous==null && (File.Exists(path)||(Directory.Exists(path)&&Directory.EnumerateFileSystemEntries(path).Any())))
            throw new Exception("保存先にファイルがあります。空のフォルダーか新しい保存先を選んでください。");
        foreach(var s in new[]{Environment.SpecialFolder.Windows,Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.System}){
            var dir=Environment.GetFolderPath(s);
            if(dir.Length>0 && (path+"\\").StartsWith(dir+"\\",StringComparison.OrdinalIgnoreCase))
                throw new Exception("管理者権限が必要な場所です。ご自分のフォルダーを指定してください。");
        }
        foreach(var s in new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.DesktopDirectory}){
            if(s==Environment.SpecialFolder.DesktopDirectory && !desktop)continue;
            if(previous==null && File.Exists(Path.Combine(Environment.GetFolderPath(s),App+".lnk")))
                throw new Exception("同名のショートカットがあります。既存の「"+App+"」を確認してください。");
        }
        return path;
    }
    static void Install(string path,bool desktop) {
        if(MsiQueryProductState(Product)>0)throw new Exception("既にインストールされています。Windows の「インストールされているアプリ」をご確認ください。");
        path=CheckPath(path,desktop);
        if(PreviousPath()!=null) {
            string binary=Path.Combine(path,"smooth.exe");
            foreach(var proc in Process.GetProcessesByName("smooth"))using(proc) {
                try {
                    if(!proc.HasExited && proc.SessionId==Process.GetCurrentProcess().SessionId && Same(proc.MainModule.FileName,binary))
                        throw new Exception("現在の Smooth LIZE を終了してから、もう一度「更新する」を押してください。");
                } catch(InvalidOperationException) {}
            }
            var v=FileVersionInfo.GetVersionInfo(binary);
            if(new Version(v.FileMajorPart,v.FileMinorPart,v.FileBuildPart)>new Version(0,6,7))
                throw new Exception("既に新しいバージョンが入っています。");
        }
        string dir=Path.Combine(Path.GetTempPath(),"SmoothLIZE-"+Guid.NewGuid().ToString("N"));
        string pkg=Path.Combine(dir,"SmoothLIZE.msi");
        Directory.CreateDirectory(dir);
        try {
            using(var source=Asset("app"))
            using(var dest=new FileStream(pkg,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                source.CopyTo(dest);
            int previous=MsiSetInternalUI(2,IntPtr.Zero);
            uint result;
            try {
                result=MsiInstallProduct(pkg,"INSTALLFOLDER=\""+path+"\" DESKTOPLINK="+(desktop?"1":"0")+" REBOOT=ReallySuppress");
            } finally {MsiSetInternalUI(previous,IntPtr.Zero);}
            if(result!=0 && result!=3010) {
                string msg=result==1618?"別のセットアップが進行中です。完了後にもう一度お試しください。":
                    result==1625?"管理者の設定によりインストールできません。":
                    result==1602?"インストールをキャンセルしました。":
                    "インストールできませんでした。書き込み可能な空のフォルダーを選んでください。";
                throw new Exception(msg+"（Windows Installer "+result+"）");
            }
            if(MsiQueryProductState(Product)!=5 || MsiQueryProductState(Previous)==5 || !File.Exists(Path.Combine(path,"smooth.exe")) || !File.Exists(Path.Combine(path,"SmoothMenu.exe")))
                throw new Exception("インストール結果を確認できません。Windows の「インストールされているアプリ」をご確認ください。");
        } finally {
            try{File.Delete(pkg);Directory.Delete(dir,false);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    // The optional download is verified and never executed by this installer.
    const string GlintUri="https://github.com/shadijhade/glint/releases/download/v1.1.0/Glint-setup.exe";
    const string GlintDigest="E080F6F316CEFA5CCBA4DE4F078A2708E49F4F0894A593C764D744913BAA6832";
    const long GlintLength=32318489;
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid folder,uint flags,IntPtr token,out IntPtr result);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string path,uint access,uint sharing,
        IntPtr attributes,uint mode,uint flags,IntPtr template);
    static string Downloads() {
        Guid folder=new Guid("374DE290-123F-4565-9164-39C4925E467B");IntPtr p;
        Marshal.ThrowExceptionForHR(SHGetKnownFolderPath(ref folder,0,IntPtr.Zero,out p));
        try {return Marshal.PtrToStringUni(p);} finally {Marshal.FreeCoTaskMem(p);}
    }
    static void MarkInternet(string file) {
        using(var h=CreateFileW(file+":Zone.Identifier",0x40000000,0,IntPtr.Zero,2,0x80,IntPtr.Zero)){
            if(h.IsInvalid)throw new IOException("Internet zone unavailable");
            using(var ads=new FileStream(h,FileAccess.Write))
            using(var writer=new StreamWriter(ads,Encoding.ASCII))
                writer.Write("[ZoneTransfer]\r\nZoneId=3\r\nHostUrl="+GlintUri+"\r\n");
        }
    }
    static string DownloadGlint(string dir) {
        if(!Path.IsPathRooted(dir)||!Directory.Exists(dir))throw new DirectoryNotFoundException();
        string temp=Path.Combine(dir,".glint-"+Guid.NewGuid().ToString("N")+".part");
        System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;
        var request=(System.Net.HttpWebRequest)System.Net.WebRequest.Create(GlintUri);
        request.UserAgent="Smooth-LIZE-Setup";request.Timeout=20000;request.ReadWriteTimeout=15000;
        request.MaximumAutomaticRedirections=5;
        bool created=false;
        try {
            using(var response=(System.Net.HttpWebResponse)request.GetResponse()){
                if(response.StatusCode!=System.Net.HttpStatusCode.OK || response.ResponseUri.Scheme!="https" ||
                    (response.ContentLength!=-1 && response.ContentLength!=GlintLength))throw new IOException("Unexpected download");
                using(var input=response.GetResponseStream())
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
                    created=true;
                    var data=new byte[81920];int n;
                    var elapsed=Stopwatch.StartNew();
                    while((n=input.Read(data,0,data.Length))!=0){
                        if(elapsed.Elapsed.TotalSeconds>100)throw new TimeoutException();
                        if(output.Position+n>GlintLength)throw new IOException("Oversized file");
                        output.Write(data,0,n);
                    }
                    if(output.Position!=GlintLength)throw new IOException("Incomplete download");
                    output.Position=0;
                    using(var sha=System.Security.Cryptography.SHA256.Create())
                        if(BitConverter.ToString(sha.ComputeHash(output)).Replace("-","")!=GlintDigest)
                            throw new IOException("Unexpected checksum");
                }
            }
            MarkInternet(temp);
            for(int i=0;i<100;i++){
                string name="Glint-setup-1.1.0"+(i==0?"":" ("+i+")")+".exe";
                string dest=Path.Combine(dir,name);
                if(File.Exists(dest))continue;
                File.Move(temp,dest);created=false;
                return name;
            }
            throw new IOException("No free filename");
        } finally { if(created)try{File.Delete(temp);}catch(IOException){} }
    }
    static string PrepareGlint(string dir) {
#if QA
        return "日本語の準備はテストでは行いません。";
#else
        try {
            var psi=new ProcessStartInfo(Path.Combine(dir,"smooth.exe"),"--prepare-glint-ja"){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=dir
            };
            using(var child=Process.Start(psi)){
                if(child.WaitForExit(10000)) {
                    if(child.ExitCode==0)return "日本語の準備ができました。";
                    if(child.ExitCode==3)return "設定済みの言語を保持しました。";
                }
            }
        } catch(Exception) {}
        return "日本語の設定は Smooth の「全般」で確認してください。";
#endif
    }
    static string GlintStatus(Func<string> directory,string dir=null) {
        try {
            string file=DownloadGlint(directory());
            return "ダウンロードに保存した "+file+" を開いてください。"+PrepareGlint(dir);
        } catch(Exception) {
            return "Glint を保存できませんでした。Smooth LIZE はインストール済みです。「全般」から再度入手できます。";
        }
    }
    async void Advance() {
        if(busy)return;
        bool desktop=desk.IsChecked==true;
        try {
            if(page==1) {target=CheckPath(folder.Text,desktop);folder.Text=target;}
            if(page<2){ShowPage(page+1);return;}
            if(page==3){
                if(!later.IsChecked.Value && !Running())
                    Process.Start(new ProcessStartInfo(Path.Combine(target,"smooth.exe"),trial.IsChecked==true?"--try":""){UseShellExecute=false,WorkingDirectory=target});
                win.Close();return;
            }
            busy=true; next.IsEnabled=back.IsEnabled=cancel.IsEnabled=false;
            error.Text="";next.Content="インストール中…";
            var bar=E<ProgressBar>("Progress");bar.Visibility=Visibility.Visible;bar.IsIndeterminate=true;
            var opt=E<CheckBox>("GlintDownload");
            bool getGlint=opt.IsChecked==true;
            opt.IsEnabled=false;
            try {
                await Task.Run(()=>Install(target,desktop));
                if(getGlint) {
                    var status=E<TextBlock>("GlintStatus");
                    status.Visibility=Visibility.Visible;
                    next.Content="Glint を取得中…";
                    status.Text=await Task.Run(()=>GlintStatus(Downloads,target));
                }
            }
            finally {
                opt.IsEnabled=true;
                bar.IsIndeterminate=false;bar.Visibility=Visibility.Collapsed;
                busy=false;next.Content=previous==null?"インストール":"更新する";next.IsEnabled=back.IsEnabled=cancel.IsEnabled=true;
            }
            try { FirstSettings(); } catch(Exception){defaultsFailed=true;}
            ShowPage(3);
        } catch(Exception ex) {
            if(page==3)later.IsChecked=true;
            error.Text=ex.Message;
        }
    }
    void License() {
        var box=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(18),FontSize=14,FontFamily=new FontFamily("Consolas"),Background=ColorOf("#17192B"),Foreground=Brushes.White};
        using(var text=new StreamReader(Asset("license")))box.Text=text.ReadToEnd();
        var w=new Window{Owner=win,Width=Math.Min(650,win.ActualWidth),Height=Math.Min(465,win.ActualHeight),Content=box,Title="Smooth LIZE  ·  GNU GPL v3",WindowStartupLocation=WindowStartupLocation.CenterOwner};
        w.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape)w.Close();};
        w.ShowDialog();
    }
    void Browse(){
        using(var d=new Dialog()){
            d.Description="保存するフォルダーを選択してください。既存のファイルがある場所では SmoothLIZE サブフォルダーを指定します。";
            d.ShowNewFolderButton=true;
            if(Directory.Exists(folder.Text))d.SelectedPath=folder.Text;
            if(d.ShowDialog(new System.Windows.Forms.NativeWindowOwner(new System.Windows.Interop.WindowInteropHelper(win).Handle))!=System.Windows.Forms.DialogResult.OK)return;
            try {
                var chosen=d.SelectedPath;
                if(Directory.EnumerateFileSystemEntries(chosen).Any() || chosen.Length<=3)chosen=Path.Combine(chosen,"SmoothLIZE");
                folder.Text=chosen;folder.CaretIndex=folder.Text.Length;error.Text="";
            }catch(Exception ex){error.Text=ex.Message;}
        }
    }
    Setup(){
        using(var xml=Asset("ui"))win=(Window)XamlReader.Load(xml);
        using(var image=Asset("icon")) {
            var icon=new IconBitmapDecoder(image,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            win.Icon=E<Image>("Logo").Source=icon.Frames.OrderBy(f=>Math.Abs(f.PixelWidth-64)).First();
        }
        var bounds=SystemParameters.WorkArea;
        if(bounds.Height<win.Height || bounds.Width<win.Width) {
            FrameworkElement original=(FrameworkElement)win.Content;win.Content=null;
            win.Width=Math.Min(win.Width,bounds.Width);win.Height=Math.Min(win.Height,bounds.Height);
            win.Content=new ScrollViewer{Content=original,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
            original.MinWidth=770;original.MinHeight=480;
        }
        win.SourceInitialized+=(s,e)=>{
            int dark=1;
            DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(win).Handle,20,ref dark,4);
        };
        desk=E<CheckBox>("Desktop"); folder=E<TextBox>("Folder");confirm=E<TextBox>("ConfirmPath");folder.Text=home;
        if(previous!=null){
            folder.Text=previous;folder.IsReadOnly=true;E<Button>("Browse").IsEnabled=false;
            desk.IsChecked=File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),App+".lnk"));
            E<TextBlock>("ChooseTitle").Text="Smooth LIZE 0.5.0 を更新";
            E<TextBlock>("ChooseHelp").Text="前回の保存先を使って 0.6.7 に更新します。\n起動中の Smooth LIZE は、更新する前に終了してください。";
            E<TextBlock>("Plan").Text="以前の Smooth LIZE のファイルを 0.6.7 に更新します。";
            E<TextBlock>("DoneTitle").Text="更新完了";
        }
        trial=E<RadioButton>("Try");normal=E<RadioButton>("Run");later=E<RadioButton>("Later");
        error=E<TextBlock>("Problem");
        back=E<Button>("Back");next=E<Button>("Next");cancel=E<Button>("Cancel");
        cancel.Click+=(s,e)=>win.Close();back.Click+=(s,e)=>ShowPage(page-1);next.Click+=(s,e)=>Advance();
        E<Button>("Browse").Click+=(s,e)=>Browse();E<Button>("License").Click+=(s,e)=>License();
        E<TextBlock>("Space").Text="必要な空き容量の目安  64 MB    ·    このユーザーのみ";
        win.Closing+=(s,e)=>e.Cancel=busy;
        win.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape&&!busy)win.Close();};
        ShowPage(0,false);
    }
#if QA
    void Preview(string dir){
        Directory.CreateDirectory(dir);
        var root=E<Grid>("Root");
        root.Width=784;root.Height=485;
        folder.Text=target=@"D:\アプリ\SmoothLIZE";
        for(int i=0;i<4;i++){
            ShowPage(i,false);
            if(i==3){trial.IsEnabled=normal.IsEnabled=true;normal.IsChecked=true;E<TextBlock>("After").Text="お試しを終えたら Smooth を一度終了して、スタートメニューから通常起動できます。";}
            if(i==2)E<TextBlock>("Keep").Text="日本語の2列スタートで開きます。Smooth フォルダーは初期設定でオフです。";
            root.Measure(new Size(784,485));root.Arrange(new Rect(0,0,784,485));root.UpdateLayout();
            var bitmap=new RenderTargetBitmap(784,485,96,96,PixelFormats.Pbgra32);bitmap.Render(root);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
            using(var file=File.Create(Path.Combine(dir,"step"+i+".png")))png.Save(file);
        }
    }
#endif
    [STAThread]
    static int Main(string[] args) {
        try {
            using (var mutex=new Mutex(true,@"Local\SmoothLIZE.Setup."+Product,out bool unique)){
                if(!unique){MessageBox.Show("セットアップは既に開いています。",App);return 1;}
#if QA
                if(args.Length==1&&args[0]=="qa-defaults"){FirstSettings();return 0;}
                if(args.Length==2&&args[0]=="qa-fail-glint") {
                    Install(args[1],false);FirstSettings();
                    string status=GlintStatus(delegate{throw new DirectoryNotFoundException();});
                    return status.Contains("保存できません") && MsiQueryProductState(Product)==5 ? 0:1;
                }
                if(args.Length==2&&args[0]=="qa-glint"){DownloadGlint(args[1]);return 0;}
                if(args.Length==2&&args[0]=="preview"){new Setup().Preview(args[1]);return 0;}
                if(args.Length==2&&(args[0]=="install" || args[0]=="desktop")){Install(args[1],args[0]=="desktop");FirstSettings();return 0;}
#endif
                if(Environment.OSVersion.Version.Build<22000||!Environment.Is64BitOperatingSystem){
                    MessageBox.Show("Windows 11 x64 の PC で実行してください。",App);return 1;
                }
                if(MsiQueryProductState(Product)>0){
                    MessageBox.Show("既にインストールされています。スタートメニューから「Smooth LIZE」を開いてください。\n再インストールするには、Windows の設定から「Smooth LIZE」を一度削除します。",App);return 0;
                }
                int pid;
                if(args.Length==2&&args[0]=="--update-from"&&int.TryParse(args[1],out pid)&&pid>=0){
                    var dir=PreviousPath();
                    if(dir!=null)return UpdateInstalled(pid,dir);
                }
                var wizard=new Setup();wizard.win.ShowDialog();return 0;
            }
        }catch(Exception ex){
#if QA
            File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"wizard-error.txt"),ex.ToString());
#else
            MessageBox.Show("セットアップを開始できませんでした。\n"+ex.Message,App);
#endif
            return 1;
        }
    }
}
namespace System.Windows.Forms {
    sealed class NativeWindowOwner : IWin32Window {
        public IntPtr Handle { get; private set; }
        public NativeWindowOwner(IntPtr value) { Handle=value; }
    }
}
