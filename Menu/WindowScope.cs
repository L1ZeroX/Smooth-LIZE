// Smooth LIZE — file manager popup ownership. GPL-3.0-only
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Point=System.Drawing.Point;

namespace LizeDesk {
 internal static partial class MenuGlass {
  internal enum Surface { None, Desktop, Folder, Glint, App }
  internal sealed class Site {
    internal readonly uint Process;
    internal readonly IntPtr Root;
    internal readonly Surface Kind;
    internal Site(uint pid,IntPtr window,Surface kind){ Process=pid;Root=window;Kind=kind; }
    internal bool IsDesktop { get{return Kind==Surface.Desktop;} }
    internal bool Active(){
      if(Root==IntPtr.Zero||ForegroundRoot()!=Root)return false;
      uint pid;
      return GetWindowThreadProcessId(Root,out pid)!=0&&Process==pid;
    }
  }
  [StructLayout(LayoutKind.Sequential)] struct ItemType {
    public uint cb,mask,type,state,id;
    public IntPtr sub,check,uncheck,data,text;
    public uint length;
    public IntPtr bitmap;
  }
  [DllImport("user32.dll")]static extern bool GetMenuItemInfoW(IntPtr menu,uint i,bool byPosition,ref ItemType info);
  static bool StandardRow(IntPtr menu,uint index){
    // GetMenuState packs a submenu's item count into the high byte, the
    // same bit occupied by MF_OWNERDRAW. Read its real type separately.
    var info=new ItemType{cb=(uint)Marshal.SizeOf(typeof(ItemType)),mask=0x100};
    return GetMenuItemInfoW(menu,index,true,ref info)&&(info.type&0x100)==0;
  }
  [DllImport("user32.dll")]static extern bool ScreenToClient(IntPtr hwnd,ref Point p);
  [DllImport("user32.dll")]static extern IntPtr ChildWindowFromPointEx(IntPtr parent,Point p,uint flags);
  [DllImport("kernel32.dll",SetLastError=true)]static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool QueryFullProcessImageName(IntPtr h,uint flags,StringBuilder buffer,ref int size);
  [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
  static uint shellProcess,peerProcess;
  static bool desktopEnabled,filesEnabled,appsEnabled;
  static Surface peerKind;
  static IntPtr foregroundEvents,peerEvents,peerObjects;
  static readonly Handler foregroundHandler=OnForeground;
  static readonly string winDir=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
  static readonly string localDir=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
  static bool IsFolderWindow(string cls){return cls=="CabinetWClass"||cls=="ExploreWClass";}
  internal static Surface FileHost(string path){
    if(string.Equals(path,Path.Combine(winDir,"explorer.exe"),StringComparison.OrdinalIgnoreCase))return Surface.Folder;
    foreach(string baseDir in new[]{localDir,Path.Combine(localDir,"Programs"),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)})
      if(baseDir!=""&&string.Equals(path,Path.Combine(baseDir,"Glint","Glint.exe"),StringComparison.OrdinalIgnoreCase))return Surface.Glint;
    if(string.IsNullOrEmpty(path)||!Path.IsPathRooted(path))return Surface.None;
    string filename=Path.GetFileName(path);
    foreach(var excluded in new[]{"explorer.exe","Glint.exe","smooth.exe","SmoothMenu.exe","LizeDesk.exe","ShellExperienceHost.exe","StartMenuExperienceHost.exe","SearchHost.exe","LockApp.exe","ApplicationFrameHost.exe","consent.exe"})
      if(string.Equals(filename,excluded,StringComparison.OrdinalIgnoreCase))return Surface.None;
    return Surface.App;
  }
  static Surface FileProcess(uint pid){
    // Limited query rights only. Never inspect command lines, documents or screen contents.
    var h=OpenProcess(0x1000,false,pid);if(h==IntPtr.Zero)return Surface.None;
    try{
      int size=1024;var s=new StringBuilder(size);
      return QueryFullProcessImageName(h,0,s,ref size)?FileHost(s.ToString()):Surface.None;
    }finally{CloseHandle(h);}
  }
  static IntPtr ForegroundRoot(){
    var f=Desk.GetForegroundWindow();
    if(f==IntPtr.Zero)return f;
    var root=GetAncestor(f,2);
    if(root==IntPtr.Zero)return IntPtr.Zero;
    string cls=Desk.Class(root);
    if(cls=="#32768"||XamlPopup(cls)){
      var host=GetWindow(root,4);
      if(host!=IntPtr.Zero)root=GetAncestor(host,2);
    }
    return root;
  }
  static void UnwatchPeer(){
    if(peerEvents!=IntPtr.Zero)UnhookWinEvent(peerEvents);
    if(peerObjects!=IntPtr.Zero)UnhookWinEvent(peerObjects);
    peerEvents=peerObjects=IntPtr.Zero;peerProcess=0;peerKind=Surface.None;
  }
  static void EndFiles(){
    if(foregroundEvents!=IntPtr.Zero)UnhookWinEvent(foregroundEvents);
    foregroundEvents=IntPtr.Zero;UnwatchPeer();shellProcess=0;
  }
  static void StartFiles(uint pid){
    shellProcess=pid;
    if(!filesEnabled&&!appsEnabled)return;
    // Only foreground changes are global. Menu and SHOW events stay process-scoped.
    foregroundEvents=SetWinEventHook(3,3,IntPtr.Zero,foregroundHandler,0,0,2);
    ObserveFileHost();
  }
  static void OnForeground(IntPtr h,uint e,IntPtr w,int obj,int child,uint t,uint time){
    if((!filesEnabled&&!appsEnabled)||owner==IntPtr.Zero||h!=foregroundEvents)return;
    try{ObserveFileHost();}catch{UnwatchPeer();}
  }
  static void ObserveFileHost(){
    var root=ForegroundRoot();uint pid;
    if(root==IntPtr.Zero||GetWindowThreadProcessId(root,out pid)==0||pid==0||pid==shellProcess)return;
    if(pid==peerProcess&&peerEvents!=IntPtr.Zero&&(peerKind==Surface.App||peerObjects!=IntPtr.Zero))return;
    Surface kind=FileProcess(pid);
    if(kind==Surface.None||(kind==Surface.App?!appsEnabled:!filesEnabled))return;
    if(kind==Surface.Folder&&!IsFolderWindow(Desk.Class(root)))return;
    UnwatchPeer();peerProcess=pid;peerKind=kind;
    peerEvents=SetWinEventHook(6,7,IntPtr.Zero,handler,pid,0,2);
    // A third party app only needs menu start/end. Do not subscribe to
    // general SHOW events in games, browsers or other unrelated applications.
    if(kind!=Surface.App)peerObjects=SetWinEventHook(0x8002,0x8003,IntPtr.Zero,handler,pid,0,2);
  }
  internal static Surface Classify(Surface source,string cls,bool desktop,bool files,bool apps,bool delegated,bool modern){
    if(String.IsNullOrEmpty(cls)||cls=="#32770"||cls=="Shell_TrayWnd"||cls=="Shell_SecondaryTrayWnd"||cls=="#32768")return Surface.None;
    if(source==Surface.Glint)return files&&!modern?Surface.Glint:Surface.None;
    if(source==Surface.App)return apps&&!modern?Surface.App:Surface.None;
    if(source!=Surface.Folder)return Surface.None;
    if(cls=="WorkerW"||cls=="Progman")return desktop&&(!delegated||modern)?Surface.Desktop:Surface.None;
    return files&&IsFolderWindow(cls)?Surface.Folder:Surface.None;
  }
  static Site CurrentSite(uint pid,bool modern){
    if(pid==0||owner==IntPtr.Zero)return null;
    var root=ForegroundRoot();uint actual;
    if(root==IntPtr.Zero||GetWindowThreadProcessId(root,out actual)==0||actual!=pid)return null;
    var source=pid==shellProcess?Surface.Folder:pid==peerProcess?peerKind:Surface.None;
    var kind=Classify(source,Desk.Class(root),desktopEnabled,filesEnabled,appsEnabled,externalSkin,modern);
    return kind==Surface.None?null:new Site(pid,root,kind);
  }
  static bool InView(IntPtr window,IntPtr root){
    if(window==IntPtr.Zero||GetAncestor(window,2)!=root)return false;
    for(int i=0;i<22&&window!=IntPtr.Zero&&window!=root;i++,window=GetAncestor(window,1)){
      string cls=Desk.Class(window);
      if(cls=="SHELLDLL_DefView")return true;
      if(cls=="Edit"||cls=="SysHeader32"||cls=="ToolbarWindow32")return false;
    }
    return false;
  }
  // Descend the actual folder window; WindowFromPoint can hit the menu itself.
  static bool FolderPoint(IntPtr root,Point screen){
    var child=root;
    for(int i=0;i<20;i++){
      var p=screen;if(!ScreenToClient(child,ref p))break;
      IntPtr next=ChildWindowFromPointEx(child,p,7);
      if(next==IntPtr.Zero||next==child)break;
      child=next;
    }
    return InView(child,root);
  }
  static bool CheckOwner(Site site,IntPtr window,uint tid,Point click){
    var info=new Info{cb=Marshal.SizeOf(typeof(Info))};
    if(!GetGUIThreadInfo(tid,ref info))return site.IsDesktop;
    if((info.flags&8)!=0)return false; // title bar's system menu
    var host=info.owner;
    if(host!=IntPtr.Zero&&Desk.Class(host)=="#32768"){
      if(live.Exists(s=>s.Hwnd==host&&s.Target.Root==site.Root))return true;
      if(host!=window&&!site.IsDesktop)return false;
      host=IntPtr.Zero;
    }
    if(site.IsDesktop)return host==IntPtr.Zero||Desktop(host);
    if(host!=IntPtr.Zero&&GetAncestor(host,2)!=site.Root&&GetAncestor(host,3)!=site.Root)return false;
    if(site.Kind==Surface.Glint)return host!=IntPtr.Zero||GetAncestor(info.focus,2)==site.Root;
    if(site.Kind==Surface.App){
      // GUI_POPUPMENUMODE, not the menu bar. Reject system menus, dialogs
      // and any popup that has no verified link to this foreground window.
      if((info.flags&16)==0||host==IntPtr.Zero)return false;
      if(live.Exists(s=>s.Target.Root==site.Root&&s.Target.Process==site.Process))return true;
      Box area;
      return GetWindowRect(window,out area)&&NearClick(area,click.X,click.Y);
    }
    return InView(host,site.Root)||InView(info.focus,site.Root)||FolderPoint(site.Root,click)
      ||live.Exists(s=>s.Target.Root==site.Root&&s.Target.Process==site.Process);
  }
 }
}
