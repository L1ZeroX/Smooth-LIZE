// Smooth LIZE - desktop Windows 11 XAML menu handoff, GPL-3.0-only
using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Automation;
using System.Runtime.InteropServices;
using System.Collections.Generic;

namespace LizeDesk {
 internal static partial class MenuGlass {
  // UI Automation fallback for a modern desktop menu already visible.
  // Only request expansion. Explorer remains responsible for its commands.
  static readonly HashSet<string> ExpandLabels=new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
   "その他のオプションを確認","その他のオプションを表示","その他のオプションを表示する",
   "Show more options","Weitere Optionen anzeigen","Afficher plus d’options",
   "Afficher plus d'options","Mostrar más opciones","Mostrar mais opções",
   "Mostra altre opzioni","Meer opties weergeven","Pokaż więcej opcji",
   "显示更多选项","顯示其他選項","顯示更多選項","더 많은 옵션 표시","Показать дополнительные параметры"
  };
  internal static bool IsMore(string label) {
   if(String.IsNullOrEmpty(label))return false;
   string name=label.Trim().Replace("&","").Replace("\u200e","").Replace("\u200f","");
   int shortcut=name.IndexOf('\t');
   if(shortcut>0) name=name.Substring(0,shortcut).TrimEnd();
   foreach(string tail in new[]{" (Shift+F10)"," Shift+F10"," (Shift + F10)"," Shift + F10","(&M)","(M)"})
    if(name.EndsWith(tail,StringComparison.OrdinalIgnoreCase))name=name.Substring(0,name.Length-tail.Length).TrimEnd();
   return ExpandLabels.Contains(name);
  }
  internal static bool XamlPopup(string cls) {
   return cls=="Microsoft.UI.Content.PopupWindowSiteBridge"||cls=="Xaml_WindowedPopupClass"||
     cls=="Windows.UI.Content.PopupWindowSiteBridge"||cls=="Microsoft.UI.Content.PopupWindowSiteBridge.WindowClass";
  }
  [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,uint cmd);
  static int modernGeneration;
  static IntPtr modernHwnd;
  static int modernEpoch;
  static bool probing,invoked;
  internal static bool Busy(IntPtr seen,int previous,IntPtr window,int epoch,bool running,bool requested){
    return window==seen&&epoch==previous&&(running||requested);
  }
  static int probes;
  static DispatcherTimer recovery;
  static Action newestProbe;
  // There are at most two in-flight UIA calls. Keep only the newest waiting
  // window when a burst of clicks outpaces a slow provider.
  static void StartProbe(Action probe){
    if(Volatile.Read(ref probes)>=2){newestProbe=probe;return;}
    newestProbe=null;
    probe();
  }
  static void DrainProbe(){
    Action latest=newestProbe;
    if(latest!=null)StartProbe(latest);
  }
  static void StopRecovery(){
    if(recovery!=null){recovery.Stop();recovery=null;}
  }
  static void CancelExpansion(){
    Direct.CancelPending();StopRecovery();ModernStop();
  }
  static void ModernStop() {
    Interlocked.Increment(ref modernGeneration);modernHwnd=IntPtr.Zero;newestProbe=null;probing=invoked=false;
  }
  static bool IsShellPopup(IntPtr w){
#if TEST
    return owner!=IntPtr.Zero&&w==owner;
#else
    return XamlPopup(Desk.Class(w));
#endif
  }
#if TEST
  internal static long TestInvokeAt;
  internal static bool TestPressure() {
    if(Volatile.Read(ref probes)!=0)return false;
    int executed=0;
    try{
      Interlocked.Exchange(ref probes,2);
      for(int i=1;i<=100;i++){
        int tag=i;
        StartProbe(delegate{executed+=tag;});
      }
      if(executed!=0)return false;
      Interlocked.Exchange(ref probes,0);
      DrainProbe();DrainProbe();
      return executed==100;
    }finally{Interlocked.Exchange(ref probes,0);newestProbe=null;}
  }
  internal static void TestShowEvent(IntPtr w){ModernEvent(0x8002,w,0,0);}
  // Use only the test process's WPF fixture. No changes to Explorer.
  internal static void TestRelease(IntPtr window,Box b){
    uint pid;GetWindowThreadProcessId(window,out pid);
    if(pid!=(uint)System.Diagnostics.Process.GetCurrentProcess().Id)throw new InvalidOperationException();
    owner=window;expandEnabled=true;
    Direct.CancelPending();
    RecoverAfterClick(pid,b.L,b.T,Direct.Epoch);
  }
#endif
  static bool OnDesktop(IntPtr w,uint pid) {
#if TEST
    if(w==owner&&pid==(uint)System.Diagnostics.Process.GetCurrentProcess().Id)return true;
#endif
    IntPtr f=Desk.GetForegroundWindow();
    if(f==IntPtr.Zero)return false;
    uint fp;GetWindowThreadProcessId(f,out fp);
    if(fp!=pid)return false;
    if(Desktop(f))return desktopEnabled;
    if(f!=w && GetAncestor(f,2)!=w)return false;
    IntPtr parent=GetWindow(w,4); // GW_OWNER
    return desktopEnabled&&parent!=IntPtr.Zero&&Desktop(parent);
  }
  static bool Pressed(int key){
#if TEST
    return false;
#else
    return GetAsyncKeyState(key)<0;
#endif
  }
  static bool CancelKeys(bool allowReleaseShift=false) {
    return (Pressed(16)&&!allowReleaseShift)||Pressed(27)||Pressed(1)||
     Pressed(17)||Pressed(18)||Pressed(91)||Pressed(92);
  }
  internal static bool SameBounds(Box a,Box b){
    return a.L==b.L&&a.T==b.T&&a.R==b.R&&a.B==b.B;
  }
  internal static bool NearClick(Box b,int x,int y){
    return b.W>=105&&b.W<=1800&&b.H>=65&&b.H<=6000&&
     x>=b.L-80&&x<=b.R+80&&y>=b.T-80&&y<=b.B+80;
  }
  // Absolute offsets from the click (discovery) or SHOW (accessibility).
  // Skip missed ticks instead of adding the cost of every slow UIA call to
  // the waits or issuing several synchronous requests to catch up.
  static readonly int[] handoffAt={0,12,24,45,85,160,300,560,900};
  static int NextHandoffDelay(ref int index,long elapsed){
    if(index==0){index++;return 0;}
    while(index<handoffAt.Length&&handoffAt[index]<=elapsed)index++;
    return index==handoffAt.Length?-1:handoffAt[index++]-(int)elapsed;
  }
  // A missed SHOW event must not leave the user at "Show more options".
  // Only run after an unmodified click in the desktop view. No idle polling.
  static void RecoverAfterClick(uint pid,int x,int y,int epoch){
    long start=Desk.Now,until=start+1100;
    timer.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
     if(epoch!=Direct.Epoch||!expandEnabled||Desk.Now>until)return;
     StopRecovery();
     var wait=new DispatcherTimer(DispatcherPriority.Input);
     recovery=wait;
     int index=0;
     wait.Interval=TimeSpan.FromMilliseconds(NextHandoffDelay(ref index,Desk.Now-start));
     wait.Tick+=delegate{
      wait.Stop();
      try{
       if(wait!=recovery)return;
       recovery=null;
       if(!expandEnabled||epoch!=Direct.Epoch||Desk.Now>until)return;
       if(CancelKeys(Direct.RecentRelease)||modernEpoch==epoch&&invoked)return;
       uint shell;
       if(owner==IntPtr.Zero||GetWindowThreadProcessId(owner,out shell)==0||shell!=pid)return;
       IntPtr candidate=IntPtr.Zero;
       bool several=false;
       EnumWindows(delegate(IntPtr w,IntPtr unused){
         uint proc;Box b;
         if(GetWindowThreadProcessId(w,out proc)==0||proc!=pid||!IsWindowVisible(w)||
            !IsShellPopup(w)||!GetWindowRect(w,out b)||!NearClick(b,x,y)||!OnDesktop(w,pid))return true;
         if(!several&&candidate!=IntPtr.Zero){several=true;return false;}
         candidate=w;return true;
       },IntPtr.Zero);
       if(epoch!=Direct.Epoch)return;
       if(!several&&candidate!=IntPtr.Zero){
        ModernEvent(0x8002,candidate,0,0);
        if(modernHwnd==candidate&&modernEpoch==epoch&&invoked)return;
       }
       int delay=NextHandoffDelay(ref index,Desk.Now-start);
       if(delay>=0&&epoch==Direct.Epoch){recovery=wait;wait.Interval=TimeSpan.FromMilliseconds(delay);wait.Start();}
      }catch(Exception){} // No synthetic click or command when the shell is changing.
     };
     wait.Start();
    }));
  }
  // Visibility, focus and the accessible item tree are often published at
  // different times. An incomplete snapshot isn't a cancellation.
  internal static bool RetryPopup(Func<bool> current,Func<bool> attempt,Action<int> pause,Func<long> clock=null){
    if(clock==null)clock=()=>Desk.Now;
    long start=clock();
    int index=0;
    while(current()){
     int delay=NextHandoffDelay(ref index,clock()-start);
     if(delay<0)return false;
     if(delay!=0)pause(delay);
     if(!current())return false;
     try{if(attempt())return true;}
     catch(ElementNotAvailableException){}catch(COMException){}catch(InvalidOperationException){}
    }
    return false;
  }
  // Explorer-only SHOW/POPUPSTART hooks run on the dispatch thread. UIA calls
  // are off that thread and scoped to the single popup, never the desktop tree.
  static void ModernEvent(uint evt,IntPtr w,uint tid,int obj){
    if(evt==7||evt==0x8003){
      if(w==modernHwnd&&!IsWindowVisible(w))ModernStop();
      return;
    }
    if(!IsShellPopup(w)||CancelKeys(Direct.RecentRelease))return;
    // A WinEvent may have been raised by a different thread within Explorer.
    uint source;tid=GetWindowThreadProcessId(w,out source);
    uint pid=source;
    if(tid==0||pid==0)return;
    Site folder=null;
    if(!OnDesktop(w,pid)){
      folder=CurrentSite(pid,true);
      if(folder!=null&&folder.Kind==Surface.Folder){
        var mouse=System.Windows.Forms.Cursor.Position;
        var gui=new Info{cb=Marshal.SizeOf(typeof(Info))};
        if(!FolderPoint(folder.Root,mouse)&&(!GetGUIThreadInfo(0,ref gui)||!InView(gui.focus,folder.Root)))return;
      }else{
        folder=null;
        if(pid!=shellProcess||!desktopEnabled||!Desktop(GetWindow(w,4)))return;
      }
    }
    int epoch=Direct.Epoch;
    if(Busy(modernHwnd,modernEpoch,w,epoch,probing,invoked))return;
    modernHwnd=w;modernEpoch=epoch;probing=true;invoked=false;
    int ticket=Interlocked.Increment(ref modernGeneration);
    long limit=Desk.Now+1250;
    StartProbe(delegate{
     if(ticket!=modernGeneration||epoch!=Direct.Epoch||Desk.Now>limit){
      if(ticket==modernGeneration)ModernStop();
      return;
     }
     Interlocked.Increment(ref probes);
     ThreadPool.QueueUserWorkItem(delegate {
     bool requested=false;
     try {
      Func<bool> current=delegate{
       return Volatile.Read(ref modernGeneration)==ticket&&epoch==Direct.Epoch&&Desk.Now<=limit&&
         !Pressed(27)&&!Pressed(1);
      };
      Func<bool> live=delegate{
       uint process;
       return current()&&GetWindowThreadProcessId(w,out process)==tid&&process==pid&&IsWindowVisible(w)&&
        IsShellPopup(w)&&!Pressed(2)&&!CancelKeys()&&(folder!=null?folder.Active():OnDesktop(w,pid));
      };
      requested=RetryPopup(current,delegate{
       if(!live())return false;
       Box b;if(!GetWindowRect(w,out b)||b.W<105||b.H<65||b.W>1800||b.H>6000)return false;
       return ExpandPopup(w,pid,b,live);
      },delegate(int delay){
       // Obsolete retries should not occupy a slot for the entire backoff.
       for(int left=delay;left>0&&current();left-=12)Thread.Sleep(Math.Min(12,left));
      });
     }catch(Exception){ /* Leave unrecognized windows alone. */ }
     finally{
      Interlocked.Decrement(ref probes);
      timer.Dispatcher.BeginInvoke(new Action(delegate{
       if(Volatile.Read(ref modernGeneration)==ticket){
        probing=false;invoked=requested;
        if(requested&&epoch==Direct.Epoch)StopRecovery();
       }
       DrainProbe();
      }));
     }
     });
    });
  }

  // Require an enabled, visible menu item in the lower portion of this popup.
  // Refuse command labels that merely contain the requested text.
  static InvokePattern MatchItem(AutomationElement element,uint pid,Box b) {
    var info=element.Current;
    if(info.ProcessId!=pid||info.IsOffscreen||!info.IsEnabled||
       (info.ControlType!=ControlType.MenuItem&&info.ControlType!=ControlType.Button)||
       !IsMore(info.Name))return null;
    var r=info.BoundingRectangle;
    if(r.IsEmpty||r.Width<30||r.Height<10||r.Left<b.L-3||r.Right>b.R+3||
       r.Top<b.T+b.H*.46||r.Bottom>b.B+3||b.B-r.Bottom>Math.Max(54,r.Height*1.5))return null;
    object pattern;
    return element.TryGetCurrentPattern(InvokePattern.Pattern,out pattern)?pattern as InvokePattern:null;
  }
  internal static bool ExpandPopup(IntPtr w,uint pid,Box box,Func<bool> live){
   var root=AutomationElement.FromHandle(w);
   if(root==null||root.Current.ProcessId!=pid||!live())return false;
   // Read properties in one provider visit instead of round trips per row.
   var cache=new CacheRequest{TreeScope=TreeScope.Element};
   cache.Add(AutomationElement.NameProperty);
   AutomationElementCollection items;
   using(cache.Activate())items=root.FindAll(TreeScope.Descendants,new OrCondition(
    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.MenuItem),
    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button)));
   if(items.Count>120)return false;
   InvokePattern hit=null;AutomationElement row=null;
   for(int n=items.Count-1;n>=0;n--){
    if(!IsMore(items[n].Cached.Name))continue;
    if(!live())return false;
    if(row!=null)return false;
    row=items[n];
   }
   // Some XAML islands expose their children through the owning tree, but
   // still report the row at its screen coordinates. Never click a coordinate.
   if(row==null && live()){
    foreach(int depth in new[]{24,40,65}){
     if(box.H<=depth||!live())break;
     int px=box.L+box.W/2,py=box.B-depth;
     if(!Direct.InWindow(w,px,py))continue;
     var node=AutomationElement.FromPoint(new Point(px,py));
     for(int i=0;node!=null&&i<4&&live();i++){
      if(node.Current.ProcessId!=pid)break;
      hit=MatchItem(node,pid,box);
      if(hit!=null){row=node;break;}
      node=TreeWalker.ControlViewWalker.GetParent(node);
     }
     if(hit!=null)break;
    }
   }
   if(row==null||!live())return false;
   // A reused HWND can describe another menu by the time UIA responds.
   Box now;
   if(!GetWindowRect(w,out now)||!SameBounds(now,box))return false;
   hit=MatchItem(row,pid,now);
   if(hit==null||!live())return false;
   // After Invoke returns, the original XAML object may already be gone.
   // Never retry an ambiguous invocation.
#if TEST
   Interlocked.Exchange(ref TestInvokeAt,Desk.Now);
#endif
   try {hit.Invoke();}catch(Exception){}
   return true;
  }
 }
}
