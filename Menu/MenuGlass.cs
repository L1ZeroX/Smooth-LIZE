// Smooth LIZE menu (GPL-3.0-only)
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LizeDesk {
 // Explorer retains its menu, hit boxes, accelerator keys, elevation, submenus
 // and every shell extension. This layer has no commands, focus or mouse input.
 internal static partial class MenuGlass {
  [StructLayout(LayoutKind.Sequential)] internal struct Box{
    internal int L,T,R,B;
    internal int W{get{return R-L;}} internal int H{get{return B-T;}}
  }
  [StructLayout(LayoutKind.Sequential)] struct Info{
    public int cb,flags;
    public IntPtr active,focus,capture,owner,size,caret;
    public Box rect;
  }
  delegate void Handler(IntPtr hook,uint evt,IntPtr w,int obj,int child,uint tid,uint time);
  [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint from,uint to,IntPtr mod,Handler h,uint pid,uint tid,uint flags);
  [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr h);
  [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr w,out uint pid);
  [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr w,int flags);
  [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint tid,ref Info info);
  [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
  [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr w);
  [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr w,out Box rect);
  [DllImport("user32.dll")]static extern IntPtr SendMessageTimeoutW(IntPtr w,uint msg,IntPtr a,IntPtr b,uint flags,uint timeout,out IntPtr result);
  [DllImport("user32.dll")]static extern int GetMenuItemCount(IntPtr menu);
  [DllImport("user32.dll")]static extern bool GetMenuItemRect(IntPtr w,IntPtr menu,uint index,out Box rect);
  [DllImport("user32.dll")]static extern uint GetMenuState(IntPtr menu,uint i,uint flags);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetMenuString(IntPtr menu,uint i,StringBuilder buffer,int limit,uint flags);
  [DllImport("user32.dll")]static extern IntPtr GetSubMenu(IntPtr menu,int i);
  [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr w,IntPtr after,int x,int y,int width,int height,uint flags);
  [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr w,int cmd);
  [DllImport("user32.dll")]static extern IntPtr GetWindowLongPtrW(IntPtr w,int kind);
  [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetWindowLongPtrW(IntPtr w,int kind,IntPtr value);
  [DllImport("user32.dll")]static extern bool GetLayeredWindowAttributes(IntPtr w,out uint key,out byte opacity,out uint flags);
  [DllImport("user32.dll")]static extern bool SetLayeredWindowAttributes(IntPtr w,uint key,byte opacity,uint flags);
  static readonly Handler handler=OnEvent;
  static IntPtr owner,events,objects;
  static readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Input);
  static readonly List<Skin> live=new List<Skin>();
  // Keep the request alive while Explorer is changing focus, measuring its
  // items or releasing its modifier. Never extend the deadline on a duplicate.
  internal sealed class Retry {
    internal readonly uint Thread;
    internal readonly long Since;
    internal readonly System.Drawing.Point Click;
    internal long At;
    internal int Attempts;
    internal bool Refresh;
    internal Site Target;
    internal Retry(uint tid,long now,System.Drawing.Point click){Thread=tid;Since=now;Click=click;At=now;}
    internal bool Expired(long now){return now-Since>=480;}
    internal bool Bypass(long now,bool shift){return shift&&now-Since>=80;}
    internal bool Due(long now,bool visible,bool inScope,bool shift){
      if(Expired(now)||now<At||!visible||!inScope||shift)return false;
      At=now+(Attempts<2?15:Attempts<4?32:65);Attempts++;
      return true;
    }
  }
  static readonly Dictionary<IntPtr,Retry> pending=new Dictionary<IntPtr,Retry>();
  static readonly HashSet<IntPtr> building=new HashSet<IntPtr>();
  static bool Current(IntPtr w,Retry r){
    Retry active;
    return pending.TryGetValue(w,out active)&&active==r;
  }
  static Retry Queue(IntPtr w,uint tid){
    Retry r;
    if(!pending.TryGetValue(w,out r)||r.Thread!=tid||r.Expired(Desk.Now)){
      pending[w]=r=new Retry(tid,Desk.Now,System.Windows.Forms.Cursor.Position);
      timer.Start();
    }
    return r;
  }
  static Curtain spare;
  static bool fontsReady;
  internal static int OpenMs(bool first){return first?150:105;}
  static void Warm(){
    if(owner==IntPtr.Zero||spare!=null)return;
    try{
      spare=new Curtain();
      if(desktopEnabled&&!externalSkin)Curtain.Warm();
      Skin.Prime();
      if(fontsReady)return;
      var p=new Plate(new List<Row>{new Row{Y=4,H=24,Name="開く"}},260,56,1);
      if(desktopEnabled&&!externalSkin&&(Look.Active.Live||Look.Active.Wallpaper))p.Wallpaper(new Box{R=260,B=56});
      p.Root.Measure(new Size(260,56));p.Root.Arrange(new Rect(0,0,260,56));
      new RenderTargetBitmap(260,56,96,96,PixelFormats.Pbgra32).Render(p.Root);
      fontsReady=true;
    }catch{}
  }
  internal static bool Showing{get{return live.Count>0;}}
  static MenuGlass(){
    timer.Interval=TimeSpan.FromMilliseconds(16);
    timer.Tick+=delegate{try{Update();}catch(Exception e){Desk.Log("Menu timer "+e.GetType().Name);Close();}};
  }
  static bool Desktop(IntPtr h){
    var c=Desk.Class(GetAncestor(h,2));return c=="WorkerW"||c=="Progman";
  }
  static long retryWatch;
  static bool externalSkin,expandEnabled;
  internal static void Watch(IntPtr shell,bool external=false){
    if(SystemParameters.HighContrast)shell=IntPtr.Zero;
    bool desk=shell!=IntPtr.Zero&&Look.Active.Menu;
    bool files=shell!=IntPtr.Zero&&Look.Active.FileMenu;
    bool apps=shell!=IntPtr.Zero&&Look.Active.AppMenu;
    bool expand=(desk||files)&&Look.Active.Expand;
    if(!apps&&!files&&(!desk||external&&!expand))shell=IntPtr.Zero;
    if(owner==shell&&external==externalSkin&&expandEnabled==expand&&desktopEnabled==desk&&filesEnabled==files&&appsEnabled==apps&&
       (shell==IntPtr.Zero||events!=IntPtr.Zero&&objects!=IntPtr.Zero&&(!files&&!apps||foregroundEvents!=IntPtr.Zero)||Desk.Now<retryWatch)){
      if((files||apps)&&foregroundEvents==IntPtr.Zero)ObserveFileHost();
      return;
    }
    EndFiles();desktopEnabled=desk;filesEnabled=files;appsEnabled=apps;
    retryWatch=Desk.Now+3500;
    externalSkin=external;expandEnabled=expand;
    Direct.Stop();
    StopRecovery();
    ModernStop();
    Close();
    if(events!=IntPtr.Zero)UnhookWinEvent(events);
    if(objects!=IntPtr.Zero)UnhookWinEvent(objects);
    events=objects=IntPtr.Zero;owner=shell;
    if(shell==IntPtr.Zero){if(spare!=null){spare.Dispose();spare=null;}return;}
    uint pid;GetWindowThreadProcessId(shell,out pid);if(pid==0){owner=IntPtr.Zero;return;}
    StartFiles(pid);
    if(expand&&desk)Direct.Start(pid);
    events=SetWinEventHook(6,7,IntPtr.Zero,handler,pid,0,2);
    objects=SetWinEventHook(0x8002,0x8003,IntPtr.Zero,handler,pid,0,2);
    if(!externalSkin||filesEnabled||appsEnabled)timer.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(Warm));
    Desk.Log("Desktop menu "+(events!=IntPtr.Zero&&objects!=IntPtr.Zero?"ready":"unavailable"));
  }
  internal static void Close(){
    timer.Stop();pending.Clear();
    var old=live.ToArray();live.Clear();
    foreach(var s in old)s.Dispose();
    Skin.ReleaseSpare();
  }
  static void Drop(int n){
    var s=live[n];live.RemoveAt(n);s.Dispose();
    if(!Showing&&pending.Count==0)timer.Stop();
  }
  static void OnEvent(IntPtr hook,uint evt,IntPtr w,int obj,int child,uint tid,uint time){
    try{
      if(w==IntPtr.Zero||owner==IntPtr.Zero||evt>=0x8000&&((obj!=0&&obj!=-4)||child!=0))return;
      if(expandEnabled&&(peerKind==Surface.Folder||hook!=peerEvents&&hook!=peerObjects))ModernEvent(evt,w,tid,obj);
      if((externalSkin||!desktopEnabled)&&!filesEnabled&&!appsEnabled)return;
      int k=live.FindIndex(s=>s.Hwnd==w);
      // A POPUPEND may accompany a sibling handoff. The still visible
      // parent never belongs to that closing sibling's lifetime.
      if(evt==7||evt==0x8003){
        if(!IsWindowVisible(w)){pending.Remove(w);if(k>=0)Drop(k);}
        return;
      }
      if(Desk.Class(w)!="#32768")return;
      // Resolve the actual owning thread, not the WinEvent emitter.
      uint pid;tid=GetWindowThreadProcessId(w,out pid);
      if(tid==0||pid==0||(pid!=shellProcess&&pid!=peerProcess))return;
      if(externalSkin&&pid==shellProcess&&Desktop(Desk.GetForegroundWindow()))return;
      if(k>=0){
        // The same HWND can describe the next menu even before SHOW becomes visible.
        var old=live[k];
        if(IsWindowVisible(w)&&old.StillOwnsPopup())return;
        k=live.IndexOf(old);if(k<0)return;
        Drop(k);
      }
      var request=Queue(w,tid);
      if(request.Target==null)request.Target=CurrentSite(pid,false);
      if(IsWindowVisible(w))TryShow(w,request);
      else timer.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
        if(Current(w,request))TryShow(w,request);
      }));
    }catch(Exception e){Desk.Log("Menu event "+e.GetType().Name);}
  }
  static void TryShow(IntPtr w,Retry r){
    if(!Current(w,r)||owner==IntPtr.Zero||building.Contains(w)||live.Exists(s=>s.Hwnd==w))return;
    // A deliberate Shift+right click is still a native menu. Only wait for
    // the very short Shift transition associated with a normal shell handoff.
    uint pid;
    if(GetWindowThreadProcessId(w,out pid)!=r.Thread||pid==0||(pid!=shellProcess&&pid!=peerProcess)||Desk.Class(w)!="#32768"){
      pending.Remove(w);return;
    }
    if(r.Target==null)r.Target=CurrentSite(pid,false);
    Site site=r.Target;
    if(site==null||site.Process!=pid||!site.Active())return;
    // Shift is Glint's built-in shortcut to open the Windows shell menu.
    bool shifted=site.Kind!=Surface.Glint&&GetAsyncKeyState(16)<0;
    if(r.Bypass(Desk.Now,shifted)){pending.Remove(w);return;}
    if(!r.Due(Desk.Now,IsWindowVisible(w),true,shifted))return;
    if(!building.Add(w))return;
    Skin next=null;Curtain cover=null;
    try{
      if(!CheckOwner(site,w,r.Thread,r.Click))return;
      Box b;IntPtr menu;
      if(!GetWindowRect(w,out b))return;
      if(site.Kind!=Surface.App&&!r.Refresh&&r.Attempts==1&&Desk.Now-r.Since<75&&b.W>=118&&b.H>=18&&b.W<=1300&&b.H<=5000){
        cover=spare??new Curtain();spare=null;
        if(!cover.Reveal(b,site.IsDesktop)){cover.Dispose();cover=null;}
      }
      if(SendMessageTimeoutW(w,0x1e1,IntPtr.Zero,IntPtr.Zero,2,20,out menu)==IntPtr.Zero||menu==IntPtr.Zero)return;
      var rows=Read(w,menu,b);
      // Owner-drawn or still measuring submenus must never tear down the
      // other surfaces. Keep native content for that submenu alone.
      if(rows==null)return;
      // Never obscure a nonstandard third-party command surface, even temporarily.
      if(site.Kind==Surface.App){
        for(int i=0;i<rows.Count;i++){
          if(!StandardRow(menu,(uint)i)){pending.Remove(w);return;}
        }
        if(!r.Refresh&&r.Attempts==1&&Desk.Now-r.Since<75&&View.Motion){
          cover=spare??new Curtain();spare=null;
          if(!cover.Reveal(b,false)){cover.Dispose();cover=null;}
        }
      }
      if(site.IsDesktop)DeskHover.Clear();
      next=new Skin(w,menu,b,rows,site);
      if(!Current(w,r)||!IsWindowVisible(w)||!site.Active())return;
      next.Show(cover,r.Click,!Showing);cover=null;
      if(!Current(w,r)||!IsWindowVisible(w)||!site.Active())return;
      pending.Remove(w);
      live.Add(next);next=null;
      if(expandEnabled)CancelExpansion();
      timer.Start();
      string msg=site.Kind+" menu "+live[live.Count-1].Mode+" "+rows.Count+" rows, surfaces="+live.Count+
        " prepared="+(Desk.Now-r.Since)+"ms attempts="+r.Attempts;
      timer.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{Desk.Log(msg);}));
    }catch(Exception e){Desk.Log("Menu fallback "+e.GetType().Name);}
    finally{
      building.Remove(w);
      if(next!=null)next.Dispose();if(cover!=null)cover.Dispose();
      if(spare==null)timer.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(Warm));
    }
  }
  static void Update(){
    // Follow only the exact foreground window that owns this menu.
    // If the shell temporarily lost focus, keep a bounded request for recovery.
    var foreground=ForegroundRoot();
    for(int i=live.Count-1;i>=0;i--){
      if(i>=live.Count)continue;
      var s=live[i];
      try{if(foreground==s.Target.Root&&s.Target.Active()&&s.Sync())continue;}catch(Exception e){Desk.Log("Menu refresh "+e.GetType().Name);}
      if(i>=live.Count||live[i]!=s)continue;
      uint pid;uint tid=GetWindowThreadProcessId(s.Hwnd,out pid);
      if(tid!=0&&pid==s.Target.Process&&IsWindowVisible(s.Hwnd)&&Desk.Class(s.Hwnd)=="#32768"){
        var replacement=Queue(s.Hwnd,tid);replacement.Refresh=true;replacement.Target=s.Target;
      }
      Drop(i);
    }
    if(pending.Count>0)foreach(var entry in new List<KeyValuePair<IntPtr,Retry>>(pending)){
      var r=entry.Value;
      if(!Current(entry.Key,r))continue;
      if(r.Expired(Desk.Now)){
        pending.Remove(entry.Key);
        if(r.Attempts>0&&IsWindowVisible(entry.Key)&&r.Target!=null&&r.Target.Active())Desk.Log("Menu native fallback after "+r.Attempts+" attempts");
        continue;
      }
      if(Desk.Now>=r.At&&foreground!=IntPtr.Zero)TryShow(entry.Key,r);
    }
    if(!Showing&&pending.Count==0)timer.Stop();
  }
  internal class Row {
    internal int Y,H;internal string Name;internal bool Line,Sub,Off,Checked,Bold;
  }
  static List<Row> Read(IntPtr hwnd,IntPtr menu,Box b){
    int count=GetMenuItemCount(menu);
    if(count<1||count>90||b.W<118||b.W>1300||b.H<18)return null;
    var rows=new List<Row>();var text=new StringBuilder(1024);
    int bottom=0;
    for(int i=0;i<count;i++){
      Box r;uint f=GetMenuState(menu,(uint)i,0x400);
      if(f==uint.MaxValue||!GetMenuItemRect(hwnd,menu,(uint)i,out r)||r.W<b.W-36||r.H<=0||r.T<b.T+bottom||r.B>b.B+1)return null;
      bool line=(f&0x800)!=0&&(f&0x10)==0;
      text.Clear();
      if(!line&&(GetMenuString(menu,(uint)i,text,text.Capacity,0x400)<=0||r.H<15))return null;
      string label=text.ToString().Replace("&&","\x01").Replace("&","").Replace("\x01","&");
      rows.Add(new Row{Y=r.T-b.T,H=r.H,Name=label,Line=line,Off=(f&3)!=0,Checked=(f&8)!=0,
        Sub=GetSubMenu(menu,i)!=IntPtr.Zero,Bold=(f&0x1000)!=0&&(f&0x10)==0});
      bottom=r.B-b.T;
    }
    return rows;
  }
  static string Symbol(string name){
    if(name.Contains("ピン")||name.Contains("Pin "))return "\uE718";
    if(name.Contains("OneDrive"))return "\uE753";
    if(name.Contains("互換性"))return "\uE90F";
    if(name.Contains("場所を開く"))return "\uE838";
    if(name.Contains("ターミナル"))return "\uE756";
    if(name.Contains("ごみ箱"))return "\uE74D";
    if(name.Contains("メール"))return "\uE715";
    if(name.Contains("背景"))return "\uE91B";
    foreach(var pair in symbols)if(name.IndexOf(pair.Key,StringComparison.OrdinalIgnoreCase)>=0)return pair.Value;
    return "";
  }
  static readonly KeyValuePair<string,string>[] symbols=CreateSymbols();
  static KeyValuePair<string,string>[] CreateSymbols(){
    int symbolNumber=0;
    var list=new List<KeyValuePair<string,string>>();
    foreach(var s in new[]{"管理者|Shield|Defender|VPN","切り取り|Cut","パスのコピー|Copy as path","コピー|Copy","貼り付け|Paste","名前の変更|Rename","削除|Delete","共有|Share|Tailscale|送る","プロパティ|Properties","印刷|Print","ショートカット|Shortcut","編集|Edit|メモ帳","お気に入り|Favorite","Glint|フォルダー|Folder","開く|Open","7-Zip|圧縮|書庫|ZIP","バージョン|履歴|History","更新|Refresh","並べ替え|Sort","新規|New","設定|Settings","表示|View","検索|Search","ハッシュ|SHA","ファイルを分割|Split"}){
      var glyph=new[]{"\uEA18","\uE8C6","\uE71B","\uE8C8","\uE77F","\uE8AC","\uE74D","\uE72D","\uE946","\uE749","\uE8A7","\uE70F","\uE734","\uE8B7","\uE8A7","\uE7B8","\uE81C","\uE72C","\uE8CB","\uE710","\uE713","\uE890","\uE721","\uE928","\uE8A9"}[symbolNumber++];
      foreach(var key in s.Split('|'))list.Add(new KeyValuePair<string,string>(key,glyph));
    }
    return list.ToArray();
  }
  sealed class Skin:IDisposable {
    internal string Mode="solid";
    CardGlass glass;
    const long Layered=0x80000;
    bool addedLayer,changed;
    uint originalKey,originalFlags;
    byte originalAlpha;
    uint thread;
    // Preserve the native menu's capture and nonzero hit-test surface. The
    // temporary style belongs only to this popup, never to Explorer itself.
    bool DimPopup(){
      uint pid;thread=GetWindowThreadProcessId(Hwnd,out pid);
      if(thread==0||!IsWindowVisible(Hwnd)||Desk.Class(Hwnd)!="#32768")return false;
      long old=GetWindowLongPtrW(Hwnd,-20).ToInt64();
      if((old&Layered)!=0){
        if(!GetLayeredWindowAttributes(Hwnd,out originalKey,out originalAlpha,out originalFlags)||originalFlags!=2||originalAlpha!=255)return false;
      }else{
        if(old==0||SetWindowLongPtrW(Hwnd,-20,new IntPtr(old|Layered))==IntPtr.Zero)return false;
        addedLayer=true;
      }
      changed=true;
      if(SetLayeredWindowAttributes(Hwnd,0,4,2)&&Dimmed())return true;
      RestorePopup();return false;
    }
    bool Dimmed(){
      uint key,flags;byte alpha;
      return GetLayeredWindowAttributes(Hwnd,out key,out alpha,out flags)&&flags==2&&alpha==4;
    }
    void RestorePopup(){
      if(!changed)return;
      changed=false;uint pid;
      if(GetWindowThreadProcessId(Hwnd,out pid)!=thread||Desk.Class(Hwnd)!="#32768")return;
      if(addedLayer){
        long now=GetWindowLongPtrW(Hwnd,-20).ToInt64();
        if((now&Layered)!=0){
          SetLayeredWindowAttributes(Hwnd,0,255,2);
          SetWindowLongPtrW(Hwnd,-20,new IntPtr(now&~Layered));
        }
      }else if(Dimmed())SetLayeredWindowAttributes(Hwnd,originalKey,originalAlpha,originalFlags);
    }
    internal readonly IntPtr Hwnd;
    readonly IntPtr menu;
    readonly Box box;
    readonly Box outer;
    Curtain mask;
    long release;
    readonly List<Row> rows;
    readonly HwndSource src;
    readonly Plate plate;
    long validate;
    // Cache one invisible, click-through surface on the UI thread. No menu
    // contents, selection, shell handles or commands are carried to the next use.
    static HwndSource standby;
    static string standbyDisplay;
    static string Display(Box b){
      return System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(b.L+b.W/2,b.T+b.H/2)).DeviceName;
    }
    static HwndSource CreateSource(Box outer){
      var p=new HwndSourceParameters("LIZE Desktop menu style"){
        Width=outer.W,Height=outer.H,PositionX=outer.L,PositionY=outer.T,WindowStyle=unchecked((int)0x80000000),
        ExtendedWindowStyle=0x08000000|0x80|0x20,UsesPerPixelOpacity=true
      };
      var s=new HwndSource(p);
      try{
        s.CompositionTarget.BackgroundColor=Colors.Transparent;
        s.AddHook(Filter);return s;
      }catch{s.Dispose();throw;}
    }
    internal static void Prime(){
      if(standby!=null||Showing)return;
      var at=System.Windows.Forms.Cursor.Position;
      var b=new Box{L=at.X,T=at.Y,R=at.X+2,B=at.Y+2};
      standbyDisplay=Display(b);
      standby=CreateSource(b);
    }
    internal static void ReleaseSpare(){
      var s=standby;standby=null;standbyDisplay=null;
      if(s!=null&&!s.IsDisposed)s.Dispose();
    }
    static HwndSource Acquire(Box b){
      var s=standby;string monitor=standbyDisplay;
      standby=null;standbyDisplay=null;
      if(s!=null&&!s.IsDisposed){
        if(monitor==Display(b)&&SetWindowPos(s.Handle,IntPtr.Zero,b.L,b.T,b.W,b.H,0x10|0x4|0x200))return s;
        s.Dispose();
      }
      return CreateSource(b);
    }
    internal readonly Site Target;
    internal Skin(IntPtr w,IntPtr m,Box b,List<Row> items,Site target){
      Target=target;
      Hwnd=w;menu=m;box=b;rows=items;
      var item=items.Find(a=>!a.Line);
      int margin=Math.Max(12,Math.Min(32,(item==null?22:item.H)/2+2));
      outer=new Box{L=b.L-margin,T=b.T-margin,R=b.R+margin,B=b.B+margin};
      src=Acquire(outer);
      try{
        double f=src.CompositionTarget.TransformFromDevice.M11;
        plate=new Plate(rows,outer.W*f,outer.H*f,f,margin*f);
        src.RootVisual=plate.Root;
        plate.Root.Measure(new Size(outer.W*f,outer.H*f));plate.Root.Arrange(new Rect(0,0,outer.W*f,outer.H*f));
      }catch{src.Dispose();throw;}
    }
    static IntPtr Filter(IntPtr w,int msg,IntPtr a,IntPtr b,ref bool handled){
      if(msg==0x84||msg==0x21){handled=true;return new IntPtr(msg==0x84?-1:3);}
      return IntPtr.Zero;
    }
    internal bool StillOwnsPopup(){
      IntPtr current;
      Box area;
      if(!GetWindowRect(Hwnd,out area)||area.L!=box.L||area.T!=box.T||area.R!=box.R||area.B!=box.B)return false;
      if(SendMessageTimeoutW(Hwnd,0x1e1,IntPtr.Zero,IntPtr.Zero,2,12,out current)==IntPtr.Zero)return true;
      return current==menu;
    }
    internal void Show(Curtain cover,System.Drawing.Point point,bool first){
      mask=cover;
      // Read() has already captured the full row set on this dispatch.
      // Sync still checks visibility, geometry, item count and selection.
      validate=Desk.Now+40;
      if(!Sync())throw new InvalidOperationException();
      if(Target.IsDesktop&&(Look.Active.Live||Look.Active.Wallpaper)&&plate.Wallpaper(outer))Mode="wallpaper";
      bool animate=mask!=null&&View.Motion;
      if(animate){
        var at=Origin(point,box,first&&Target.IsDesktop);
        double f=src.CompositionTarget.TransformFromDevice.M11;
        plate.Open((at.X-outer.L)*f,(at.Y-outer.T)*f,first);
      }
      if(!SetWindowPos(src.Handle,new IntPtr(-1),outer.L,outer.T,outer.W,outer.H,0x10|0x40|0x200))throw new InvalidOperationException();
      release=Desk.Now+(animate?(long)((OpenMs(first))/Look.Active.Speed):45);
      if(animate)Mode+="+spring";
    }
    void Finish(){
      release=0;
      if(mask!=null){mask.Dispose();mask=null;}
      if(Target.Kind==Surface.App||!Look.Active.Live||!DimPopup())return;
      try{
        glass=new CardGlass();
        glass.PlaceBehind(src.Handle,outer.L,outer.T,outer.W,outer.H,(float)(25*src.CompositionTarget.TransformToDevice.M11));
        Mode=glass.Tinted?"live-saturated":"live";
        plate.Glass();
      }catch(Exception e){
        Desk.Log("Menu blur "+e.GetType().Name);RestorePopup();
        if(glass!=null){glass.Dispose();glass=null;}
      }
      string detail=Target.Kind+" menu surface "+Mode;
      timer.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{Desk.Log(detail);}));
    }
    internal bool Sync(){
      Box b;
      if(!IsWindowVisible(Hwnd)||!GetWindowRect(Hwnd,out b)||b.L!=box.L||b.T!=box.T||b.W!=box.W||b.H!=box.H||GetMenuItemCount(menu)!=rows.Count)return false;
      if(release!=0&&Desk.Now>=release)Finish();
      // Keep native labels and hit targets paired even for dynamic extensions.
      if(Desk.Now>=validate){
        validate=Desk.Now+145;
        if(!StillOwnsPopup())return false;
        if(changed&&!Dimmed()){
          // Explorer can reset popup opacity during submenu activation.
          // Preserve the styled parent at the same position.
          plate.Solid();
          Mode=Target.IsDesktop&&plate.Wallpaper(outer)?"wallpaper":"solid";
          RestorePopup();
          if(glass!=null){glass.Dispose();glass=null;}
        }
        var check=Read(Hwnd,menu,box);
        if(check==null||check.Count!=rows.Count)return false;
        for(int i=0;i<rows.Count;i++){
          var a=rows[i];var z=check[i];
          if(a.Name!=z.Name||a.Bold!=z.Bold||a.Line!=z.Line||a.H!=z.H||a.Y!=z.Y||a.Off!=z.Off||a.Checked!=z.Checked||a.Sub!=z.Sub)return false;
        }
      }
      int selected=-1;
      for(int i=0;i<rows.Count;i++){
        uint f=GetMenuState(menu,(uint)i,0x400);
        if(f==uint.MaxValue)return false;
        if((f&128)!=0&&!rows[i].Off){selected=i;break;}
      }
      plate.Select(selected,true);
      return true;
    }
    bool disposed;
    public void Dispose(){
      if(disposed)return;
      disposed=true;
      if(mask!=null){mask.Dispose();mask=null;}
      RestorePopup();
      if(glass!=null){glass.Dispose();glass=null;}
      if(src.IsDisposed)return;
      ShowWindow(src.Handle,0);
      if(standby==null&&owner!=IntPtr.Zero&&!timer.Dispatcher.HasShutdownStarted){
        try{
          src.RootVisual=null;
          standbyDisplay=Display(outer);
          standby=src;return;
        }catch{}
      }
      src.Dispose();
    }
  }
  sealed class Plate {
    readonly Border backing;
    readonly Brush solid;
    internal void Solid(){backing.Child=null;backing.Background=solid;}
    static BitmapImage wallpaper;
    static string wallpaperFile;
    static DateTime wallpaperStamp;
    static long wallpaperCheck;
    internal void Glass(){backing.Child=null;backing.Background=Brushes.Transparent;}
    // If Explorer owns an incompatible layered surface, use the wallpaper
    // under the exact monitor rectangle. Never sample an app or copy the screen.
    internal bool Wallpaper(Box box){
      try{
        if(Desk.Now>=wallpaperCheck){
          wallpaperCheck=Desk.Now+4000;
          string path=Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop","WallPaper",null) as string;
          if(!File.Exists(path)){wallpaper=null;return false;}
          var stamp=File.GetLastWriteTimeUtc(path);
          if(wallpaper==null||path!=wallpaperFile||stamp!=wallpaperStamp){
            using(var stream=File.OpenRead(path)){
              var img=new BitmapImage();img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;img.DecodePixelWidth=340;
              img.StreamSource=stream;img.EndInit();img.Freeze();
              wallpaper=img;wallpaperFile=path;wallpaperStamp=stamp;
            }
          }
        }
        if(wallpaper==null)return false;
        var bounds=System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(box.L+box.W/2,box.T+box.H/2)).Bounds;
        double k=Math.Max(bounds.Width/(double)wallpaper.PixelWidth,bounds.Height/(double)wallpaper.PixelHeight);
        double x=(box.L-bounds.Left+(k*wallpaper.PixelWidth-bounds.Width)*.5)/k;
        double y=(box.T-bounds.Top+(k*wallpaper.PixelHeight-bounds.Height)*.5)/k;
        double w=box.W/k,h=box.H/k;
        var brush=new ImageBrush(wallpaper){ViewboxUnits=BrushMappingMode.RelativeToBoundingBox,
          Viewbox=new Rect((x-4)/wallpaper.PixelWidth,(y-4)/wallpaper.PixelHeight,(w+8)/wallpaper.PixelWidth,(h+8)/wallpaper.PixelHeight),Stretch=Stretch.Fill};
        var frost=new Border{Background=brush,Margin=new Thickness(-21),Effect=new System.Windows.Media.Effects.BlurEffect{Radius=20}};
        backing.Child=frost;backing.Clip=new RectangleGeometry(new Rect(0,0,Root.Width,Root.Height),25,25);
        return true;
      }catch{return false;}
    }
    internal readonly Grid Root;
    readonly Canvas canvas;
    readonly Border glow;
    readonly List<Row> rows;
    readonly double scale;
    readonly double inset;
    readonly SpringValue[] lifts;
    readonly ScaleTransform zoom=new ScaleTransform();
    readonly FontFamily glyphs=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
    int selected=-1;
    internal void Open(double x,double y,bool first){
      zoom.CenterX=Math.Max(0,Math.Min(Root.Width,x));
      zoom.CenterY=Math.Max(0,Math.Min(Root.Height,y));
      double duration=OpenMs(first);
      var a=new System.Windows.Media.Animation.DoubleAnimation(first?.45:.78,1,
          TimeSpan.FromMilliseconds(duration/Look.Active.Speed)){
            EasingFunction=new Response(first?46:62,Look.Active.Calm?1:.82,duration)};
      zoom.BeginAnimation(ScaleTransform.ScaleXProperty,a);
      zoom.BeginAnimation(ScaleTransform.ScaleYProperty,a);
      Root.BeginAnimation(UIElement.OpacityProperty,View.Anim(.43,1,first?55:40));
    }
    internal Plate(List<Row> items,double width,double height,double f,double margin=10){
      rows=items;scale=f;inset=margin;
      lifts=new SpringValue[items.Count];
      var style=Look.Active;bool dark=style.Night;
      var bg=dark?View.Shade("#292731","#19191E",77):View.Shade("#FAF9FF","#E9EAF1",67);
      Root=new Grid{Width=width,Height=height,IsHitTestVisible=false,UseLayoutRounding=true};
      Root.RenderTransform=zoom;
      solid=bg;
      backing=new Border{CornerRadius=new CornerRadius(25),Background=bg};
      Root.Children.Add(backing);
      Root.Children.Add(new Border{Background=style.Frost(true),CornerRadius=new CornerRadius(25),BorderThickness=new Thickness(1),BorderBrush=style.Rim});
      Root.Children.Add(new Border{Margin=new Thickness(11,10,11,10),CornerRadius=new CornerRadius(16),
        Background=dark?View.Shade("#17FFFFFF","#0DFFFFFF",95):View.Shade("#82FFFFFF","#47FFFFFF",95)});
      canvas=new Canvas{ClipToBounds=true};Root.Children.Add(canvas);
      glow=new Border{CornerRadius=new CornerRadius(11),Width=width-34,Background=style.Well,Opacity=0};
      canvas.Children.Add(glow);Canvas.SetLeft(glow,17);
      for(int i=0;i<rows.Count;i++){
        var a=rows[i];double y=a.Y*f+inset,h=a.H*f;
        if(a.Line){
          var line=new Border{Background=style.Line,Width=width-50,Height=Math.Max(.6,f)};
          canvas.Children.Add(line);Canvas.SetLeft(line,25);Canvas.SetTop(line,Math.Round(y+h/2));
          continue;
        }
        var cells=a.Name.Split('\t');
        string mark=a.Checked?"\uE73E":Symbol(cells[0]);
        var row=new DockPanel{Width=width-50,Height=h,LastChildFill=true,Opacity=a.Off?.44:1};
        string key="";
        var cmd=cells[0];
        if(cmd.Length>=4&&cmd[cmd.Length-3]=='('&&cmd.EndsWith(")")&&cmd[cmd.Length-2]>='A'&&cmd[cmd.Length-2]<='Z'){
          key=cmd[cmd.Length-2].ToString();
          cmd=cmd.Substring(0,cmd.Length-3).TrimEnd();
        }
        if(a.Sub||cells.Length>1){
          var arrow=View.Text(a.Sub?"\uE76C":cells[1],a.Sub?9:11);
          arrow.Foreground=style.Dim;
          if(a.Sub){arrow.FontFamily=glyphs;arrow.Width=17;}
          DockPanel.SetDock(arrow,Dock.Right);row.Children.Add(arrow);
        }
        if(key!=""&&cells.Length==1){
          var hot=View.Text(key,11);hot.Foreground=style.Dim;hot.Opacity=.72;hot.Width=16;
          DockPanel.SetDock(hot,Dock.Right);row.Children.Add(hot);
        }
        var sym=View.Text(mark,Math.Min(16,h*.68));sym.FontFamily=glyphs;sym.Width=21;
        sym.Foreground=a.Checked?style.Accent:cmd.StartsWith("削除")?View.Ink(dark?"#FFA5AE":"#C02540"):style.Dim;
        if(mark==""&&!a.Checked){sym.Text="\uE8A5";sym.Opacity=.66;}
        DockPanel.SetDock(sym,Dock.Left);row.Children.Add(sym);
        var label=View.Text(cmd,Math.Min(14,h*.64));label.FontWeight=a.Bold?FontWeights.SemiBold:FontWeights.Normal;
        if(cmd.StartsWith("削除"))label.Foreground=View.Ink(dark?"#FFA5AE":"#C02540");
        label.TextAlignment=TextAlignment.Left;label.Margin=new Thickness(10,0,4,0);
        TextOptions.SetTextFormattingMode(label,TextFormattingMode.Display);
        row.Children.Add(label);
        canvas.Children.Add(row);Canvas.SetTop(row,y);Canvas.SetLeft(row,25);
        var rise=new TranslateTransform();row.RenderTransform=rise;
        var size=new ScaleTransform();var shift=new TranslateTransform();
        var group=new TransformGroup();group.Children.Add(size);group.Children.Add(shift);
        sym.RenderTransformOrigin=new Point(.5,.6);sym.RenderTransform=group;
        var color=sym.Foreground;
        lifts[i]=new SpringValue(delegate(double v){
          Canvas.SetZIndex(row,v>.2?2:1);
          rise.Y=0;rise.X=v*1.2;
          size.ScaleX=size.ScaleY=1+v*.225;
          shift.Y=-2.25*v;
          sym.Foreground=color;
        });
      }
    }
    internal void Select(int i,bool animate){
      if(selected==i)return;
      bool move=selected!=-1;int old=selected;selected=i;
      bool motion=animate&&View.Motion;
      if(old>=0&&lifts[old]!=null){if(motion)lifts[old].To(0,42,.88,145);else lifts[old].Reset(0);}
      if(i<0){glow.Opacity=0;return;}
      if(lifts[i]!=null){if(motion)lifts[i].To(1,39,.78,160);else lifts[i].Reset(1);}
      var item=rows[i];double y=item.Y*scale+inset;
      glow.Height=item.H*scale;
      double from=Canvas.GetTop(glow);
      glow.BeginAnimation(Canvas.TopProperty,null);
      Canvas.SetTop(glow,y);
      if(move&&motion&&Math.Abs(y-from)<item.H*scale*2.6)
        glow.BeginAnimation(Canvas.TopProperty,View.Anim(from,y,55));
      glow.Opacity=1;
    }
  }
  internal static void Test(){
    foreach(bool dark in new[]{true,false}){
      Look.Active=new Look{Night=dark,Live=true};
      var rows=new List<Row>();
      int y=6;
      foreach(var s in new[]{"開く(O)","Glint で開く","編集(E)","印刷(P)","管理者として実行(A)","メモ帳で編集","お気に入りに追加","7-Zip","Microsoft Defender でスキャンする...","","パスのコピー(A)","共有(S)","送る(N)","","切り取り(T)","コピー(C)","貼り付け(P)","ショートカットの作成(S)","削除(D)","名前の変更(M)","","プロパティ(R)"}){
        var a=new Row{Y=y,H=s==""?9:25,Name=s,Line=s=="",Sub=s=="7-Zip"||s=="送る(N)",Off=s.StartsWith("貼り付け"),Bold=y==6};
        rows.Add(a);y+=a.H;
      }
      y+=34;
      var view=new Plate(rows,332,y,1,14);view.Select(7,false);
      view.Wallpaper(new Box{L=88,T=115,R=420,B=115+y});
      view.Root.Measure(new Size(332,y));view.Root.Arrange(new Rect(0,0,332,y));view.Root.UpdateLayout();
      var pic=new RenderTargetBitmap(332,y,96,96,PixelFormats.Pbgra32);
      pic.Render(view.Root);
      var stream=new PngBitmapEncoder();stream.Frames.Add(BitmapFrame.Create(pic));
      using(var file=File.Create(Path.Combine(Desk.Bin,dark?"MenuDark.png":"MenuLight.png")))stream.Save(file);
    }
  }
 }
}
