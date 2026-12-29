using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Reflection;
using Forms=System.Windows.Forms;
namespace LizeDesk {
 internal static partial class Desk {
  [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(System.Drawing.Point pt);
  [DllImport("user32.dll")]static extern short GetAsyncKeyState(int k);
  [DllImport("user32.dll")]static extern int GetDoubleClickTime();
  [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr w);
  [DllImport("user32.dll")]static extern bool IsWindow(IntPtr w);
  internal static bool IsDesktop(IntPtr w){
   if(w==IntPtr.Zero||Class(w)!="SysListView32")return false;
   var p=GetParent(w);if(Class(p)!="SHELLDLL_DefView")return false;
   string parent=Class(GetParent(p));return parent=="Progman"||parent=="WorkerW";
  }
  static readonly DispatcherTimer timer=new DispatcherTimer();
  static long now{ get{return Now;} }
  static long delay,expire;
  static readonly object tileLock=new object();
  static volatile HashSet<string> known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  // A redirected desktop can keep old list-view icons after SHCNE_UPDATEITEM.
  // Refresh only the desktop shell view, once per batch, without changing focus.
  internal static bool RefreshDesktop(){
    object shell=null,windows=null,browser=null;
    try{
      shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
      windows=((dynamic)shell).Windows();object loc=0,root=0;int hwnd=0;
      browser=((dynamic)windows).FindWindowSW(ref loc,ref root,8,ref hwnd,1);
      if(browser==null||hwnd==0||!IsWindow(new IntPtr(hwnd)))return false;
      ((dynamic)browser).Refresh();
      Log("Desktop view refreshed");
      return true;
    }catch(Exception e){Log("Desktop refresh "+e.Message);return false;}
    finally{
      foreach(object obj in new[]{browser,windows,shell})
        if(obj!=null&&Marshal.IsComObject(obj))Marshal.ReleaseComObject(obj);
    }
  }
  static void RefreshBatch(){
#if !TEST
    if(!RefreshDesktop()){
      Thread.Sleep(750);
      if(!RefreshDesktop())Log("Desktop view unavailable");
    }
#endif
  }
  internal static bool Listed(string path){return path!=null&&known.Contains(path);}
  static void Reconcile(bool full=false){
    Background(delegate{
      lock(tileLock){
        bool refresh=false;
        foreach(var p in known)try{
          if(!Tiles.Safe(p))continue;
          if(attached&&Look.Active.TilesOn){
            if(full||!Tiles.Managed(p)){
              string result=Tiles.Update(p,true);
              refresh|=result=="installed"||result=="updated";
            }
          }else if(Tiles.Managed(p)){Tiles.Undo(p);refresh=true;}
        }catch(Exception e){Log("Tile "+e.Message);}
        if(refresh)RefreshBatch();
      }
    });
  }
  static bool down,dragging;
  static IntPtr list,pressed;
  static System.Drawing.Point origin;
  static FolderWindow window,ready;
  static long started;
  delegate void DesktopEvent(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
  [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,DesktopEvent callback,uint pid,uint tid,uint flags);
  [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
  [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
  static readonly DesktopEvent changed=OnDesktopEvent;
  static IntPtr captureHook,selectionHook,shellHandle;
  static void WatchDesktop(){
    var handle=Look.Active.Popup||Look.Active.Lift?GetShellWindow():IntPtr.Zero;
    if(handle==shellHandle)return;
    StopWatching();if(handle==IntPtr.Zero)return;
    uint pid;GetWindowThreadProcessId(handle,out pid);if(pid==0)return;
    // Out-of-context accessibility notifications from Explorer only. No system mouse hook.
    captureHook=SetWinEventHook(8,9,IntPtr.Zero,changed,pid,0,2);
    selectionHook=SetWinEventHook(0x8006,0x8006,IntPtr.Zero,changed,pid,0,2);
    shellHandle=handle;
    Log("Desktop events "+(captureHook!=IntPtr.Zero&&selectionHook!=IntPtr.Zero?"ready":"timer fallback"));
  }
  static void StopWatching(){
    if(captureHook!=IntPtr.Zero)UnhookWinEvent(captureHook);
    if(selectionHook!=IntPtr.Zero)UnhookWinEvent(selectionHook);
    captureHook=selectionHook=shellHandle=IntPtr.Zero;
  }
  static void OnDesktopEvent(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time){
    try{
      if(!attached||window!=null||now<delay||!IsDesktop(hwnd))return;
      DeskHover.Clear();
      if(!Look.Active.Popup)return;
      if(evt!=9&&!down&&Key(1)&&!Modified()&&WindowFromPoint(Forms.Cursor.Position)==hwnd){
        BeginPress(hwnd,Forms.Cursor.Position);
      }
      if(down)timer.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(SafePointer));
    }catch{down=false;}
  }
  static void PrepareWindow(){
    if(!attached||ready!=null||!Look.Active.Popup||window!=null)return;
    FolderWindow next=null;
    try{next=new FolderWindow(null);next.Prepare();ready=next;}
    catch(Exception e){if(next!=null)next.Close();Log("Folder preview "+e.GetType().Name);}
  }
  static bool Key(int code){return GetAsyncKeyState(code)<0;}
  static string Selection(){
    object shell=null,windows=null,browser=null,document=null,chosen=null,item=null;
    try{
      shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
      windows=((dynamic)shell).Windows();object loc=0,root=0;int hwnd=0;
      browser=((dynamic)windows).FindWindowSW(ref loc,ref root,8,ref hwnd,1);
      document=((dynamic)browser).Document;
      chosen=((dynamic)document).SelectedItems();
      if(((dynamic)chosen).Count!=1)return null;
      item=((dynamic)chosen).Item(0);
      string path=((dynamic)item).Path;return Tiles.Safe(path)&&known.Contains(path)?path:null;
    }finally{foreach(object x in new[]{item,chosen,document,browser,windows,shell})if(x!=null&&Marshal.IsComObject(x))Marshal.ReleaseComObject(x);}
  }
  static void Display(string path){
    if(window!=null||!Tiles.Safe(path)||!known.Contains(path))return;
    PrepareWindow();
    if(ready==null)return;
    var current=ready;ready=null;window=current;
    current.Closed+=delegate{
      window=null;down=false;delay=now+100;
      timer.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(PrepareWindow));
    };
    try{current.Present(path,origin,started+GetDoubleClickTime());Log("Folder popup shown");}
    catch{window=null;current.Close();throw;}
  }
  static void Interval(int ms){if(timer.Interval.TotalMilliseconds!=ms)timer.Interval=TimeSpan.FromMilliseconds(ms);}
  static bool Modified(){return Key(0x11)||Key(0x10)||Key(0x12)||Key(2)||Key(4);}
  static void BeginPress(IntPtr hwnd,System.Drawing.Point p){
    DeskHover.Clear();
    pressed=hwnd;origin=p;down=true;dragging=false;started=now;
    Interval(12);
  }
  static void SafePointer(){
    if(!attached)return;
    try{Pointer();}catch(Exception e){down=false;delay=now+600;Log("Pointer "+e.GetType().Name);}
  }
  internal static bool Moved(System.Drawing.Point a,System.Drawing.Point b){
    var size=Forms.SystemInformation.DragSize;
    return Math.Abs(a.X-b.X)>Math.Max(3,size.Width)||Math.Abs(a.Y-b.Y)>Math.Max(3,size.Height);
  }
  static void Pointer(){
    if(window!=null||MenuGlass.Showing){down=false;Interval(200);return;}
    if(now<delay){down=false;Interval(55);return;}
    if(!down&&!Key(1)){
      int wait=DeskHover.Poll(GetForegroundWindow()==shellHandle);
      Interval(Look.Active.Popup&&(captureHook==IntPtr.Zero||selectionHook==IntPtr.Zero)?16:wait);
      return;
    }
    if(!Look.Active.Popup){DeskHover.Clear();down=false;Interval(100);return;}
    var pos=Forms.Cursor.Position;
    var current=WindowFromPoint(pos);
    if(current!=list||list==IntPtr.Zero||now>expire){list=IsDesktop(current)?current:IntPtr.Zero;expire=now+1500;}
    if(list==IntPtr.Zero){
      down=false;Interval(75);return;
    }
    Interval(down?12:16);
    if(Modified()){down=false;delay=now+150;return;}
    if(Key(1)){
      if(!down)BeginPress(list,pos);
      if(Moved(origin,pos))dragging=true;
      return;
    }
    if(down){
      down=false;
      if(dragging||pressed!=list||Moved(origin,pos))return;
      var fg=GetForegroundWindow();
      if(Class(fg)!="Progman"&&Class(fg)!="WorkerW"&&fg!=GetParent(GetParent(list)))return;
      var path=Selection();
      if(path!=null&&fg==GetForegroundWindow()&&window==null&&Look.Active.Popup)Display(path);
    }
  }
  internal static void RefreshLater(string p,Tiles.Entry[] items){
    if(!Look.Active.TilesOn||Tiles.Current(p,items))return;
    Background(delegate{try{lock(tileLock){
      if(attached&&Look.Active.TilesOn&&Tiles.Update(p,false)=="updated")RefreshBatch();
    }}catch(Exception e){Log(e.GetType().Name);}});
  }
  static readonly System.Collections.Concurrent.BlockingCollection<ThreadStart> jobs=new System.Collections.Concurrent.BlockingCollection<ThreadStart>();
  static int worker;
  internal static void Background(ThreadStart action){
    jobs.Add(action);
    if(Interlocked.Exchange(ref worker,1)!=0)return;
    var t=new Thread(new ThreadStart(delegate{
      foreach(var job in jobs.GetConsumingEnumerable()){
        try{job();}catch(Exception e){Log("Icon worker "+e.GetType().Name);}
      }
    })){IsBackground=true,Priority=ThreadPriority.BelowNormal,Name="LIZE folder images"};
    t.SetApartmentState(ApartmentState.STA);t.Start();
  }

  static volatile bool attached;
  static Look lastLook;
  static bool timerSet;
  static bool Eligible(string p){
    try{return !File.Exists(Path.Combine(p,"desktop.ini"))||Tiles.Managed(p);}
    catch{return false;}
  }
  static void FolderMode(bool available){
    var next=Look.Active;
    if(!available||!next.Folders){
      if(!attached)return;
      attached=false;down=false;timer.Stop();StopWatching();
      DeskHover.Clear(true);
      if(window!=null)window.Close();
      if(ready!=null){ready.Close();ready=null;}
      lastLook=null;
      Reconcile(true);
      return;
    }
    if(!attached){
      // Never enumerate a user's desktop or prepare a popup before opt-in.
      try{known=new HashSet<string>(Tiles.Folders().Where(Eligible),StringComparer.OrdinalIgnoreCase);}
      catch(Exception e){Log("Folder list "+e.GetType().Name);return;}
      attached=true;
      if(!timerSet){timerSet=true;timer.Tick+=delegate{SafePointer();};}
    }
    if(lastLook!=next){
      DeskHover.Clear(true);
      if(window!=null){if(next.Popup)window.UpdateLook();else window.Close();}
      if(ready!=null){ready.Close();ready=null;}
      if(lastLook==null||lastLook.TilesOn!=next.TilesOn||lastLook.Night!=next.Night||lastLook.Fan!=next.Fan)Reconcile(true);
      lastLook=next;
    }
#if !TEST
    WatchDesktop();
    if(next.Popup||next.Lift){
      if(!timer.IsEnabled){Interval(160);timer.Start();}
      if(next.Popup&&ready==null&&window==null)
        timer.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(PrepareWindow));
    }else timer.Stop();
#endif
  }
  static void FolderShutdown(){
    if(!attached&&known.Count==0)return;
    attached=false;timer.Stop();StopWatching();DeskHover.Clear(true);
    // Leave the original folder attributes and icon associations on a clean exit.
    lock(tileLock){
      foreach(var p in known)try{Tiles.Undo(p);}catch(Exception e){Log(e.GetType().Name);}
    }
  }
 }
}
