using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.Windows.Interop;

namespace LizeDesk {
 static class ShellArt {
  internal static readonly string Home=Environment.GetEnvironmentVariable("SMOOTH_HOME")??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Smooth");
  [StructLayout(LayoutKind.Sequential)] struct WH{internal int x,y;}
  [ComImport,Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface ImageFactory{ [PreserveSig] int GetImage(WH size,int flags,out IntPtr bitmap); }
  [DllImport("shell32.dll")]static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)]object o,out IntPtr list);
  [DllImport("shell32.dll")]static extern int SHCreateItemFromIDList(IntPtr id,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out ImageFactory item);
  internal static BitmapSource Cached(object entry,int pixels){
    IntPtr id=IntPtr.Zero,bitmap=IntPtr.Zero;ImageFactory factory=null;
    try{
      var iid=typeof(ImageFactory).GUID;
      if(SHGetIDListFromObject(entry,out id)!=0||id==IntPtr.Zero||SHCreateItemFromIDList(id,ref iid,out factory)!=0)return null;
      var wh=new WH{x=pixels,y=pixels};
      // Ask for cached shell art first. Never launch a link or generate a document preview.
      if(factory.GetImage(wh,17,out bitmap)!=0||bitmap==IntPtr.Zero){
        if(factory.GetImage(wh,5,out bitmap)!=0||bitmap==IntPtr.Zero)return null;
      }
      var src=Imaging.CreateBitmapSourceFromHBitmap(bitmap,IntPtr.Zero,System.Windows.Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
      src.Freeze();return src;
    }finally{
      if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);
      if(factory!=null)Marshal.ReleaseComObject(factory);
      if(id!=IntPtr.Zero)Marshal.FreeCoTaskMem(id);
    }
  }
  [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
 }
}
