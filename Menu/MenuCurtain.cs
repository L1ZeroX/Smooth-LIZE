// Smooth LIZE menu (GPL-3.0-only)
using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Accessibility;

namespace LizeDesk {
 internal static partial class MenuGlass {
  // The menu may grow above or to the left of the pointer. Anchor to the
  // desktop item's image, including when the click was on the caption.
  [DllImport("oleacc.dll")]static extern int AccessibleObjectFromWindow(IntPtr hwnd,uint id,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IAccessible item);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
  [DllImport("user32.dll")]static extern bool EnumWindows(Visit visitor,IntPtr param);
  delegate bool Visit(IntPtr w,IntPtr p);
  static IntPtr desktopList;
  static Point Origin(Point pt,Box area,bool first){
    Point nearest=new Point(Math.Max(area.L,Math.Min(pt.X,area.R)),Math.Max(area.T,Math.Min(pt.Y,area.B)));
    if(!first||Math.Abs(nearest.X-pt.X)>80||Math.Abs(nearest.Y-pt.Y)>80)return nearest;
    IAccessible client=null;
    try{
      if(Desk.Class(desktopList)!="SysListView32"||!Desktop(desktopList)){
        var view=FindWindowEx(owner,IntPtr.Zero,"SHELLDLL_DefView",null);
        if(view==IntPtr.Zero)EnumWindows(delegate(IntPtr w,IntPtr v){
          if(Desk.Class(w)=="WorkerW")view=FindWindowEx(w,IntPtr.Zero,"SHELLDLL_DefView",null);
          return view==IntPtr.Zero;
        },IntPtr.Zero);
        if(view==IntPtr.Zero)return pt;
        desktopList=FindWindowEx(view,IntPtr.Zero,"SysListView32",null);
      }
      var iid=typeof(IAccessible).GUID;
      if(desktopList==IntPtr.Zero||AccessibleObjectFromWindow(desktopList,0xfffffffc,ref iid,out client)!=0)return pt;
      object item=client.accHitTest(pt.X,pt.Y);
      if(item is int&&(int)item>0){
        int x,y,width,height;client.accLocation(out x,out y,out width,out height,item);
        var r=new Rectangle(x,y,width,height);
        if(width>=20&&width<400&&height>=25&&height<400&&r.Contains(pt))
          return new Point(x+width/2,y+Math.Min(width/2,(int)Math.Round(height*.33)));
      }
    }catch{}finally{if(client!=null&&Marshal.IsComObject(client))Marshal.ReleaseComObject(client);}
    return pt;
  }

  // A pre-created click-through window covers Explorer's initial paint until
  // the spring has filled the native rectangle. Only the wallpaper file is
  // sampled. No screen grabs or app content in this layer.
  sealed class Curtain:NativeWindow,IDisposable {
    [DllImport("user32.dll")]static extern bool UpdateLayeredWindow(IntPtr w,IntPtr dest,ref Point p,ref Size size,IntPtr src,ref Point from,uint key,ref int blend,uint flags);
    [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
    static Bitmap image;
    static DateTime stamp;
    static string path;
    static int mode;
    static long next;
    internal static void Warm(){
      if(Desk.Now<next)return;
      next=Desk.Now+5000;
      const string desktop=@"HKEY_CURRENT_USER\Control Panel\Desktop";
      string file=Microsoft.Win32.Registry.GetValue(desktop,"WallPaper","") as string;
      Int32.TryParse(Convert.ToString(Microsoft.Win32.Registry.GetValue(desktop,"WallpaperStyle","10")),out mode);
      if(!File.Exists(file)){if(image!=null)image.Dispose();image=null;return;}
      var time=File.GetLastWriteTimeUtc(file);
      if(image!=null&&file==path&&stamp==time)return;
      using(var stream=File.OpenRead(file))
      using(var src=Image.FromStream(stream)){
        double k=Math.Min(1.0,2048.0/Math.Max(src.Width,src.Height));
        var bitmap=new Bitmap(Math.Max(1,(int)(src.Width*k)),Math.Max(1,(int)(src.Height*k)));
        using(var g=Graphics.FromImage(bitmap))g.DrawImage(src,0,0,bitmap.Width,bitmap.Height);
        if(image!=null)image.Dispose();
        image=bitmap;path=file;stamp=time;
      }
    }
    internal Curtain(){
      CreateHandle(new CreateParams{Caption="Smooth menu transition",Style=unchecked((int)0x80000000),ExStyle=0x080800a0});
    }
    protected override void WndProc(ref Message msg){
      if(msg.Msg==0x84||msg.Msg==0x21){msg.Result=new IntPtr(msg.Msg==0x84?-1:3);return;}
      base.WndProc(ref msg);
    }
    internal bool Reveal(Box b,bool useWallpaper){
      if(Handle==IntPtr.Zero||b.W<1||b.W>1300||b.H<1||b.H>5000)return false;
      var p=new Point(b.L,b.T);var from=new Point();var size=new Size(b.W,b.H);
      using(var bmp=new Bitmap(b.W,b.H)){
        using(var g=Graphics.FromImage(bmp)){
          g.Clear(Look.Active.Night?Color.FromArgb(33,31,37):Color.FromArgb(235,235,240));
          if(useWallpaper&&image!=null){
            var bounds=mode==22?SystemInformation.VirtualScreen:Screen.FromPoint(new Point(b.L+b.W/2,b.T+b.H/2)).Bounds;
            double sx=bounds.Width/(double)image.Width,sy=bounds.Height/(double)image.Height;
            if(mode!=2)sx=sy=mode==6?Math.Min(sx,sy):Math.Max(sx,sy);
            float x=(float)((b.L-bounds.X+(image.Width*sx-bounds.Width)*.5)/sx);
            float y=(float)((b.T-bounds.Y+(image.Height*sy-bounds.Height)*.5)/sy);
            g.DrawImage(image,new Rectangle(0,0,b.W,b.H),new RectangleF(x,y,(float)(b.W/sx),(float)(b.H/sy)),GraphicsUnit.Pixel);
          }
        }
        IntPtr dc=CreateCompatibleDC(IntPtr.Zero),h=IntPtr.Zero,old=IntPtr.Zero;
        try{
          h=bmp.GetHbitmap();old=SelectObject(dc,h);
          int blend=0xff0000;
          if(!UpdateLayeredWindow(Handle,IntPtr.Zero,ref p,ref size,dc,ref from,0,ref blend,2))return false;
          return SetWindowPos(Handle,new IntPtr(-1),p.X,p.Y,size.Width,size.Height,0x10|0x40|0x200);
        }finally{
          if(old!=IntPtr.Zero)SelectObject(dc,old);
          if(h!=IntPtr.Zero)DeleteObject(h);
          if(dc!=IntPtr.Zero)DeleteDC(dc);
        }
      }
    }
    public void Dispose(){if(Handle!=IntPtr.Zero){ShowWindow(Handle,0);DestroyHandle();}}
  }
 }
}
