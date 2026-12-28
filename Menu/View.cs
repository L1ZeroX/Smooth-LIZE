using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls;
namespace LizeDesk {
 internal static class View {
  static readonly Dictionary<string,SolidColorBrush> inks=new Dictionary<string,SolidColorBrush>();
  static readonly Dictionary<string,LinearGradientBrush> fills=new Dictionary<string,LinearGradientBrush>();
  static readonly FontFamily font=new FontFamily("Segoe UI, Yu Gothic UI");
  internal static SolidColorBrush Ink(string hex){
    SolidColorBrush b;if(inks.TryGetValue(hex,out b))return b;
    b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));b.Freeze();
    if(inks.Count>=96)inks.Clear();inks[hex]=b;return b;
  }
  internal static LinearGradientBrush Shade(string a,string b,double degrees){
    var key=a+b+degrees;LinearGradientBrush g;if(fills.TryGetValue(key,out g))return g;
    g=new LinearGradientBrush(Ink(a).Color,Ink(b).Color,degrees);g.Freeze();
    if(fills.Count>=32)fills.Clear();fills[key]=g;return g;
  }
  internal static TextBlock Text(string s,double size){
    return new TextBlock{Text=s,Foreground=Look.Active.Text,FontSize=size,TextAlignment=TextAlignment.Center,
      FontFamily=font,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Stretch};
  }
  internal static bool Motion{get{return Look.Active.Motion&&SystemParameters.ClientAreaAnimation&&!SystemParameters.HighContrast;}}
    internal static DoubleAnimation Anim(double from,double to,int ms){
      return new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms/Look.Active.Speed)){FillBehavior=FillBehavior.HoldEnd,EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
    }
 }
}