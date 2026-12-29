using System;
using System.Text;
using System.Drawing;
using System.Runtime.InteropServices;
using Accessibility;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Point=System.Drawing.Point;
using Brush=System.Windows.Media.Brush;
using Color=System.Windows.Media.Color;
using Image=System.Windows.Controls.Image;

namespace LizeDesk {
 internal static class DeskHover {
  [DllImport("oleacc.dll")]static extern int AccessibleObjectFromWindow(IntPtr hwnd,uint id,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IAccessible item);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
  [DllImport("user32.dll")]static extern IntPtr GetShellWindow();
  [DllImport("user32.dll")]static extern bool EnumWindows(Visit visit,IntPtr l);
  delegate bool Visit(IntPtr h,IntPtr l);
  internal static IntPtr Find(){
    IntPtr shell=GetShellWindow();
    var view=FindWindowEx(shell,IntPtr.Zero,"SHELLDLL_DefView",null);
    if(view==IntPtr.Zero)EnumWindows(delegate(IntPtr h,IntPtr l){
      if(Desk.Class(h)=="WorkerW")view=FindWindowEx(h,IntPtr.Zero,"SHELLDLL_DefView",null);
      return view==IntPtr.Zero;
    },IntPtr.Zero);
    return view==IntPtr.Zero?IntPtr.Zero:FindWindowEx(view,IntPtr.Zero,"SysListView32",null);
  }
  internal static IAccessible Client(IntPtr hwnd){
    Guid iid=typeof(IAccessible).GUID;IAccessible item;
    Marshal.ThrowExceptionForHR(AccessibleObjectFromWindow(hwnd,0xfffffffc,ref iid,out item));return item;
  }
  internal static Rectangle Box(IAccessible a,int id){
    int x,y,w,h;a.accLocation(out x,out y,out w,out h,id);return new Rectangle(x,y,w,h);
  }

  [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point p);
  [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int ht,uint flags);
  [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int cmd);
  [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
  [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
  internal sealed class Item{
    public Rectangle Bounds;
    public int Side;
    public BitmapSource Art;
    public Pocket.Snapshot Folder;
    public int Id;
    public int Mid {get{return Bounds.Left+Bounds.Width/2;}}
    public int Top {get{return Bounds.Top+1;}}
  }
  // Read the desktop view through its accessibility and Shell interfaces.
  // Do not manipulate the list, the user's selection or individual icon positions.
  static object Items(){
    object shell=null,windows=null,browser=null,doc=null,folder=null;
    try{
      shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
      windows=((dynamic)shell).Windows();object loc=0,root=0;int hwnd=0;
      browser=((dynamic)windows).FindWindowSW(ref loc,ref root,8,ref hwnd,1);
      doc=((dynamic)browser).Document;folder=((dynamic)doc).Folder;
      return ((dynamic)folder).Items();
    }finally{foreach(var c in new[]{folder,doc,browser,windows,shell})Release(c);}
  }
  static void Release(object o){if(o!=null&&Marshal.IsComObject(o))Marshal.ReleaseComObject(o);}
  sealed class Saved{internal string Name;internal int Pixels;internal long Until;internal BitmapSource Art;internal Pocket.Snapshot Folder;internal Look Style;}
  static readonly Dictionary<int,Saved> cache=new Dictionary<int,Saved>();
  static int imageSize;
  static long readSize;
  static int Size(Rectangle bounds){
    if(Desk.Now>=readSize){
      imageSize=Convert.ToInt32(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\Shell\Bags\1\Desktop","IconSize",48));
      readSize=Desk.Now+2200;
    }
    return Math.Max(16,Math.Min(Math.Min(bounds.Height-12,bounds.Width-3),imageSize));
  }
  internal static Point IconCentre(IntPtr list,Point click){
    IAccessible a=null;
    try{
      a=Client(list);object hit=a.accHitTest(click.X,click.Y);
      if(hit is int&&(int)hit>0){
        var b=Box(a,(int)hit);
        if(b.Contains(click)&&b.Width>=18&&b.Height>=28)
          return new Point(b.Left+b.Width/2,b.Top+1+Size(b)/2);
      }
    }catch{}finally{Release(a);}
    return click;
  }
  internal static Item Read(IntPtr hwnd,Point pt){
    IAccessible a=null;object items=null,item=null;
    try{
      a=Client(hwnd);
      var hit=a.accHitTest(pt.X,pt.Y);if(!(hit is int))return null;
      var id=(int)hit;if(id<=0)return null;
      var r=Box(a,id);if(!r.Contains(pt)||r.Width<18||r.Height<28)return null;
      var name=a.get_accName(id);if(String.IsNullOrEmpty(name))return null;
      int side=Size(r),pixels=Math.Max(48,Math.Min(192,(int)(side*1.22)));
      Saved old;
      if(!cache.TryGetValue(id,out old)||old.Until<=Desk.Now||old.Name!=name||old.Pixels!=pixels||old.Style!=Look.Active){
        items=Items();item=((dynamic)items).Item(id-1);
        if(item==null||!String.Equals(name,(string)((dynamic)item).Name,StringComparison.OrdinalIgnoreCase))return null;
        var art=Tiles.ShellArt(item,pixels);if(art==null)return null;
        if(cache.Count>=32&&!cache.ContainsKey(id)){
          long time=long.MaxValue;int remove=0;
          foreach(var k in cache)if(k.Value.Until<time){remove=k.Key;time=k.Value.Until;}
          cache.Remove(remove);
        }
        Pocket.Snapshot folder=null;
        var look=Look.Active;
        if(look.Fan&&look.TilesOn&&look.Motion){
          try{
            string path=((dynamic)item).Path;
            if(Desk.Listed(path)&&Tiles.Safe(path)&&Tiles.Managed(path)){
              var contents=Tiles.Contents(path);
              folder=new Pocket.Snapshot(path,contents,look.Night);
              if(!Tiles.Current(path,contents))Desk.RefreshLater(path,contents);
            }
          }catch(Exception e){Desk.Log("Fan preview "+e.GetType().Name);}
        }
        old=cache[id]=new Saved{Name=name,Pixels=pixels,Until=Desk.Now+16000,Art=art,Style=look,Folder=folder};
      }
      return new Item{Side=side,Bounds=r,Id=id,Art=old.Art,Folder=old.Folder};
    }finally{Release(item);Release(items);Release(a);}
  }

  internal sealed class Layer:IDisposable{
    readonly HwndSource source;
    readonly Grid host=new Grid{IsHitTestVisible=false};
    readonly Border pad=new Border{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top};
    readonly Image picture=new Image{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,Stretch=Stretch.Uniform};
    readonly Pocket pocket=new Pocket{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top};
    readonly TranslateTransform offset=new TranslateTransform();
    readonly ScaleTransform scale=new ScaleTransform();
    readonly DispatcherTimer retire=new DispatcherTimer();
    readonly SpringValue lift;
    readonly System.Windows.Media.Effects.DropShadowEffect shade=new System.Windows.Media.Effects.DropShadowEffect{
      Direction=270,Color=Color.FromRgb(6,9,24),RenderingBias=System.Windows.Media.Effects.RenderingBias.Performance};
    int shownId;
    internal IntPtr Handle {get{return source.Handle;}}
    internal int Left,Top,Width,Height;
    internal Layer(){
      lift=new SpringValue(Paint);
      var p=new HwndSourceParameters("LIZE desktop lift"){
        Width=1,Height=1,WindowStyle=unchecked((int)0x80000000),
        ExtendedWindowStyle=0x08000000|0x80|0x20,UsesPerPixelOpacity=true
      };
      source=new HwndSource(p);source.CompositionTarget.BackgroundColor=Colors.Transparent;
      source.AddHook(Filter);
      var group=new TransformGroup();group.Children.Add(scale);group.Children.Add(offset);
      picture.RenderTransform=group;picture.RenderTransformOrigin=new System.Windows.Point(.5,.5);
      RenderOptions.SetBitmapScalingMode(picture,BitmapScalingMode.HighQuality);
      pocket.RenderTransform=group;pocket.RenderTransformOrigin=new System.Windows.Point(.5,.5);
      host.Children.Add(pad);host.Children.Add(picture);host.Children.Add(pocket);source.RootVisual=host;
      retire.Tick+=delegate{Hide();};
    }
    static IntPtr Filter(IntPtr w,int msg,IntPtr a,IntPtr b,ref bool handled){
      if(msg==0x84||msg==0x21){handled=true;return new IntPtr(msg==0x84?-1:3);}
      return IntPtr.Zero;
    }
    double dy,dx,skew,focus=1;
    internal void Follow(Item item,Point p){
      double k=View.Lens((p.X-item.Mid)/(item.Side*1.35),(p.Y-item.Top-item.Side*.5)/(item.Side*1.35));
      if(pocket.Model!=null){
        double angle=Math.Max(-1,Math.Min(1,(p.X-item.Mid)*2.0/item.Side));
        if(Math.Abs(angle-skew)>.04){skew=angle;pocket.Pose(lift.Value,skew);}
      }
      if(Math.Abs(focus-k)<.016)return;
      focus=k;
      scale.ScaleX=scale.ScaleY=1+.105*focus*Math.Max(0,Math.Min(1.17,lift.Value));
    }
    void Paint(double value){
      double up=Math.Max(0,Math.Min(1.17,value));
      offset.Y=dy*up;offset.X=dx*up;
      if(pocket.Model!=null)pocket.Pose(up,skew);
      scale.ScaleX=scale.ScaleY=1+.105*focus*up;
      shade.Opacity=(Look.Active.Night?.62:.38)*up;
    }
    internal void Layout(Item item){
      double f=source.CompositionTarget.TransformFromDevice.M11;
      var screen=System.Windows.Forms.Screen.FromPoint(new Point(item.Mid,item.Top)).Bounds;
      int s=item.Side,margin=item.Folder==null?Math.Max(10,s/3):s+4,edge=screen.Top;
      Width=s+margin*2;Height=Width;Left=item.Mid-Width/2;Top=item.Top-margin;
      host.Width=Width*f;host.Height=Height*f;
      dy=-Math.Max(0,Math.Min(s*.117,item.Top-edge-.055*s))*f;
      picture.Width=picture.Height=s*f;picture.Margin=new Thickness(0,margin*f,0,0);
      picture.Source=item.Art;dx=0;skew=0;
      pocket.Model=item.Folder;pocket.Visibility=item.Folder==null?Visibility.Collapsed:Visibility.Visible;
      picture.Visibility=item.Folder!=null?Visibility.Collapsed:Visibility.Visible;
      pad.Visibility=picture.Visibility;
      if(item.Folder!=null){
        // Shift away from the top and side edges instead of cropping the cards.
        dy=Math.Max(dy,(edge+s*.37-item.Top)*f);
        if(screen.Contains(item.Mid,item.Top))dx=(Math.Max(screen.Left+s*.87,Math.Min(screen.Right-s*.87,item.Mid))-item.Mid)*f;
        pocket.Width=pocket.Height=s*f;pocket.Margin=new Thickness(0,margin*f,0,0);pocket.Pose(0,0);
      }
      shade.BlurRadius=s*.25*f;shade.ShadowDepth=s*.115*f;picture.Effect=shade;
      pad.Width=(s+12)*f;pad.Height=(s+8)*f;pad.Margin=new Thickness(0,(margin-6)*f,0,0);
      pad.CornerRadius=new CornerRadius(Math.Min(16,s*.27)*f);pad.BorderThickness=new Thickness(f);
      pad.Background=Look.Active.LiftSurface();
      pad.BorderBrush=Look.Active.Rim;
    }
    internal void Raise(Item item){
      bool returning=retire.IsEnabled&&shownId==item.Id&&picture.Source==item.Art;
      retire.Stop();
      if(!returning){focus=1;lift.Reset(0);Layout(item);shownId=item.Id;}
      host.BeginAnimation(UIElement.OpacityProperty,View.Anim(returning?host.Opacity:.1,1,100));
      lift.To(1);
      SetWindowPos(Handle,IntPtr.Zero,Left,Top,Width,Height,0x10|0x40|0x200);
    }
    internal void Lower(){
      if(retire.IsEnabled)return;
      lift.To(0,24,1,220);
      var fade=View.Anim(host.Opacity,0,140);
      fade.EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseIn};
      host.BeginAnimation(UIElement.OpacityProperty,fade);
      retire.Interval=TimeSpan.FromMilliseconds(148/Look.Active.Speed);retire.Start();
    }
    internal void Hide(){
      retire.Stop();ShowWindow(Handle,0);picture.Source=null;pocket.Model=null;shownId=0;
      lift.Reset(0);host.BeginAnimation(UIElement.OpacityProperty,null);
    }
    public void Dispose(){retire.Stop();source.Dispose();}
  }
  static Layer layer;
  static Item active;
  static IntPtr desktop;
  static bool working,rest=true,asked;
  static Point last;
  static int generation;
  static long check,change,validUntil,nextRead;
  internal static bool Passing(Point start,Point end){
    return Math.Abs(end.X-start.X)>32||Math.Abs(end.Y-start.Y)>32;
  }
  static bool Free(){
    return GetAsyncKeyState(1)>=0&&GetAsyncKeyState(2)>=0&&GetAsyncKeyState(4)>=0&&
      GetAsyncKeyState(0x11)>=0&&GetAsyncKeyState(0x10)>=0&&GetAsyncKeyState(0x12)>=0;
  }
  static bool OnDesktop(IntPtr hwnd,Point pt){
    var w=WindowFromPoint(pt);
    return w==hwnd||(layer!=null&&w==layer.Handle);
  }
  internal static void Clear(bool dispose=false){
    if(active!=null||working)generation++;
    active=null;rest=true;asked=false;
    if(layer==null)return;
    if(dispose){layer.Dispose();layer=null;}
    else if(IsWindowVisible(layer.Handle))layer.Hide();
  }
  internal static int Poll(bool atDesktop){
    long t=Desk.Now;
    int slow=atDesktop?54:130;
    if(!Look.Active.Lift||!SystemParameters.ClientAreaAnimation||SystemParameters.HighContrast){
      if(!rest||layer!=null)Clear(true);return slow;
    }
    var p=System.Windows.Forms.Cursor.Position;
    bool moved=p!=last,passing=Passing(last,p);
    if(moved){last=p;change=t;asked=false;}
    if(!moved&&(rest||asked||working)){
      // Check the foreground and position at the old rate when a hover is
      // possible, but skip the window tree / modifier queries while still.
      if(t-change>=900&&t<check)return rest?(atDesktop?70:185):70;
      if(t<check)return rest?slow:(t-change<300?24:55);
    }
    check=t+(!moved&&t-change>=900?(rest?800:265):180);
    if(!Free()){Clear();return slow;}
    var h=WindowFromPoint(p);
    if(layer!=null&&h==layer.Handle)h=desktop;
    if(h==IntPtr.Zero||h!=desktop||t>validUntil){
      desktop=Desk.IsDesktop(h)?h:IntPtr.Zero;
      validUntil=t+1600;
    }
    if(desktop==IntPtr.Zero){if(!rest)Clear();return slow;}
    if(rest){rest=false;change=t;}
    if(active!=null){
      if(active.Bounds.Contains(p)&&t<validUntil){
        if(moved)layer.Follow(active,p);
        asked=true;return t-change<260?17:55;
      }
      active=null;layer.Lower();
    }
    if(working||asked)return t-change<250?24:55;
    // Defer a fast crossing, not every move. Before, every single mouse move
    // reset "change", so an icon never rose until the pointer came to rest.
    // Never queue two Explorer queries or ask on every display frame.
    if(passing||t<nextRead)return 18;
    nextRead=t+42;
    asked=working=true;
    int version=generation;
    var ui=Dispatcher.CurrentDispatcher;
    Desk.Background(delegate{
      Item found=null;
      try{found=Read(h,p);}catch(COMException){}catch(ArgumentException){}
      catch(Exception e){Desk.Log("Desktop icon "+e.GetType().Name);}
      if(ui.HasShutdownStarted)return;
      ui.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
        working=false;
        if(version!=generation||found==null||rest||!Look.Active.Lift||!Free())return;
        var pos=System.Windows.Forms.Cursor.Position;
        if(!found.Bounds.Contains(pos)||!OnDesktop(h,pos)||!OnDesktop(h,new Point(found.Mid,found.Top+found.Side/2)))return;
        if(layer==null)layer=new Layer();
        layer.Raise(found);layer.Follow(found,pos);active=found;
      }));
    });
    return 20;
  }
 }
}
