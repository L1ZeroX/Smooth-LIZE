// Smooth LIZE 0.6.4 - menu companion, GPL-3.0-only
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
[assembly:System.Reflection.AssemblyTitle("Smooth LIZE Menu")]
[assembly:System.Reflection.AssemblyVersion("0.6.4.0")]
namespace LizeDesk {
 internal static class Tiles {
  internal static readonly string Home=Environment.GetEnvironmentVariable("SMOOTH_HOME")??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Smooth");
 }
 internal static class FolderWindow {internal const float Radius=50,PanelWidth=536;}
 internal static class DeskHover {internal static void Clear(){}}
 internal static class Desk {
  internal static readonly string Bin=AppDomain.CurrentDomain.BaseDirectory;
  static readonly Stopwatch clock=Stopwatch.StartNew();
  internal static long Now{get{return clock.ElapsedMilliseconds;}}
  internal static void Log(string s){Trace.WriteLine(s);}
  [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")]static extern IntPtr GetShellWindow();
  [DllImport("user32.dll")]internal static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr w,StringBuilder name,int n);
  internal static string Class(IntPtr w){var s=new StringBuilder(128);GetClassName(w,s,128);return s.ToString();}
  [STAThread] static int Main(string[] args){
   SetProcessDPIAware();
   if(args.Length!=1)return 2;
   try{
    if(args[0]=="--verify"){
      var cfg=Path.Combine(Tiles.Home,"config.toml");
      if(!File.Exists(cfg)||!Look.Reload(true))return 3;
      return Look.Active.Menu&&Look.Active.Expand&&Look.Active.Motion&&Look.Active.Night&&Look.Active.Calm?0:4;
    }
    int pid;if(!int.TryParse(args[0],out pid))return 2;
    using(var main=Process.GetProcessById(pid)){
     if(main.SessionId!=Process.GetCurrentProcess().SessionId||
        !String.Equals(main.MainModule.FileName,Path.Combine(Bin,"smooth.exe"),StringComparison.OrdinalIgnoreCase))return 2;
     bool unique;
     using(var mutex=new Mutex(true,@"Local\Smooth.LIZE.Menu."+pid,out unique)){
      if(!unique||main.HasExited)return 0;
      var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
      var t=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(650)};
      var deskName=@"Local\LIZE.Desktop."+System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
      Action poll=delegate{
        if(main.HasExited){t.Stop();MenuGlass.Watch(IntPtr.Zero);app.Shutdown();return;}
        if(Look.Reload())MenuGlass.Close();
        Mutex other;
        if(Mutex.TryOpenExisting(deskName,out other)) {
            other.Dispose();
            // The existing desktop helper paints classic menus. Only bridge new ones.
            MenuGlass.Watch(GetShellWindow(),true);
            return;
        }
        MenuGlass.Watch(GetShellWindow());
      };
      Look.Reload(true);
      t.Tick+=delegate{poll();};
      app.Startup+=delegate{t.Start();poll();};
      app.Exit+=delegate{t.Stop();MenuGlass.Watch(IntPtr.Zero);};
      return app.Run();
     }
    }
   }catch(ArgumentException){return 2;}
    catch(Exception e){Log(e.Message);return 1;}
   finally{MenuGlass.Watch(IntPtr.Zero);}
  }
 }
}
