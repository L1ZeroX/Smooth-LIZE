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
  [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr w);
  [DllImport("user32.dll")]static extern bool IsWindow(IntPtr w);
  internal static bool IsDesktop(IntPtr w){
   if(w==IntPtr.Zero||Class(w)!="SysListView32")return false;
   var p=GetParent(w);if(Class(p)!="SHELLDLL_DefView")return false;
   string parent=Class(GetParent(p));return parent=="Progman"||parent=="WorkerW";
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
    })){IsBackground=true,Priority=ThreadPriority.BelowNormal,Name="LIZE desktop icons"};
    t.SetApartmentState(ApartmentState.STA);t.Start();
  }

  static readonly DispatcherTimer hover=new DispatcherTimer();
  static void HoverMode(bool enabled) {
    if(!enabled||!Look.Active.Lift) {
      if(hover.IsEnabled){hover.Stop();DeskHover.Clear(true);}
      return;
    }
    if(!hover.IsEnabled){
      hover.Interval=TimeSpan.FromMilliseconds(70);
      hover.Start();
    }
  }
  static void CheckHover(object sender,EventArgs args){
    try{
      var fg=Class(GetForegroundWindow());
      hover.Interval=TimeSpan.FromMilliseconds(DeskHover.Poll(fg=="Progman"||fg=="WorkerW"));
    }catch(Exception e){Log(e.Message);DeskHover.Clear(true);hover.Interval=TimeSpan.FromMilliseconds(300);}
  }
 }
}
