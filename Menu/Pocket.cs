using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;
using System.IO;

namespace LizeDesk {
 // The same geometry is used for the shell's ICO and the input-transparent hover.
 // Everything in a snapshot is frozen so it can cross the icon STA boundary.
 internal sealed class Pocket : FrameworkElement {
   internal sealed class Snapshot {
     internal readonly BitmapSource[] Files;
     internal readonly Brush Back,Front,Sheet,Stamp,Glaze;
     internal readonly Pen Rim,Edge;
     internal readonly bool Night;
     internal Snapshot(string path,Tiles.Entry[] items,bool night){
       Night=night;
       Files=items.Take(3).Select(e=>Tiles.Picture(e)).ToArray();
       var c=(Color)ColorConverter.ConvertFromString(Tiles.Tone(path));
       var milk=Mix(c,Colors.White,night?.54:.74);
       Back=Blend(Mix(c,Colors.White,night?.04:.22),Mix(c,Color.FromRgb(30,33,63),night?.59:.32),.86);
       var mist=new LinearGradientBrush{StartPoint=new Point(.12,0),EndPoint=new Point(.78,1)};
       mist.GradientStops.Add(new GradientStop(Alpha(milk,night?199:222),0));
       mist.GradientStops.Add(new GradientStop(Alpha(Mix(c,Colors.White,night?.21:.45),175),.47));
       mist.GradientStops.Add(new GradientStop(Alpha(Mix(c,night?Color.FromRgb(44,43,75):Colors.White,night?.34:.20),203),1));
       mist.Freeze();Front=mist;
       Glaze=Blend(Color.FromArgb(62,255,255,255),Color.FromArgb(0,255,255,255),1);
       Sheet=Blend(Colors.White,Mix(c,Colors.White,.74),1);
       Rim=new Pen(Blend(Color.FromArgb(196,255,255,255),Color.FromArgb(64,255,255,255),1),3.2);Rim.Freeze();
       Edge=new Pen(new SolidColorBrush(Color.FromArgb(48,22,15,41)),2.5);Edge.Freeze();
       Stamp=new SolidColorBrush(Color.FromArgb(165,255,255,255));Stamp.Freeze();
     }
     static Color Alpha(Color c,int a){return Color.FromArgb((byte)a,c.R,c.G,c.B);}
     static Color Mix(Color a,Color b,double t){return Color.FromRgb((byte)(a.R*(1-t)+b.R*t),(byte)(a.G*(1-t)+b.G*t),(byte)(a.B*(1-t)+b.B*t));}
     static Brush Blend(Color a,Color b,double alpha){
       var brush=new LinearGradientBrush(a,b,77){Opacity=alpha};brush.Freeze();return brush;
     }
   }
   static Geometry PathData(string s){var g=Geometry.Parse(s);g.Freeze();return g;}
   static readonly Geometry BackShape=PathData("M 7 58 Q7 30 35 30 H86 Q96 30 104 39 L118 52 H223 Q249 52 249 78 V199 Q249 229 218 229 H38 Q7 229 7 199 Z");
   static readonly Geometry Lip=PathData("M5 125 Q5 100 30 100 H86 Q99 100 107 93 L119 83 Q128 76 141 76 H225 Q251 76 251 102 V202 Q251 232 220 232 H36 Q5 232 5 202 Z");
   internal Snapshot Model;
   internal double Progress,Skew;
   internal void Pose(double p,double skew){Progress=Math.Min(1.07,Math.Max(0,p));Skew=skew;InvalidateVisual();}
   internal static BitmapSource Icon(Snapshot data){
      var dv=new DrawingVisual();
      using(var g=dv.RenderOpen())Draw(g,data,0,0);
      var bmp=new RenderTargetBitmap(256,256,96,96,PixelFormats.Pbgra32);bmp.Render(dv);bmp.Freeze();return bmp;
   }
   protected override void OnRender(DrawingContext g){
     if(Model==null)return;
     g.PushTransform(new ScaleTransform(ActualWidth/256,ActualHeight/256));
     Draw(g,Model,Progress,Skew);g.Pop();
   }
   internal static void Draw(DrawingContext g,Snapshot data,double p,double skew){
     g.DrawGeometry(data.Back,data.Edge,BackShape);
     g.DrawGeometry(data.Glaze,data.Rim,BackShape);
     // The resting icon is independent of disk thumbnails. Reveal the actual
     // files only during the hover, with a small frosted sheet behind the lip.
     g.PushOpacity(.72*(1-Math.Min(p,1)));
     g.DrawRoundedRectangle(data.Sheet,null,new Rect(23,69,210,101),16,16);
     g.Pop();
     int n=data.Files.Length;
     g.PushOpacity(Math.Min(1,p*2.6));
     for(int j=0;j<n;j++){
       int i=n==3?(j==0?0:j==1?2:1):j;
       double u=i-(n-1)*.5;
       double x=128+u*(51+48*p)+skew*12*p;
       double y=83+Math.Abs(u)*9-(127-Math.Abs(u)*24)*p;
       double s=117+30*p;
       g.PushTransform(new RotateTransform((4+10*p)*u+skew*3*p,x,y+s*.67));
       g.DrawRoundedRectangle(data.Sheet,data.Edge,new Rect(x-s*.5,y,s,s),16,16);
       var src=data.Files[i];double a=s*.74;
       if(src!=null){
          double ratio=Math.Min(a/src.PixelWidth,a/src.PixelHeight);
          double w=src.PixelWidth*ratio,h=src.PixelHeight*ratio;
          var bounds=new Rect(x-w/2,y+(s-h)/2,w,h);
          g.PushClip(new RectangleGeometry(bounds,9,9));
          g.DrawImage(src,bounds);g.Pop();
       }else g.DrawRoundedRectangle(data.Back,null,new Rect(x-22,y+30,44,53),6,6);
       g.Pop();
     }
     g.Pop();
     g.PushTransform(new TranslateTransform(0,12*p));
     g.DrawGeometry(data.Front,data.Edge,Lip);
     g.DrawGeometry(data.Glaze,data.Rim,Lip);
     g.DrawRoundedRectangle(data.Stamp,null,new Rect(30,190,46,8),4.5,4.5);
     g.Pop();
   }
 }
}
