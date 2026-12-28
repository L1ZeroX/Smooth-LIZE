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
