// Run explicitly using Menu/Build.ps1 -TestModern. No shell commands are run.
using System;
using System.Diagnostics;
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
  [STAThread] static int Main() {
   SetProcessDPIAware();
   Check(MenuGlass.XamlPopup("Microsoft.UI.Content.PopupWindowSiteBridge")&&MenuGlass.XamlPopup("Xaml_WindowedPopupClass")&&!MenuGlass.XamlPopup("#32768")&&!MenuGlass.XamlPopup("CabinetWClass"),"popup class filter");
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
     app.Shutdown(0);
    }catch(Exception ex){Console.Error.WriteLine(ex.ToString());app.Shutdown(1);}
   };
   return app.Run(win);
  }
 }
}
