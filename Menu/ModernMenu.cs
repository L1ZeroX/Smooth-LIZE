// Smooth LIZE - desktop Windows 11 XAML menu handoff, GPL-3.0-only
using System;
using System.Threading;
using System.Windows;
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
  static long modernSince;
  static int probes;
  static void ModernStop() {
    Interlocked.Increment(ref modernGeneration);modernHwnd=IntPtr.Zero;
  }
  static bool OnDesktop(IntPtr w,uint pid) {
    IntPtr f=Desk.GetForegroundWindow();
    if(f==IntPtr.Zero)return false;
    uint fp;GetWindowThreadProcessId(f,out fp);
    if(fp!=pid)return false;
    if(Desktop(f))return true;
    if(f!=w && GetAncestor(f,2)!=w)return false;
    IntPtr parent=GetWindow(w,4); // GW_OWNER
    return parent!=IntPtr.Zero&&Desktop(parent);
  }
  static bool CancelKeys() {
    return GetAsyncKeyState(16)<0||GetAsyncKeyState(27)<0||GetAsyncKeyState(1)<0;
  }
  // Explorer-only SHOW/POPUPSTART hooks run on the dispatch thread. UIA calls
  // are off that thread and scoped to the single popup, never the desktop tree.
  static void ModernEvent(uint evt,IntPtr w,uint tid,int obj){
    if(evt==7||evt==0x8003){
      if(w==modernHwnd&&(obj==0||!IsWindowVisible(w)))ModernStop();
      return;
    }
    if(!XamlPopup(Desk.Class(w))||(CancelKeys()&&!Direct.RecentRelease))return;
    // A WinEvent may have been raised by a different thread within Explorer.
    uint source;tid=GetWindowThreadProcessId(w,out source);
    if(tid==0||!OnDesktopOfShell(w,tid))return;
    uint pid;GetWindowThreadProcessId(owner,out pid);
    if(w==modernHwnd&&Desk.Now-modernSince<900)return;
    if(Interlocked.CompareExchange(ref probes,0,0)>=2)return;
    modernHwnd=w;modernSince=Desk.Now;
    int ticket=Interlocked.Increment(ref modernGeneration);
    long limit=Desk.Now+750;
    Interlocked.Increment(ref probes);
    ThreadPool.QueueUserWorkItem(delegate {
     try {
      Func<bool> live=delegate{
       uint process;
       return Interlocked.CompareExchange(ref modernGeneration,0,0)==ticket&&Desk.Now<=limit&&
        GetWindowThreadProcessId(w,out process)==tid&&process==pid&&IsWindowVisible(w)&&
        XamlPopup(Desk.Class(w))&&!CancelKeys()&&OnDesktop(w,pid);
      };
      foreach(int delay in new[]{0,28,72,140}) {
       if(delay!=0)Thread.Sleep(delay);
       if(!live()){if(delay==0)continue;return;}
       Box b;if(!GetWindowRect(w,out b)||b.W<105||b.H<65||b.W>1800||b.H>6000)continue;
       try {
        if(ExpandPopup(w,pid,b,live))return;
       }catch(ElementNotAvailableException){}catch(COMException){}
      }
     }catch(Exception){ /* Fail open to the untouched Windows menu. */ }
     finally{Interlocked.Decrement(ref probes);}
    });
  }
  static bool OnDesktopOfShell(IntPtr w,uint tid) {
    uint pid,app;
    GetWindowThreadProcessId(owner,out pid);
    return pid!=0&&GetWindowThreadProcessId(w,out app)==tid&&app==pid&&OnDesktop(w,pid);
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
   var items=root.FindAll(TreeScope.Descendants,new OrCondition(
    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.MenuItem),
    new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button)));
   if(items.Count>120)return false;
   InvokePattern hit=null;
   for(int n=items.Count-1;n>=0;n--){
    if(!live())return false;
    var candidate=MatchItem(items[n],pid,box);
    if(candidate!=null){if(hit!=null)return false;hit=candidate;}
   }
   // Some XAML islands expose their children through the owning tree, but
   // still report the row at its screen coordinates. Never click a coordinate.
   if(hit==null && items.Count==0 && live()){
    foreach(int depth in new[]{24,40,65}){
     var node=AutomationElement.FromPoint(new Point((box.L+box.R)*.5,box.B-depth));
     for(int i=0;node!=null&&i<4&&live();i++){
      if(node.Current.ProcessId!=pid)break;
      hit=MatchItem(node,pid,box);
      if(hit!=null)break;
      node=TreeWalker.ControlViewWalker.GetParent(node);
     }
     if(hit!=null)break;
    }
   }
   if(hit==null||!live())return false;
   // After Invoke returns, the original XAML object may already be gone.
   // Never retry an ambiguous invocation.
   try {hit.Invoke();}catch(Exception){}
   return true;
  }
 }
}
