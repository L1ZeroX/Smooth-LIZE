// Run explicitly using Menu/Build.ps1 -TestModern. No shell commands are run.
using System;
using System.Diagnostics;
using System.IO;
using Surface=LizeDesk.MenuGlass.Surface;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

namespace LizeDesk {
 internal static class ModernTests {
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr w,out MenuGlass.Box b);
  [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
  static void Check(bool value,string label){
   if(!value)throw new Exception(label);
   Console.WriteLine("OK: "+label);
  }
  // Record the actual handoff separately from UIA delivery. On some sessions
  // the WPF fixture receives even an immediate Invoke about two seconds later.
  static async Task AwaitInvocation(long release,Func<bool> delivered) {
    while(System.Threading.Interlocked.Read(ref MenuGlass.TestInvokeAt)==0 && Desk.Now-release<700)
      await Task.Delay(20);
    long sent=System.Threading.Interlocked.Read(ref MenuGlass.TestInvokeAt);
    Check(sent>0&&sent>=release&&sent-release<=700,"UIA request sent within 700ms");
    while(!delivered()&&Desk.Now-sent<3000)await Task.Delay(20);
    Console.WriteLine("UIA timing: sent {0} ms, delivery {1} ms",sent-release,Desk.Now-sent);
  }
  static long StartTiming(){
    System.Threading.Interlocked.Exchange(ref MenuGlass.TestInvokeAt,0);
    return Desk.Now;
  }
  [STAThread] static int Main() {
   SetProcessDPIAware();
   Check(MenuGlass.XamlPopup("Microsoft.UI.Content.PopupWindowSiteBridge")&&MenuGlass.XamlPopup("Xaml_WindowedPopupClass")&&!MenuGlass.XamlPopup("#32768")&&!MenuGlass.XamlPopup("CabinetWClass"),"popup class filter");
   Check(MenuGlass.Classify(Surface.Folder,"CabinetWClass",false,true,false,true,false)==Surface.Folder&&
     MenuGlass.Classify(Surface.Folder,"ExploreWClass",true,true,false,true,true)==Surface.Folder,"Explorer owned even with desktop delegation");
   Check(MenuGlass.Classify(Surface.Folder,"WorkerW",true,true,false,true,false)==Surface.None&&
     MenuGlass.Classify(Surface.Folder,"WorkerW",true,true,false,true,true)==Surface.Desktop,"desktop painter and modern bridge stay separate");
   Check(MenuGlass.Classify(Surface.Folder,"Progman",true,false,false,false,false)==Surface.Desktop&&
     MenuGlass.Classify(Surface.Folder,"CabinetWClass",true,false,false,false,false)==Surface.None,"files disabled independently");
   Check(MenuGlass.Classify(Surface.Folder,"Shell_TrayWnd",true,true,true,false,false)==Surface.None&&
     MenuGlass.Classify(Surface.Folder,"#32770",true,true,true,false,false)==Surface.None,"taskbar and dialogs excluded");
   Check(MenuGlass.Classify(Surface.Glint,"GPUI",false,true,false,true,false)==Surface.Glint&&
     MenuGlass.Classify(Surface.Glint,"GPUI",false,true,true,true,true)==Surface.None,"Glint native only");
   Check(MenuGlass.Classify(Surface.App,"TestApp",false,true,false,true,false)==Surface.None&&
     MenuGlass.Classify(Surface.App,"TestApp",false,false,true,true,false)==Surface.App&&
     MenuGlass.Classify(Surface.App,"TestApp",true,true,true,true,true)==Surface.None,"standard app menus opt in and never expand via UIA");
   Check(MenuGlass.FileHost(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"))==Surface.Folder&&
     MenuGlass.FileHost(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Glint","Glint.exe"))==Surface.Glint&&
     MenuGlass.FileHost(Path.Combine(Path.GetTempPath(),"explorer.exe"))==Surface.None,"only known file manager paths");
   Check(MenuGlass.IsMore("その他のオプションを確認")&&MenuGlass.IsMore("その他のオプションを表示(&M)")&&MenuGlass.IsMore("Show more options\tShift+F10")&&!MenuGlass.IsMore("Show more options.exe")&&!MenuGlass.IsMore("削除"),"label filter");
   var click=new MenuGlass.Press();
   var a=new IntPtr(100);var b=new IntPtr(101);
   click.Down(a,51,91,4,4);
   Check(click.Release(a,52,91,true)&&!click.Release(a,52,91,true),"desktop click routed once");
   click.Down(a,10,10,4,4);click.Move(16,10);click.Move(10,10);
   Check(!click.Release(a,10,10,true),"right drag cannot become a click");
   click.Down(a,-1800,19,4,4);Check(click.Release(a,-1800,19,true),"negative monitor origin");
   click.Down(a,11,12,4,4);Check(!click.Release(b,11,12,true),"another target ignored");
   click.Down(a,11,12,4,4);Check(!click.Release(a,11,12,false),"unrelated foreground ignored");
   click.Down(IntPtr.Zero,11,12,4,4);Check(!click.Release(IntPtr.Zero,11,12,true),"off desktop ignored");
   var rect=new MenuGlass.Box{L=-1600,T=55,R=-1310,B=469};
   Check(MenuGlass.NearClick(rect,-1612,48)&&MenuGlass.NearClick(rect,-1300,470),"popup on either side of a click");
   Check(!MenuGlass.NearClick(rect,-500,420)&&!MenuGlass.NearClick(rect,200,420),"distant popup rejected");
   Check(!MenuGlass.NearClick(new MenuGlass.Box{L=4,T=20,R=5,B=22},4,20),"unmeasured popup rejected");
   Check(MenuGlass.Busy(a,1,a,1,true,false)&&MenuGlass.Busy(a,1,a,1,false,true),"single request per open popup");
   Check(!MenuGlass.Busy(a,1,a,2,true,false)&&!MenuGlass.Busy(a,1,a,1,false,false)&&!MenuGlass.Busy(a,1,b,1,true,true),"new click, incomplete popup or new handle can retry");
   int elapsed=0,attempts=0;
   Func<long> clock=()=>elapsed;
   Action<int> advance=ms=>{elapsed+=ms;};
   foreach(int readyAt in new[]{0,12,24,45}){
    elapsed=0;attempts=0;
    bool ready=MenuGlass.RetryPopup(()=>true,()=>{attempts++;return elapsed>=readyAt;},advance,clock);
    Check(ready&&elapsed==readyAt,"fast popup ready at "+readyAt+"ms");
   }
   elapsed=0;attempts=0;
   bool late=MenuGlass.RetryPopup(()=>true,()=>{attempts++;return elapsed>=550;},advance,clock);
   Check(late&&elapsed==560&&attempts==8,"delayed presentation and early exit");
   elapsed=0;attempts=0;
   Check(MenuGlass.RetryPopup(()=>true,()=>{attempts++;return elapsed>=875;},advance,clock)&&elapsed==900&&attempts==9,"late accessibility tree still accepted");
   elapsed=0;attempts=0;
   Check(MenuGlass.RetryPopup(()=>true,()=>{if(++attempts==1){elapsed+=80;return false;}return true;},advance,clock)&&elapsed==85&&attempts==2,"slow provider skips missed ticks without a catch-up burst");
   int session=MenuGlass.Direct.Epoch;
   elapsed=0;attempts=0;
   Check(!MenuGlass.RetryPopup(()=>session==MenuGlass.Direct.Epoch,()=>{attempts++;return false;},ms=>MenuGlass.Direct.CancelPending(),clock)&&attempts==1,"new click cancels a waiting request");
   Check(!MenuGlass.RetryPopup(()=>session==MenuGlass.Direct.Epoch,()=>{attempts++;return true;},advance,clock)&&attempts==1,"already cancelled request never probes");
   session=MenuGlass.Direct.Epoch;elapsed=0;attempts=0;
   Check(!MenuGlass.RetryPopup(()=>session==MenuGlass.Direct.Epoch,()=>{attempts++;return elapsed>=900;},ms=>{elapsed+=ms;if(elapsed>=900)MenuGlass.Direct.CancelPending();},clock)&&elapsed==900&&attempts==8,"late cancellation beats the final ready item");
   elapsed=0;attempts=0;
   Check(!MenuGlass.RetryPopup(()=>true,()=>{attempts++;return false;},advance,clock)&&attempts==9&&elapsed==900,"bounded retries");
   Check(MenuGlass.TestPressure(),"newest popup wins when 100 requests arrive while busy");
   var classic=new MenuGlass.Retry(8,100,new System.Drawing.Point(30,60));
   Check(!classic.Due(100,false,true,false)&&!classic.Due(114,true,false,false)&&
     !classic.Due(127,true,true,true)&&classic.Due(143,true,true,false)&&classic.Attempts==1,
     "classic waits through invisible, focus loss and a short modifier before first paint");
   Check(!classic.Due(145,true,true,false)&&classic.Due(159,true,true,false)&&
     !classic.Due(580,true,true,false)&&classic.Expired(580),"classic coalesces SHOW events and expires");
   Check(!classic.Bypass(103,true)&&classic.Bypass(180,true)&&!classic.Bypass(182,false),
     "classic preserves deliberate Shift bypass");
   int cycles=0;
   for(int id=0;id<100;id++){
     var openRequest=new MenuGlass.Retry(8,id*7,new System.Drawing.Point(id,0));
     if(openRequest.Due(id*7,true,true,false)&&!openRequest.Due(id*7,true,true,false)&&openRequest.Click.X==id)cycles++;
   }
   Check(cycles==100,"one initial paint per request even on repeated SHOW");
   Check(MenuGlass.OpenMs(true)==150&&MenuGlass.OpenMs(false)==105,"menu and submenu durations");
   var events=MenuGlass.Direct.sequence;
   Check(Marshal.SizeOf(typeof(MenuGlass.Direct.Input))==40&&events.Length==3&&
     events[0].type==1&&events[0].vk==0xA0&&events[0].keyFlags==0&&
     events[1].type==0&&events[1].mouseFlags==0x10&&
     events[2].type==1&&events[2].vk==0xA0&&events[2].keyFlags==2,"right release only with paired Shift");
   for(uint sent=0;sent<=3;sent++){
    int calls=0;
    bool replaced=MenuGlass.Direct.SendRelease((count,batch,width)=>{
     calls++;
     if(width!=40||count!=batch.Length)throw new Exception("INPUT count");
     if(calls==1&&count==3)return sent;
     if(calls==2&&count==1&&batch[0].vk==0xA0&&batch[0].keyFlags==2)return 1u;
     throw new Exception("unexpected release");
    });
    Check(replaced==(sent>=2)&&calls==((sent==1||sent==2)?2:1),"release fallback, queued "+sent);
   }
   Check(MenuGlass.Direct.ProbeHook(),"desktop mouse hook starts and stops without sending input");
   int invoked=0,noise=0;
   var app=new Application();
   var win=new Window { WindowStyle=WindowStyle.None,Width=320,Height=320,Left=40,Top=40,ShowActivated=false,
    AllowsTransparency=true,Opacity=.01,IsHitTestVisible=false,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize };
   var panel=new StackPanel {VerticalAlignment=VerticalAlignment.Bottom};
   var wrong=new Button{Content="Open",Height=36};wrong.Click+=delegate{noise++;};
   var more=new Button{Content="More",Height=40};more.Click+=delegate{invoked++;};
   panel.Children.Add(wrong);panel.Children.Add(more);
   win.Content=panel;
   win.ContentRendered+=async delegate {
    try {
     var hwnd=new WindowInteropHelper(win).Handle;
     uint pid=(uint)Process.GetCurrentProcess().Id;
     MenuGlass.Box box;GetWindowRect(hwnd,out box);
     AutomationProperties.SetName(more,"その他のオプションを確認");
     Func<uint,bool,Task<bool>> expand=(id,valid)=>Task.Run(()=>MenuGlass.ExpandPopup(hwnd,id,box,()=>valid));
     Check(!await expand(pid+1,true),"foreign process rejected");
     Check(!await expand(pid,false),"cancelled popup ignored");
     more.IsEnabled=false;
     Check(!await expand(pid,true),"disabled row ignored");
     more.IsEnabled=true;
     AutomationProperties.SetName(more,"Show more options.exe");
     Check(!await expand(pid,true),"similar command ignored");
     AutomationProperties.SetName(more,"その他のオプションを確認");
     Check(await expand(pid,true),"Japanese expansion");
     await Task.Delay(60);
     AutomationProperties.SetName(more,"Show more options");
     Check(await expand(pid,true),"English expansion");
     await Task.Delay(60);
     AutomationProperties.SetName(wrong,"Show more options");
     Check(!await expand(pid,true),"ambiguous menu ignored");
     Check(noise==0&&invoked==2,"exactly two UIA invocations");
     AutomationProperties.SetName(wrong,"Open");
     more.IsEnabled=false;
     var latePopup=Task.Run(()=>MenuGlass.RetryPopup(()=>true,
      ()=>MenuGlass.ExpandPopup(hwnd,pid,box,()=>true),System.Threading.Thread.Sleep));
     await Task.Delay(375);
     more.IsEnabled=true;
     Check(await latePopup,"late accessible item after 375ms");
     await Task.Delay(60);
     Check(noise==0&&invoked==3,"late command expanded exactly once");
     // Omit the SHOW event completely. Exercise the dispatcher, real
     // window enumeration, UI Automation and same-handle reopen path.
     long release=StartTiming();
     MenuGlass.TestRelease(hwnd,box);
     await AwaitInvocation(release,()=>invoked!=3);
     Check(invoked==4&&noise==0,"missed show notification recovered");
     release=StartTiming();
     MenuGlass.TestRelease(hwnd,box);
     MenuGlass.TestRelease(hwnd,box);
     await AwaitInvocation(release,()=>invoked!=4);
     Check(invoked==5&&noise==0,"reused popup and rapid new click");
     await Task.Delay(950);
     Check(invoked==5&&noise==0,"no duplicate expansion on later probes");
     MenuGlass.TestRelease(hwnd,box);
     MenuGlass.Direct.CancelPending();
     await Task.Delay(150);
     Check(invoked==5&&noise==0,"cancelled click did not expand");
     var oldArea=box;oldArea.L+=5;oldArea.R+=5;
     Check(!await Task.Run(()=>MenuGlass.ExpandPopup(hwnd,pid,oldArea,()=>true)),"moving popup cannot invoke a stale command");
     more.IsEnabled=false;
     for(int clickNo=0;clickNo<50;clickNo++) {
       MenuGlass.TestRelease(hwnd,box);
       MenuGlass.TestShowEvent(hwnd);
       if(clickNo%3==0)await Task.Delay(8);
     }
     release=StartTiming();
     MenuGlass.TestRelease(hwnd,box);
     more.IsEnabled=true;
     MenuGlass.TestShowEvent(hwnd);
     await AwaitInvocation(release,()=>invoked!=5);
     Check(invoked==6&&noise==0,"50 rapid reopen events followed by one valid final request");
     await Task.Delay(1050);
     Check(invoked==6&&noise==0,"no delayed second request after rapid reopen");
     app.Shutdown(0);
    }catch(Exception ex){Console.Error.WriteLine(ex.ToString());app.Shutdown(1);}
   };
   return app.Run(win);
  }
 }
}
