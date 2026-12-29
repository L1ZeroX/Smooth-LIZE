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
 static class Tiles {
  internal static readonly string Home=Environment.GetEnvironmentVariable("SMOOTH_HOME")??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Smooth");
#if TEST
  internal static readonly string Root=Path.Combine(Home,"TestDesktop");
#else
  internal static readonly string Root=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
#endif
  internal static readonly string Icons=Path.Combine(Home,"Folders","Icons");
  static readonly string State=Path.Combine(Home,"Folders","State");
  static readonly string[] Pal={"#9088EC","#6EABEE","#48B8A5","#FB9F68","#E982AB","#85B9DB","#8CA667","#AF92DA"};
  internal static string Key(string path){
    using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())),0,10).Replace("-","");
  }
  internal static string Tone(string path){
    var name=Path.GetFileName(path);
    return name=="ゲーム"?"#9C88EA":name=="ツール"?"#73C2F1":Pal[Convert.ToInt32(Key(path).Substring(0,2),16)%Pal.Length];
  }
  internal static bool Safe(string p){
    try{return Directory.Exists(p)&&string.Equals(Path.GetDirectoryName(p),Root,StringComparison.OrdinalIgnoreCase)&&(File.GetAttributes(p)&(FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System))==0;}
    catch{return false;}
  }
  internal static string[] Folders(){return Directory.GetDirectories(Root).Where(Safe).OrderBy(p=>p).ToArray();}
  static int Rank(FileSystemInfo f){
    if(f is DirectoryInfo)return 2;
    switch(f.Extension.ToLowerInvariant()){
      case ".lnk":case ".url":case ".appref-ms":return 0;
      case ".exe":case ".bat":case ".cmd":return f.Name.IndexOf("update",StringComparison.OrdinalIgnoreCase)<0?1:5;
      case ".dll":case ".ini":case ".pdb":case ".config":return 6;
      default:return 3;
    }
  }
  internal sealed class Entry {
    internal readonly string Path;
    internal readonly long Changed,Length;
    internal Entry(FileSystemInfo f){
      Path=f.FullName;
      try{Changed=f.LastWriteTimeUtc.Ticks;Length=f is FileInfo?((FileInfo)f).Length:-1;}
      catch(IOException){Changed=DateTime.UtcNow.Ticks;}
      catch(UnauthorizedAccessException){Changed=DateTime.UtcNow.Ticks;}
    }
    internal bool Same(Entry other){
      return Changed==other.Changed&&Length==other.Length&&Path==other.Path;
    }
  }
  internal static Entry[] Contents(string path){
    return new DirectoryInfo(path).EnumerateFileSystemInfos().Where(f=>(f.Attributes&(FileAttributes.Hidden|FileAttributes.System))==0&&!f.Name.Equals("desktop.ini",StringComparison.OrdinalIgnoreCase))
      .OrderBy(Rank).ThenBy(f=>f.Name,StringComparer.CurrentCultureIgnoreCase).Select(f=>new Entry(f)).ToArray();
  }
  // A bounded collection of frozen pixels shared by the popup and the folder tile.
  // File metadata comes from the existing directory enumeration. A short lifetime
  // also covers shortcut targets changing without a change to the shortcut itself.
  sealed class Art {internal Entry Item;internal BitmapSource Image;internal long Used,Until;}
  static readonly Dictionary<string,Art> art=new Dictionary<string,Art>(StringComparer.OrdinalIgnoreCase);
  static long serial;
  internal static BitmapSource Cached(Entry item){
    lock(art){
      Art a;
      if(!art.TryGetValue(item.Path,out a)||!item.Same(a.Item)||a.Until<=Desk.Now)return null;
      a.Used=++serial;return a.Image;
    }
  }
  internal static BitmapSource Picture(Entry item){
    var hit=Cached(item);if(hit!=null)return hit;
    var src=Decode(item.Path);if(src==null)return null;
    // Detach from the source HBITMAP, decoder stream or RenderTargetBitmap before
    // crossing STA boundaries. Do not retain unusually large shell bitmaps.
    int w=src.PixelWidth,h=src.PixelHeight;
    if(w>128||h>128)return src;
    int stride=w*4;
    var bytes=new byte[stride*h];
    var format=System.Windows.Media.PixelFormats.Pbgra32;
    if(src.Format!=format)src=new FormatConvertedBitmap(src,format,null,0);
    src.CopyPixels(bytes,stride,0);
    var image=BitmapSource.Create(w,h,96,96,format,null,bytes,stride);image.Freeze();
    lock(art){
      if(art.Count>=64&&!art.ContainsKey(item.Path))art.Remove(art.OrderBy(k=>k.Value.Used).First().Key);
      art[item.Path]=new Art{Image=image,Item=item,Until=Desk.Now+300000,Used=++serial};
    }
    return image;
  }
  sealed class Stamp {internal Entry[] Items;internal bool Night,Fan;internal long Until;}
  static readonly Dictionary<string,Stamp> recent=new Dictionary<string,Stamp>(StringComparer.OrdinalIgnoreCase);
  internal static bool Current(string path,Entry[] items){
    lock(recent){
      Stamp s;
      if(!recent.TryGetValue(path,out s)||s.Until<=Desk.Now||s.Night!=Look.Active.Night||s.Fan!=Look.Active.Fan||
         s.Items.Length!=Math.Min(s.Fan?3:9,items.Length))return false;
      for(int i=0;i<s.Items.Length;i++)if(!s.Items[i].Same(items[i]))return false;
      return true;
    }
  }
  static void Remember(string path,Entry[] items,bool night){
    lock(recent)recent[path]=new Stamp{Fan=Look.Active.Fan,Items=items.Take(Look.Active.Fan?3:9).ToArray(),Night=night,Until=Desk.Now+300000};
  }
  [StructLayout(LayoutKind.Sequential)] struct WH{internal int x,y;}
  [ComImport,Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface ImageFactory{ [PreserveSig] int GetImage(WH size,int flags,out IntPtr bitmap); }
  [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string name,IntPtr context,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out ImageFactory item);
  [DllImport("shell32.dll")]static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)]object o,out IntPtr list);
  [DllImport("shell32.dll")]static extern int SHCreateItemFromIDList(IntPtr id,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out ImageFactory item);
  internal static BitmapSource ShellArt(object entry,int pixels){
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
  [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern void SHChangeNotify(int id,uint flags,string a,IntPtr b);
  [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint PrivateExtractIcons(string path,int i,int x,int y,out IntPtr icon,out uint id,uint n,uint flags);
  [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
  static BitmapSource Badge(string p){
    string name=Path.GetFileNameWithoutExtension(p);
    string[] parts=name.Split(new[]{' ','.','-','_'},StringSplitOptions.RemoveEmptyEntries);
    string mark=parts.Length<2?name.Substring(0,Math.Min(name.Length,2)):String.Concat(parts.Take(2).Select(v=>v.Substring(0,1)));
    string[] colors={"#525CE1","#1575B2","#268976","#8A56CE","#C44364","#C16421","#3170AF","#256BAD"};
    var color=System.Windows.Media.ColorConverter.ConvertFromString(colors[Convert.ToInt32(Key(p).Substring(0,2),16)%colors.Length]);
    var vis=new System.Windows.Media.DrawingVisual();
    using(var dc=vis.RenderOpen()){
      var fill=new System.Windows.Media.LinearGradientBrush((System.Windows.Media.Color)color,System.Windows.Media.Color.FromRgb(32,43,75),72);
      dc.DrawRoundedRectangle(fill,null,new System.Windows.Rect(0,0,96,96),30,30);
      var text=new System.Windows.Media.FormattedText(mark.ToUpperInvariant(),System.Globalization.CultureInfo.CurrentCulture,System.Windows.FlowDirection.LeftToRight,
        new System.Windows.Media.Typeface("Segoe UI Semibold"),mark.Length>1?37:46,System.Windows.Media.Brushes.White,1.0);
      dc.DrawText(text,new System.Windows.Point((96-text.Width)/2,(94-text.Height)/2));
    }
    var pic=new RenderTargetBitmap(96,96,96,96,System.Windows.Media.PixelFormats.Pbgra32);
    pic.Render(vis);pic.Freeze();return pic;
  }
  static BitmapSource SteamIcon(string file){
    // Extracting a non-existent size from older Steam .ico files can return
    // a generic white sheet. Select an actual embedded frame without touching
    // the .url or asking the network to resolve it.
    try{
      using(var stream=File.OpenRead(file)){
        if(stream.Length>8*1024*1024)return null;
        var icon=new IconBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        var frame=icon.Frames.Where(f=>f.PixelWidth==f.PixelHeight&&f.PixelWidth<=256)
          .OrderBy(f=>f.PixelWidth>=96?f.PixelWidth:512-f.PixelWidth)
          .ThenByDescending(f=>f.Format.BitsPerPixel).FirstOrDefault();
        if(frame==null)return null;
        BitmapSource result=frame;
        if(frame.PixelWidth>128)result=new TransformedBitmap(frame,new System.Windows.Media.ScaleTransform(96d/frame.PixelWidth,96d/frame.PixelWidth));
        result.Freeze();return result;
      }
    }catch(Exception){return null;}
  }
  static BitmapSource Decode(string p){
    ImageFactory item=null;IntPtr h=IntPtr.Zero,ic=IntPtr.Zero;
    try{
      if(String.Equals(Path.GetExtension(p),".lnk",StringComparison.OrdinalIgnoreCase)){
        object shell=null,link=null;
        try{
          shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));link=((dynamic)shell).CreateShortcut(p);
          string target=((dynamic)link).TargetPath;
          string icon=((dynamic)link).IconLocation;
          if((String.IsNullOrEmpty(target)||(target.Length>2&&target[1]==':'&&!File.Exists(target)&&!Directory.Exists(target)))&&
              (String.IsNullOrEmpty(icon)||icon.StartsWith(",")||!File.Exists(icon.Split(',')[0])))return Badge(p);
        }finally{if(link!=null)Marshal.ReleaseComObject(link);if(shell!=null)Marshal.ReleaseComObject(shell);}
      }
      if(String.Equals(Path.GetExtension(p),".url",StringComparison.OrdinalIgnoreCase)&&File.Exists(p)){
        var lines=File.ReadLines(p).Take(48).ToArray();
        var line=lines.FirstOrDefault(x=>x.StartsWith("IconFile=",StringComparison.OrdinalIgnoreCase));
        string steam=Convert.ToString(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",""));
        var idline=lines.FirstOrDefault(x=>x.StartsWith("URL=steam://rungameid/",StringComparison.OrdinalIgnoreCase));
        ulong game;
        if(idline!=null&&steam.Length>2&&steam[1]==':'&&UInt64.TryParse(idline.Substring(idline.LastIndexOf('/')+1),out game)){
          if(line!=null){
            var alt=Path.Combine(steam,"steam","games",Path.GetFileName(line.Substring(9)));
            if(alt.EndsWith(".ico",StringComparison.OrdinalIgnoreCase)&&File.Exists(alt)){
              var best=SteamIcon(alt);if(best!=null)return best;
              line="IconFile="+alt;
            }
          }
          string dir=Path.Combine(steam,"appcache","librarycache",game.ToString());
          if(Directory.Exists(dir)&&(line==null||!File.Exists(line.Substring(9)))){
            foreach(var art in Directory.EnumerateFiles(dir,"*.jpg").Where(f=>Path.GetFileNameWithoutExtension(f).Length==40)){
              using(var stream=File.OpenRead(art)){
                var pic=new BitmapImage();pic.BeginInit();pic.CacheOption=BitmapCacheOption.OnLoad;pic.StreamSource=stream;pic.DecodePixelWidth=96;pic.EndInit();pic.Freeze();
                if(pic.PixelWidth==pic.PixelHeight)return pic;
              }
            }
          }
          if(line==null||!File.Exists(line.Substring(9)))return Badge(p);
        }
        if(line!=null){
          string path=Environment.ExpandEnvironmentVariables(line.Substring(9).Trim('"',' '));
          uint id;
          if(path.Length>3&&path[1]==':'&&path[2]=='\\'&&path.EndsWith(".ico",StringComparison.OrdinalIgnoreCase)&&File.Exists(path)&&
            PrivateExtractIcons(path,0,80,80,out ic,out id,1,0)==1&&ic!=IntPtr.Zero){
              var source=Imaging.CreateBitmapSourceFromHIcon(ic,System.Windows.Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());source.Freeze();return source;
          }
        }
      }
      Guid iid=typeof(ImageFactory).GUID;
      // Ask the shell for a bounded preview of local photos. Never hydrate
      // offline files or follow a reparse point just to make an icon.
      int flags=5;
      switch(Path.GetExtension(p).ToLowerInvariant()){
        case ".jpg":case ".jpeg":case ".bmp":case ".png":case ".webp":
          if((File.GetAttributes(p)&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0)flags=0;
          break;
      }
      if(SHCreateItemFromParsingName(p,IntPtr.Zero,ref iid,out item)==0&&item.GetImage(new WH{x=96,y=96},flags,out h)==0&&h!=IntPtr.Zero){
        var src=Imaging.CreateBitmapSourceFromHBitmap(h,IntPtr.Zero,System.Windows.Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
        src.Freeze();return src;
      }
    }catch(Exception){}finally{
      if(item!=null)Marshal.ReleaseComObject(item);
      if(h!=IntPtr.Zero)DeleteObject(h);
      if(ic!=IntPtr.Zero)DestroyIcon(ic);
    }
    return null;
  }
  static Bitmap Gdi(BitmapSource src){
    if(src==null)return null;
    var pixels=new FormatConvertedBitmap(src,System.Windows.Media.PixelFormats.Pbgra32,null,0);
    int w=pixels.PixelWidth,h=pixels.PixelHeight;
    var bmp=new Bitmap(w,h,PixelFormat.Format32bppPArgb);
    var b=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
    try{pixels.CopyPixels(System.Windows.Int32Rect.Empty,b.Scan0,b.Stride*h,b.Stride);}
    finally{bmp.UnlockBits(b);}
    return bmp;
  }
  static GraphicsPath Shape(float x,float y,float dim){
    var b=new GraphicsPath();
    float e=x+dim,d=y+dim,t=dim*.49f,k=t*.79f;
    b.StartFigure();
    b.AddLine(x+t,y,e-t,y);b.AddBezier(e-t,y,e-t+k,y,e,y+t-k,e,y+t);
    b.AddLine(e,y+t,e,d-t);b.AddBezier(e,d-t,e,d-t+k,e-t+k,d,e-t,d);
    b.AddLine(e-t,d,x+t,d);b.AddBezier(x+t,d,x+t-k,d,x,d-t+k,x,d-t);
    b.AddLine(x,d-t,x,y+t);b.AddBezier(x,y+t,x,y+t-k,x+t-k,y,x+t,y);b.CloseFigure();return b;
  }
  internal static Bitmap Tile(string path,Entry[] entries=null){
    if(Look.Active.Fan)return Gdi(Pocket.Icon(new Pocket.Snapshot(path,new Entry[0],Look.Active.Night)));
    var bmp=new Bitmap(256,256,PixelFormat.Format32bppPArgb);
    var c=ColorTranslator.FromHtml(Tone(path));
    var images=new List<Bitmap>();
    foreach(var file in (entries??Contents(path)).Take(9)){
      var img=Gdi(Picture(file));if(img==null)continue;
      images.Add(img);
    }
    using(var g=Graphics.FromImage(bmp)){
      g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
      using(var s=Shape(5,9,246))using(var sh=new SolidBrush(Color.FromArgb(43,10,18,40)))g.FillPath(sh,s);
      var hi=Color.FromArgb(199,12+c.R/10,13+c.G/10,25+c.B/10);
      var lo=Color.FromArgb(207,8+c.R/13,8+c.G/13,20+c.B/13);
      if(!Look.Active.Night){hi=Color.FromArgb(207,247,248,255);lo=Color.FromArgb(188,207+c.R/9,205+c.G/9,219+c.B/9);}
      using(var s=Shape(5,3,246))using(var fill=new LinearGradientBrush(new Rectangle(4,2,248,248),hi,lo,78f))
      using(var rim=new Pen(Color.FromArgb(28,255,255,255),1.4f)){
        g.FillPath(fill,s);g.DrawPath(rim,s);
      }
      int n=images.Count,cols=3;
      float step=66,side=56;
      for(int i=0;i<n;i++){
        float x=128+(i%cols-(cols-1)*.5f)*step-side/2,y=125+(i/cols-(cols-1)*.5f)*step-side/2;
        var img=images[i];g.DrawImage(img,new RectangleF(x,y,side,side));img.Dispose();
      }
      if(n==0)using(var brush=new SolidBrush(Color.FromArgb(165,255,255,255)))for(int i=0;i<4;i++)using(var q=Shape(53+(i%2)*86,50+(i/2)*86,64))g.FillPath(brush,q);
    }
    return bmp;
  }
  static byte[] Icon(Bitmap source){
    int[] sizes={16,24,32,40,48,64,96,128,256};
    using(var stream=new MemoryStream())using(var wr=new BinaryWriter(stream)){
      wr.Write((ushort)0);wr.Write((ushort)1);wr.Write((ushort)sizes.Length);
      int offset=6+16*sizes.Length;var frames=new List<byte[]>();
      foreach(int size in sizes){
        using(var t=new Bitmap(size,size,PixelFormat.Format32bppArgb))using(var ms=new MemoryStream()){
          using(var g=Graphics.FromImage(t)){
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.DrawImage(source,0,0,size,size);
          }
          t.Save(ms,ImageFormat.Png);byte[] data=ms.ToArray();frames.Add(data);
          wr.Write((byte)size);wr.Write((byte)size);wr.Write((ushort)0);wr.Write((ushort)1);wr.Write((ushort)32);wr.Write(data.Length);wr.Write(offset);offset+=data.Length;
        }
      }
      foreach(var f in frames)wr.Write(f);return stream.ToArray();
    }
  }
  static string Config(string ico){return "[.ShellClassInfo]\r\n; LIZE One UI folders v1\r\nIconResource="+ico+",0\r\n";}
  // The shell indexes an icon by resource path. Rewriting an ICO in place
  // leaves old grid pixels on the desktop even after refreshing the view.
  static string Resource(string p,bool fan){return Path.Combine(Icons,Key(p)+(fan?".glass-v2.ico":".ico"));}
  static bool Owned(string p,string value){return value==Config(Resource(p,false))||value==Config(Resource(p,true))||value==Config(Path.Combine(Icons,Key(p)+".fan.ico"));}
  static void SelectResource(string p,string ini,string ico){
    using(var f=new FileStream(ini,FileMode.Open,FileAccess.ReadWrite,FileShare.Read)){
      if(f.Length<2||f.Length>8192)throw new IOException("Unmanaged folder configuration");
      byte[] old=new BinaryReader(f,Encoding.Unicode,true).ReadBytes((int)f.Length);
      if(old[0]!=255||old[1]!=254||!Owned(p,Encoding.Unicode.GetString(old,2,old.Length-2)))
        throw new IOException("Folder changed by another application");
      var bytes=Encoding.Unicode.GetBytes("\uFEFF"+Config(ico));
      try{f.Position=0;f.Write(bytes,0,bytes.Length);f.SetLength(bytes.Length);f.Flush(true);}
      catch{f.Position=0;f.Write(old,0,old.Length);f.SetLength(old.Length);f.Flush(true);throw;}
    }
  }
  static string Receipt(string p){return Path.Combine(State,Key(p)+".txt");}
  internal static bool Managed(string p){
    var f=new FileInfo(Path.Combine(p,"desktop.ini"));
    return Safe(p)&&File.Exists(Receipt(p))&&f.Exists&&f.Length<32768&&(f.Attributes&FileAttributes.ReparsePoint)==0&&
      Owned(p,File.ReadAllText(Path.Combine(p,"desktop.ini")));
  }
  // A shell icon is expensive to decode and rasterise. Fingerprint the same
  // visible entries as Tile(), the theme and the actual icon on disk. No paths
  // or preview pixels are written to the stamp. Only keep a verified match.
  static string StampPath(string p){return Path.Combine(State,Key(p)+".art-v1");}
  internal static string ArtStamp(string p,Entry[] entries,string ico,Look look){
    try{
      var f=new FileInfo(ico);
      if(!f.Exists||f.Length<=0)return null;
      using(var b=new MemoryStream())using(var w=new BinaryWriter(b)){
        w.Write(look.Fan);w.Write(look.Night);w.Write(f.LastWriteTimeUtc.Ticks);w.Write(f.Length);
        w.Write(Tone(p));
        foreach(var item in entries.Take(look.Fan?3:9)){
          w.Write(item.Path);w.Write(item.Changed);w.Write(item.Length);
        }
        w.Flush();
        using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(b.ToArray()));
      }
    }catch(IOException){return null;}catch(UnauthorizedAccessException){return null;}
  }
  internal static bool StampMatches(string p,string key){
    if(key==null)return false;
    try{
      var name=StampPath(p);
      var age=DateTime.UtcNow-File.GetLastWriteTimeUtc(name);
      // Recheck shell targets even if the link itself has never changed.
      return age.TotalHours>=0&&age.TotalHours<24&&File.ReadAllText(name)==key;
    }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
  }
  internal static void SaveStamp(string p,string key){
    if(key==null)return;
    try{File.WriteAllText(StampPath(p),key);}
    catch(IOException){}catch(UnauthorizedAccessException){}
  }
  internal static string Update(string p,bool install){
    var look=Look.Active;
    string receipt=Receipt(p),ico=Resource(p,look.Fan),ini=Path.Combine(p,"desktop.ini");
    if(!Safe(p)||(!install&&!Managed(p)))return "skip";
    bool first=!File.Exists(ini);
    if(!first&&!Managed(p))return "custom";
    var entries=Contents(p);var night=look.Night;
    bool selected=!first&&File.ReadAllText(ini)==Config(ico);
    if(selected&&File.Exists(ico)&&Current(p,entries))return "current";
    var check=selected?ArtStamp(p,entries,ico,look):null;
    if(selected&&StampMatches(p,check)){
      Remember(p,entries,night);return "current";
    }
    byte[] data;using(var b=Tile(p,entries))data=Icon(b);
    if(look!=Look.Active||!look.Folders||!look.TilesOn||!Safe(p))return "skip";
    if(selected&&File.Exists(ico)&&data.SequenceEqual(File.ReadAllBytes(ico))){SaveStamp(p,check);Remember(p,entries,night);return "current";}
    Directory.CreateDirectory(Icons);Directory.CreateDirectory(State);
    var temp=ico+".tmp";File.WriteAllBytes(temp,data);
    if(File.Exists(ico))File.Replace(temp,ico,null);else File.Move(temp,ico);
    if(first){
      var attrs=File.GetAttributes(p);
      File.WriteAllLines(receipt,new[]{p,((int)attrs).ToString()});
      using(var f=new FileStream(ini,FileMode.CreateNew,FileAccess.Write,FileShare.Read))
      using(var w=new StreamWriter(f,Encoding.Unicode))w.Write(Config(ico));
      File.SetAttributes(ini,FileAttributes.Hidden|FileAttributes.System);
      File.SetAttributes(p,attrs|FileAttributes.ReadOnly);
    }else if(!selected)SelectResource(p,ini,ico);
    SaveStamp(p,ArtStamp(p,entries,ico,look));
    Remember(p,entries,night);
    SHChangeNotify(0x2000,0x2005,p,IntPtr.Zero);return first?"installed":"updated";
  }
  internal static void Undo(string p){
    if(!Managed(p))return;
    lock(recent)recent.Remove(p);
    string[] record=File.ReadAllLines(Receipt(p));if(record.Length!=2||!String.Equals(p,record[0],StringComparison.OrdinalIgnoreCase))return;
    var before=(FileAttributes)Int32.Parse(record[1]);
    string ini=Path.Combine(p,"desktop.ini");
    File.SetAttributes(ini,FileAttributes.Normal);File.Delete(ini);
    if((before&FileAttributes.ReadOnly)==0)File.SetAttributes(p,File.GetAttributes(p)&~FileAttributes.ReadOnly);
    File.Delete(Receipt(p));SHChangeNotify(0x2000,0x2005,p,IntPtr.Zero);
  }
  internal static void Preview(string path){
    var paths=Folders();
    using(var bmp=new Bitmap(738,((paths.Length+5)/6)*143))using(var g=Graphics.FromImage(bmp))
    using(var font=new Font("Yu Gothic UI",9))using(var fmt=new StringFormat{Alignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap}){
      g.Clear(Color.FromArgb(28,37,66));g.InterpolationMode=InterpolationMode.HighQualityBicubic;
      for(int i=0;i<paths.Length;i++){
        int x=i%6*123,y=i/6*143;
        using(var icon=Tile(paths[i]))g.DrawImage(icon,x+16,y+10,91,91);
        g.DrawString(Path.GetFileName(paths[i]),font,Brushes.White,new RectangleF(x+1,y+108,121,26),fmt);
      }bmp.Save(path,ImageFormat.Png);
    }
  }
 }
}
