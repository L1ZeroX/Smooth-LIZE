// Smooth LIZE menu (GPL-3.0-only)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace LizeDesk {
 // Motion uses the same damped spring response as Smooth 0.6, crates/motion/src/lib.rs.
 sealed class Response : IEasingFunction {
  readonly double w,d,k,span,v,tail;
  public Response(double omega,double damping,double ms,double speed=0){
    w=omega;d=damping*w;k=w*Math.Sqrt(Math.Max(0,1-damping*damping));span=ms/1000;v=speed;
    tail=Residual(span);
  }
  // Solve x'' + 2*d*x' + w*w*x = 0, x(0)=1, x'(0)=-v. Blend
  // the very short remaining tail into the target to avoid a last-frame step.
  double Residual(double t){
    return Math.Exp(-d*t)*(Math.Cos(k*t)+(d-v)*(k==0?t:Math.Sin(k*t)/k));
  }
  public double Ease(double p){return 1-Residual(span*p)+tail*p*p*(3-2*p);}
  public double Velocity(double p){
    if(p>=1)return 0;
    double t=span*p;
    return Math.Exp(-d*t)*(v*Math.Cos(k*t)+(w*w-d*v)*(k==0?t:Math.Sin(k*t)/k))+tail*6*p*(1-p)/span;
  }
 }
 // One WPF clock per interactive element, only while moving. Reading the previous
 // clock's progress here keeps reversals continuous even on a slow display.
 sealed class SpringValue : Animatable {
   static readonly DependencyProperty Position=DependencyProperty.Register("Position",typeof(double),typeof(SpringValue),
     new PropertyMetadata(0d,(o,e)=>((SpringValue)o).paint((double)e.NewValue)));
   readonly Action<double> paint;
   AnimationClock clock;
   Response curve;
   double distance,goal;
   public SpringValue(Action<double> draw){paint=draw;}
   protected override Freezable CreateInstanceCore(){return new SpringValue(paint);}
   public double Value {get{return (double)GetValue(Position);}}
   internal double Velocity {get{return clock==null?0:distance*curve.Velocity(clock.CurrentProgress??0);}}
   public void Reset(double value){
     goal=value;clock=null;curve=null;SetValue(Position,value);ApplyAnimationClock(Position,null);
   }
   public void To(double target,double frequency=22,double damping=.82,double ms=270){
     if(goal==target)return;
     double from=Value,dx=target-from;
     if(Math.Abs(dx)<.0001){Reset(target);return;}
     double rate=Look.Active.Speed;
     curve=new Response(frequency*rate,Look.Active.Calm?1:damping,ms/rate,Velocity/dx);
     goal=target;distance=dx;
     var a=new DoubleAnimation(from,target,TimeSpan.FromMilliseconds(ms/rate)){EasingFunction=curve,FillBehavior=FillBehavior.HoldEnd};
     clock=a.CreateClock();
     // Hold the settled clock at progress 1. A stopped clock would report
     // null both before the first tick and after settling on the target.
     ApplyAnimationClock(Position,clock);
   }
 }
 sealed class Look {
  static readonly string path=Path.Combine(Tiles.Home,"config.toml");
  static readonly string cache=Path.Combine(Tiles.Home,"smooth-menu.ini");
  static DateTime changed;
  public static Look Active=new Look();
  static readonly string[] keys={"desk_tiles","desk_motion","desk_lift","desk_popup","desk_sweep","desk_size","desk_menu","desk_expand"};
  public bool Menu=true,Expand=true;
  public bool Lift=false,Folders=false,Fan=true;
  public bool Night=true,Live=true,Wallpaper,Motion=true,TilesOn=false,Popup=false,Sweep=true,Calm=true;
  public string WallFile="";
  static int systemStamp;
  public double Tint=.44,Speed=1,Size=1;
  public SolidColorBrush Accent=View.Ink("#7AA2F7");
  static void Read(Dictionary<string,string> data,string f,bool backup){
    bool inside=backup;
    foreach(string raw in File.ReadLines(f)){
      var l=raw.Trim();if(l.StartsWith("[")){if(inside)break;inside=l=="[look]";continue;}
      int i=l.IndexOf('=');if(!inside||i<=0||l.StartsWith("#"))continue;
      string key=l.Substring(0,i).Trim(),value=l.Substring(i+1).Trim().Trim('"','\'');
      if(!backup||keys.Contains(key))data[key]=value;
    }
  }
  public static bool Reload(bool force=false){
    try{
      DateTime stamp=File.GetLastWriteTimeUtc(path);
      int sys=Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",0));
      int allow=Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency",1));
      if(SystemParameters.HighContrast)allow=0;
      int sig=sys+2*allow;
      if(!force&&stamp==changed&&sig==systemStamp)return false;
      var map=new Dictionary<string,string>();
      if(File.Exists(cache))Read(map,cache,true);
      if(File.Exists(path))Read(map,path,false);
      Func<string,string> get=k=>map.ContainsKey(k)?map[k]:"";
      if(get("theme")==""&&!force&&File.Exists(path)&&map.Count==0)return false;
      var next=new Look();
      next.Night=get("theme")=="dark"||(get("theme")!="light"&&sys==0);
      next.Calm=get("style")!="springy";
      next.Speed=get("speed")=="relaxed"?.72:get("speed")=="snappy"?1.4:1;
      next.Size=get("desk_size")=="small"?.80:get("desk_size")=="large"?1.15:1;
      // Only an explicit opt-in in the current TOML can activate folder integration.
      next.Folders=get("desk_folders")=="true";
      next.Fan=get("desk_fan")!="false";
      next.TilesOn=next.Folders&&get("desk_tiles")!="false";
      next.Lift=next.Folders&&get("desk_lift")!="false";
      next.Menu=get("desk_menu")!="false";
      next.Expand=get("desk_expand")!="false";
      next.Motion=get("desk_motion")!="false";next.Popup=next.Folders&&get("desk_popup")!="false";next.Sweep=get("desk_sweep")!="false";
      double tint;
      if(Double.TryParse(get("tint"),NumberStyles.Float,CultureInfo.InvariantCulture,out tint)&&!double.IsNaN(tint))next.Tint=Math.Min(.95,Math.Max(.3,tint));
      next.Live=get("glass")=="live"&&allow==1;
      next.Wallpaper=get("glass")=="wallpaper"&&allow==1;
      if(next.Wallpaper)next.WallFile=Convert.ToString(Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop","WallPaper",""));
      var accent=get("accent").TrimStart('#');uint rgb;
      if(accent.Length==6&&UInt32.TryParse(accent,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out rgb))next.Accent=View.Ink("#"+accent);
      else if(accent=="windows")next.Accent=new SolidColorBrush(SystemParameters.WindowGlassColor);
      if(!next.Night)next.Accent=next.LightAccent();
      changed=stamp;systemStamp=sig;Active=next;
      string settings=String.Join("\r\n",keys.Select(k=>k+"="+(get(k)==""?(k=="desk_size"?"normal":"true"):get(k))));
      if(!File.Exists(cache)||File.ReadAllText(cache)!=settings){Directory.CreateDirectory(Tiles.Home);File.WriteAllText(cache,settings);}
      return true;
    }catch(Exception e){Desk.Log("Settings "+e.GetType().Name);return false;}
  }
  public Brush Text{get{return View.Ink(Night?"#F6F6F8":"#16161A");}}
  static string Hex(double v){return ((int)Math.Round(Math.Min(1,Math.Max(0,v))*255)).ToString("X2");}
  static double Linear(double c){return c<=.04045?c/12.92:Math.Pow((c+.055)/1.055,2.4);}
  SolidColorBrush LightAccent(){
    var c=Accent.Color;double r=c.R/255d,g=c.G/255d,b=c.B/255d;
    while(.2126*Linear(r)+.7152*Linear(g)+.0722*Linear(b)>1.05/4.5-.05){r*=.94;g*=.94;b*=.94;}
    return View.Ink("#"+Hex(r)+Hex(g)+Hex(b));
  }
  public Brush Line{get{return View.Ink(Night?"#17FFFFFF":"#14000000");}}
  public Brush Dim{get{return View.Ink(Night?"#A8FFFFFF":"#9E000000");}}
  public Brush Well{get{return View.Ink(Night?"#11FFFFFF":"#0E000000");}}
  public Brush Rim{get{return Night?View.Shade("#48FFFFFF","#14FFFFFF",78):View.Shade("#E0FFFFFF","#75FFFFFF",78);}}
  public Brush Raised{get{return Night?View.Shade("#30FFFFFF","#17FFFFFF",90):View.Shade("#DBFFFFFF","#69FFFFFF",90);}}
  string Tone(double saturation,double value,double alpha){
    var c=Accent.Color;
    var h=System.Drawing.Color.FromArgb(c.R,c.G,c.B).GetHue()/30d;
    double amplitude=saturation*Math.Min(value,1-value);
    Func<double,string> channel=n=>{double k=(n+h)%12;return Hex(value-amplitude*Math.Max(-1,Math.Min(1,Math.Min(k-3,9-k))));};
    return "#"+Hex(alpha)+channel(0)+channel(8)+channel(4);
  }
  // Match Smooth's neutral surfaces and the hue of the configured accent.
  public Brush Frost(bool panel){
    if(!panel){
      double wash=(Night?.07:.04)+Tint*.16;
      return View.Shade(Tone(.14,Night?.09:.97,wash),Tone(.18,Night?.06:.93,wash+.035),90);
    }
    if(!Live&&!Wallpaper)return View.Ink(Night?Tone(.10,.09,1):Tone(.16,.95,1));
    double body=Night?Tint:1-(1-Tint)*.62;
    return Night?View.Shade(Tone(.16,.075,body),Tone(.20,.055,Math.Min(.97,body+.08)),90)
                :View.Shade(Tone(.30,.97,body),Tone(.34,.928,Math.Min(.97,body+.06)),90);
  }
  public Brush LiftSurface(){
    // The native artwork stays in Explorer. Mask its copy under the moving
    // icon, leaving the very edge translucent without capturing the screen.
    return Night?View.Shade(Tone(.13,.225,.97),Tone(.18,.105,.99),74)
                :View.Shade(Tone(.28,.985,.97),Tone(.28,.885,.99),74);
  }
  public DoubleAnimation Spring(double start,double end,bool close=false,bool follow=false){
    double ms=follow?260:close?300:430;
    return new DoubleAnimation(start,end,TimeSpan.FromMilliseconds(ms/Speed)){EasingFunction=new Response(follow?22:close?19:15,Calm||close?1:follow?.82:.78,ms),FillBehavior=FillBehavior.HoldEnd};
  }
 }
}
