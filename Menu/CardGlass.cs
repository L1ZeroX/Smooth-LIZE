// Smooth LIZE menu (GPL-3.0-only)
using System;
using System.Runtime.InteropServices;
using System.Numerics;
using System.Windows.Forms;
using Windows.UI.Composition;
using Windows.Graphics.Effects;
using Windows.UI.Composition.Desktop;

namespace LizeDesk {
 // The built-in D2D saturation node runs over the host backdrop on the
 // compositor. This avoids reading the screen or redrawing icons to colour it.
 [ComVisible(true),Guid("2FC57384-A068-44D7-A331-30982FCF7177"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 public interface IBackdropProperties {
   void GetEffectId(out Guid id);
   void GetNamedPropertyMapping(IntPtr name,out uint index,out uint mapping);
   void GetPropertyCount(out uint count);
   void GetProperty(uint i,out IntPtr value);
   void GetSource(uint i,out IntPtr source);
   void GetSourceCount(out uint count);
 }
 [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
 public sealed class GlassColor : IGraphicsEffect,IGraphicsEffectSource,IBackdropProperties {
   // Use the SDK interface directly so .NET doesn't unbox the effect property.
   [ComImport,Guid("629bdbc8-d932-4ff4-96b9-8d96c5c1e858"),InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
   interface IPropertyValueStatics {
     void CreateEmpty(out IntPtr p);
     void CreateUInt8(byte n,out IntPtr p);
     void CreateInt16(short n,out IntPtr p);
     void CreateUInt16(ushort n,out IntPtr p);
     void CreateInt32(int n,out IntPtr p);
     void CreateUInt32(uint n,out IntPtr p);
     void CreateInt64(long n,out IntPtr p);
     void CreateUInt64(ulong n,out IntPtr p);
     void CreateSingle(float n,out IntPtr p);
   }
   readonly CompositionEffectSourceParameter input=new CompositionEffectSourceParameter("behind");
   readonly float strength;
   public GlassColor(bool dark){strength=dark?1.55f:1.35f;Name="";}
   public string Name {get;set;}
   public void GetEffectId(out Guid id){id=new Guid("5cb2d9cf-327d-459f-a0ce-40c0b2086bf7");}
   public void GetNamedPropertyMapping(IntPtr name,out uint index,out uint mapping){throw new ArgumentException();}
   public void GetPropertyCount(out uint count){count=1;}
   public void GetProperty(uint i,out IntPtr value){
     if(i!=0)throw new ArgumentException();
     var api=(IPropertyValueStatics)System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeMarshal.GetActivationFactory(typeof(Windows.Foundation.PropertyValue));
     IntPtr box;
     api.CreateSingle(strength,out box);
     var guid=new Guid("4bd682dd-7554-40e9-9a9b-82654ede7e62");
     try{Marshal.ThrowExceptionForHR(Marshal.QueryInterface(box,ref guid,out value));}
     finally{Marshal.Release(box);}
   }
   public void GetSource(uint i,out IntPtr source){
     if(i!=0)throw new ArgumentException();
     source=Marshal.GetComInterfaceForObject(input,typeof(IGraphicsEffectSource));
   }
   public void GetSourceCount(out uint count){count=1;}
 }
 // A small, non-interactive composition target behind the WPF card.
 // The shell uses the same HostBackdrop brush. No screen snapshots are taken.
 internal sealed class CardGlass:NativeWindow,IDisposable {
   [StructLayout(LayoutKind.Sequential)] struct Options{public int size,thread,apt;}
   [DllImport("CoreMessaging.dll")] static extern int CreateDispatcherQueueController(Options options,out IntPtr queue);
   [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int bytes);
   [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int ht,uint flags);
   [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint color,byte alpha,uint flags);
   [ComImport,Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
   interface ICompositorDesktopInterop{
     [PreserveSig] int CreateDesktopWindowTarget(IntPtr hwnd,int top,out IntPtr target);
     [PreserveSig] int EnsureOnThread(int threadId);
   }
   static IntPtr queue;
   static Compositor compositor;
   DesktopWindowTarget target;
   SpriteVisual surface;
   CompositionRoundedRectangleGeometry shape;
   CompositionGeometricClip clip;
   CompositionBackdropBrush brush;
   CompositionEffectBrush tint;
   static readonly CompositionEffectFactory[] tones=new CompositionEffectFactory[2];
   static bool unavailable;
   internal bool Tinted {get{return tint!=null;}}
   static CompositionEffectBrush Colorize(CompositionBackdropBrush source){
     if(unavailable)return null;
     try{
       int n=Look.Active.Night?1:0;
       if(tones[n]==null)tones[n]=compositor.CreateEffectFactory(new GlassColor(n==1));
       var result=tones[n].CreateBrush();
       result.SetSourceParameter("behind",source);
       return result;
     }catch(Exception e){
       unavailable=true;Desk.Log("Using plain backdrop "+e.GetType().Name+" "+e.Message);
       return null;
     }
   }
   static void Init(){
     if(compositor!=null)return;
     if(queue==IntPtr.Zero&&Windows.System.DispatcherQueue.GetForCurrentThread()==null){
       Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(new Options{size=12,thread=2,apt=2},out queue));
     }
     compositor=new Compositor();
   }
   internal CardGlass(){
     Init();
     try{
       var cp=new CreateParams{
         Caption="LIZE folder glass",Style=unchecked((int)0x80000000),
         ExStyle=0x00200000|0x00000080|0x08000000|0x00000020|0x00080000,
         X=0,Y=0,Width=1,Height=1
       };
       CreateHandle(cp);
       SetLayeredWindowAttributes(Handle,0,255,2);
       int on=1;
       Marshal.ThrowExceptionForHR(DwmSetWindowAttribute(Handle,17,ref on,4));
       IntPtr obj;
       Marshal.ThrowExceptionForHR(((ICompositorDesktopInterop)(object)compositor).CreateDesktopWindowTarget(Handle,0,out obj));
       try{target=(DesktopWindowTarget)Marshal.GetObjectForIUnknown(obj);}finally{Marshal.Release(obj);}
       shape=compositor.CreateRoundedRectangleGeometry();
       clip=compositor.CreateGeometricClip(shape);
       brush=compositor.CreateHostBackdropBrush();
       tint=Colorize(brush);
       surface=compositor.CreateSpriteVisual();surface.Brush=(CompositionBrush)tint??brush;surface.Clip=clip;
       target.Root=surface;
     }catch{Dispose();throw;}
   }
   int px,py,pw,ph;
   internal void PlaceBehind(IntPtr frame,int x,int y,int w,int h,float corner=0){
     if(w<3||h<3||(w==pw&&h==ph&&x==px&&y==py))return;
     shape.Size=new Vector2(w,h);shape.CornerRadius=new Vector2(corner>0?corner:FolderWindow.Radius*(float)w/FolderWindow.PanelWidth);
     surface.Size=shape.Size;
     if(!SetWindowPos(Handle,frame,x,y,w,h,0x0010|0x0040|0x0200))throw new InvalidOperationException("Glass placement");
     px=x;py=y;pw=w;ph=h;
   }
   public void Dispose(){
     try{if(target!=null)target.Root=null;}catch{}
     foreach(IDisposable obj in new IDisposable[]{surface,tint,brush,clip,shape,target})if(obj!=null)try{obj.Dispose();}catch{}
     surface=null;tint=null;brush=null;clip=null;shape=null;target=null;
     if(Handle!=IntPtr.Zero)DestroyHandle();
   }
 }
}
