// Smooth LIZE, GPL-3.0-only. Desktop right-click routing on Windows 11.
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using Microsoft.Win32;

namespace LizeDesk {
 internal static partial class MenuGlass {
  // The shell evaluates Shift when a right press ends. Leave the original
  // down alone so Explorer owns selection, multi-selection, capture and drag.
  internal sealed class Press {
   IntPtr surface;
   int x, y, dx, dy;
   internal bool Pending {get{return surface!=IntPtr.Zero;}}
   internal void Down(IntPtr view,int px,int py,int dragX,int dragY){
    surface=view; x=px;y=py;dx=Math.Max(2,dragX);dy=Math.Max(2,dragY);
   }
   internal void Cancel(){surface=IntPtr.Zero;}
   internal void Move(int px,int py){
    if(Math.Abs(px-x)>=dx||Math.Abs(py-y)>=dy)Cancel();
   }
   internal bool Release(IntPtr view,int px,int py,bool allowed){
    Move(px,py);
    bool direct=allowed&&Pending&&surface==view;
    Cancel();return direct;
   }
  }

  internal static class Direct {
   [StructLayout(LayoutKind.Sequential)] internal struct Pt { internal int X,Y; }
   [StructLayout(LayoutKind.Sequential)] struct Mouse {
    internal Pt pt;internal uint data,flags,time;internal UIntPtr extra;
   }
   // This distribution and its setup are x64 only. The union begins at
   // byte 8 in INPUT. MOUSEINPUT.dwFlags and KEYBDINPUT.dwFlags differ.
   [StructLayout(LayoutKind.Explicit,Size=40)] internal struct Input {
    [FieldOffset(0)] internal uint type;
    [FieldOffset(8)] internal ushort vk;
    [FieldOffset(10)] internal ushort scan;
    [FieldOffset(12)] internal uint keyFlags;
    [FieldOffset(20)] internal uint mouseFlags;
   }
   delegate IntPtr Filter(int code,IntPtr wp,IntPtr lp);
   [DllImport("user32.dll")] static extern IntPtr SetWindowsHookExW(int kind,Filter callback,IntPtr module,uint thread);
   [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
   [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr wp,IntPtr lp);
   [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Pt pt);
   [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr w);
   [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
   [DllImport("user32.dll")] static extern uint SendInput(uint count,Input[] events,int bytes);
   [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string file);
   static readonly Input up=new Input{type=1,vk=0xA0,scan=0x2A,keyFlags=2};
   static readonly Input[] releaseShift={up};
   internal static readonly Input[] sequence={
    new Input{type=1,vk=0xA0,scan=0x2A},
    new Input{type=0,mouseFlags=0x10}, // MOUSEEVENTF_RIGHTUP, no movement or second down
    up
   };
   internal static bool InWindow(IntPtr w,int x,int y){
    var hit=WindowFromPoint(new Pt{X=x,Y=y});
    return hit!=IntPtr.Zero&&(hit==w||GetAncestor(hit,2)==w);
   }
   static Agent active;
   static int epoch;
   internal static int Epoch {get{return Volatile.Read(ref epoch);}}
   internal static void CancelPending(){Interlocked.Increment(ref epoch);}
   static long releasedAt=-500;
   internal static bool RecentRelease {get{return Desk.Now-Interlocked.Read(ref releasedAt)<120;}}
   internal static bool SendRelease(Func<uint,Input[],int,uint> send){
    uint sent=send(3,sequence,40);
    if(sent==1||sent==2)send(1,releaseShift,40);
    return sent>=2;
   }
#if TEST
   // Bind only to this test process. It owns no Explorer views.
   internal static bool ProbeHook(){
    var agent=new Agent((uint)System.Diagnostics.Process.GetCurrentProcess().Id);
    agent.Start();
    bool ready=SpinWait.SpinUntil(()=>agent.ready,2500);
    agent.Stop();
    return ready&&SpinWait.SpinUntil(()=>agent.exited,2500);
   }
#endif
   internal static bool LegacyAlreadySelected() {
    try{
     using(var k=Registry.CurrentUser.OpenSubKey(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32"))
       return k!=null && String.Equals(k.GetValue("") as string,"",StringComparison.Ordinal);
    }catch{return false;}
   }
   internal static void Start(uint process) {
    if(process==0||IntPtr.Size!=8||LegacyAlreadySelected()||GetSystemMetrics(23)!=0)return;
    var a=new Agent(process);
    active=a;
    a.Start();
   }
   internal static void Stop(){
    CancelPending();
    var a=active;active=null;
    if(a!=null)a.Stop();
   }
   sealed class Agent {
    readonly uint pid;
    readonly Press press=new Press();
    readonly Filter filter;
    volatile Dispatcher loop;
    volatile bool stopped;
#if TEST
    internal volatile bool ready,exited;
#endif
    IntPtr hook;
    internal Agent(uint process){pid=process;filter=MouseEvent;}
    internal void Start(){
     new Thread(Run){IsBackground=true,Name="Smooth desktop menu"}.Start();
    }
    internal void Stop(){
     stopped=true;
     var d=loop;
     try{if(d!=null&&!d.HasShutdownStarted)d.BeginInvokeShutdown(DispatcherPriority.Send);}
     catch(InvalidOperationException){}
    }
    void Run(){
     try{
      loop=Dispatcher.CurrentDispatcher;
      if(stopped)return;
      hook=SetWindowsHookExW(14,filter,GetModuleHandle(null),0);
#if TEST
      ready=hook!=IntPtr.Zero;
#endif
      if(hook!=IntPtr.Zero&&!stopped)Dispatcher.Run();
     }catch(Exception){ /* The existing UI Automation branch is independent. */ }
     finally{
      if(hook!=IntPtr.Zero)UnhookWindowsHookEx(hook);
      loop=null;
#if TEST
      exited=true;
#endif
     }
    }
    static bool Modified(){
     return GetAsyncKeyState(16)<0||GetAsyncKeyState(17)<0||GetAsyncKeyState(18)<0||
        GetAsyncKeyState(91)<0||GetAsyncKeyState(92)<0||GetAsyncKeyState(1)<0||
        GetAsyncKeyState(4)<0||GetAsyncKeyState(27)<0;
    }
    IntPtr ViewAt(Pt p){
     IntPtr w=WindowFromPoint(p);
     uint process;
     if(w==IntPtr.Zero||GetWindowThreadProcessId(w,out process)==0||process!=pid)return IntPtr.Zero;
     if(Desk.Class(w)=="SysListView32")w=GetParent(w);
     if(Desk.Class(w)!="SHELLDLL_DefView"||!Desktop(w))return IntPtr.Zero;
     return w;
    }
    bool Ready(IntPtr view){
     IntPtr f=Desk.GetForegroundWindow();
     uint process;
     if(view==IntPtr.Zero||!Desktop(f)||GetWindowThreadProcessId(f,out process)==0||process!=pid)return false;
     uint tid=GetWindowThreadProcessId(view,out process);
     if(tid==0||process!=pid)return false;
     var info=new Info{cb=Marshal.SizeOf(typeof(Info))};
     if(!GetGUIThreadInfo(tid,ref info)||info.owner!=IntPtr.Zero||info.size!=IntPtr.Zero)return false;
     return info.capture==IntPtr.Zero||info.capture==view||GetParent(info.capture)==view;
    }
    bool Route(int msg,IntPtr data){
     // Ignore other input immediately. Keep only the start of a pending
     // desktop click. No click history, application titles or file names.
     if(msg==0x201||msg==0x204||msg==0x207||msg==0x20B)CancelPending();
     if(msg!=0x204 && !press.Pending)return false;
     if(msg!=0x204&&msg!=0x205&&msg!=0x200){press.Cancel();return false;}
     Mouse m=(Mouse)Marshal.PtrToStructure(data,typeof(Mouse));
     if((m.flags&3)!=0){press.Cancel();return false;}
     Pt p=m.pt;
     if(msg==0x200){press.Move(p.X,p.Y);return false;}
     if(Modified()){press.Cancel();return false;}
     var view=ViewAt(p);
     if(msg==0x204){
      press.Down(view,p.X,p.Y,GetSystemMetrics(68),GetSystemMetrics(69));
      return false;
     }
     if(!press.Release(view,p.X,p.Y,true)||stopped||Modified())return false;
     // Explorer can still be receiving focus. Never inject in that case,
     // but briefly watch for a verified shell popup near this release.
     RecoverAfterClick(pid,p.X,p.Y,Epoch);
     if(!Ready(view)||stopped||Modified())return false;
     // Allow the SHOW callback to queue a retry during our short Shift pulse.
     // Suppress the physical release only if its replacement reached the queue.
     Interlocked.Exchange(ref releasedAt,Desk.Now);
     if(SendRelease(SendInput))return true;
     Interlocked.Exchange(ref releasedAt,-500);
     return false;
    }
    IntPtr MouseEvent(int code,IntPtr w,IntPtr l){
     try {
      if(code==0&&!stopped&&Route(w.ToInt32(),l))return new IntPtr(1);
     }catch{press.Cancel();}
     return CallNextHookEx(IntPtr.Zero,code,w,l);
    }
   }
  }
 }
}
