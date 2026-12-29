using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Path=System.IO.Path;

namespace LizeDesk {
 static class View {
  internal static string FileManager {
    get {
      var app=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Glint","Glint.exe");
      try{
        const string shell=@"HKEY_CURRENT_USER\Software\Classes\Directory\shell";
        if(String.Equals(Registry.GetValue(shell,"",null) as string,"Glint",StringComparison.OrdinalIgnoreCase)
          &&String.Equals(Registry.GetValue(shell+@"\Glint\command","",null) as string,"\""+app+"\" \"%V\"",StringComparison.OrdinalIgnoreCase)
          &&File.Exists(app))return app;
      }catch{}
      return null;
    }
  }
  static ControlTemplate itemTemplate;
  static readonly Dictionary<string,SolidColorBrush> inks=new Dictionary<string,SolidColorBrush>();
  static readonly Dictionary<string,LinearGradientBrush> fills=new Dictionary<string,LinearGradientBrush>();
  static readonly FontFamily font=new FontFamily("Segoe UI, Yu Gothic UI");
  static readonly Dictionary<int,ControlTemplate> buttons=new Dictionary<int,ControlTemplate>();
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
  // Smooth's Lens falloff, in two dimensions for a grid. Keep a small lift
  // even at the label so the selected item remains easy to identify.
  internal static double Lens(double x,double y){
    double near=Math.Max(0,1-Math.Sqrt(x*x+y*y));
    return .44+.56*near*near*(3-2*near);
  }
  internal static Button Btn(object item,string name,int radius=15){
    var b=new Button{Content=item};
    StyleButton(b,name,radius,false);
    return b;
  }
  internal static void StyleButton(Button b,string name,int radius,bool customHighlight){
    b.Background=Brushes.Transparent;b.Foreground=Brushes.White;b.Cursor=Cursors.Hand;
    b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.VerticalContentAlignment=VerticalAlignment.Center;
    System.Windows.Automation.AutomationProperties.SetName(b,name);
    if(customHighlight&&itemTemplate!=null){b.Template=itemTemplate;return;}
    ControlTemplate saved;if(!customHighlight&&buttons.TryGetValue(radius,out saved)){b.Template=saved;return;}
    var bd=new FrameworkElementFactory(typeof(Border));bd.Name="Block";bd.SetValue(Border.CornerRadiusProperty,new CornerRadius(radius));
    bd.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
    var ct=new FrameworkElementFactory(typeof(ContentPresenter));ct.SetValue(FrameworkElement.VerticalAlignmentProperty,customHighlight?VerticalAlignment.Stretch:VerticalAlignment.Center);
    bd.AppendChild(ct);
    var t=new ControlTemplate(typeof(Button)){VisualTree=bd};
    if(!customHighlight)foreach(var key in new[]{Button.IsMouseOverProperty,Button.IsKeyboardFocusedProperty,Button.IsPressedProperty}){
      var tr=new Trigger{Property=key,Value=true};
      tr.Setters.Add(new Setter(Border.BackgroundProperty,Ink(key==Button.IsPressedProperty?"#57FFFFFF":"#38FFFFFF"),"Block"));
      t.Triggers.Add(tr);
    }
    b.Template=t;
    if(customHighlight)itemTemplate=t;else buttons[radius]=t;
  }
  internal static DoubleAnimation Anim(double from,double to,int ms){
    return new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms/Look.Active.Speed)){FillBehavior=FillBehavior.HoldEnd,EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
  }
  internal static void Launch(string path){
    try{Process.Start(new ProcessStartInfo(path){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(path)});}
    catch(Exception e){MessageBox.Show(e.Message,"LIZE Desktop");}
  }
 }
 // Motion reference: https://ui.aceternity.com/components/floating-dock
 // Only the artwork moves. The button, its label and its hit area stay put.
 internal sealed class FolderItemButton:Button {
  // Detached controls only. No event handler or callback points to their old window.
  static readonly Dictionary<string,FolderItemButton> spare=new Dictionary<string,FolderItemButton>(StringComparer.OrdinalIgnoreCase);
  static Look style;
  internal string PathName;
  internal BitmapSource Artwork {
    get {
      var img=((Border)iconHost.Child).Child as Image;
      return img==null?null:img.Source as BitmapSource;
    }
  }
  internal static FolderItemButton Take(string path,BitmapSource art){
    if(style!=Look.Active){spare.Clear();style=Look.Active;}
    FolderItemButton b;
    if(!spare.TryGetValue(path,out b))return null;
    spare.Remove(path);
    if(art==null||art!=b.Artwork)return null;
    b.keyboard=false;b.SetState(false,false,false);
    return b;
  }
  internal static void Recycle(UniformGrid grid){
    var items=grid.Children.OfType<FolderItemButton>().ToArray();
    grid.Children.Clear();
    if(style!=Look.Active)return;
    if(spare.Count+items.Length>32)spare.Clear();
    foreach(var b in items){
      if(b.Artwork==null||b.IsMouseCaptured||b.IsKeyboardFocusWithin)continue;
      b.SetState(false,false,false);b.StopWave();
      spare[b.PathName]=b;
    }
  }
  readonly ScaleTransform scale=new ScaleTransform();
  readonly TranslateTransform rise=new TranslateTransform();
  readonly Border iconHost,highlight;
  System.Windows.Media.Effects.DropShadowEffect shadow;
  readonly SpringValue lift;
  internal double Elevation{get{return lift.Value;}}
  bool keyboard,pushed;
  double focus=1;
  internal FolderItemButton(Border icon,string name){
    lift=new SpringValue(Paint);
    View.StyleButton(this,name,18,true);
    Margin=new Thickness(1,2,1,2);
    var look=Look.Active;
    highlight=new Border{CornerRadius=new CornerRadius(18),Background=look.Raised,BorderBrush=look.Rim,
      BorderThickness=new Thickness(1),Margin=new Thickness(1,0,1,3),Opacity=0,IsHitTestVisible=false};
    var group=new TransformGroup();group.Children.Add(scale);group.Children.Add(rise);
    iconHost=new Border{Child=icon,RenderTransformOrigin=new Point(.5,.5),RenderTransform=group,
       Height=icon.Height,Width=icon.Width,HorizontalAlignment=HorizontalAlignment.Center};
    var label=View.Text(name,look.Fan?13:14);label.Margin=new Thickness(1,7,1,0);label.Height=23;
    var stack=new StackPanel{Margin=new Thickness(3,3,3,0),VerticalAlignment=VerticalAlignment.Center};
    stack.Children.Add(iconHost);stack.Children.Add(label);
    var panel=new Grid{Background=Brushes.Transparent};panel.Children.Add(highlight);panel.Children.Add(stack);Content=panel;
  }
  protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e){
    base.OnPropertyChanged(e);
    if(iconHost==null)return;
    if(e.Property==IsKeyboardFocusedProperty)keyboard=IsKeyboardFocused&&InputManager.Current.MostRecentInputDevice is KeyboardDevice;
    else if(e.Property!=IsMouseOverProperty&&e.Property!=IsPressedProperty)return;
    if(keyboard)focus=1;
    SetState(IsMouseOver||keyboard,IsPressed,View.Motion);
  }
  protected override void OnMouseMove(MouseEventArgs e){
    base.OnMouseMove(e);
    if(!IsMouseOver||!View.Motion||IsPressed||ActualWidth<=0||ActualHeight<=0)return;
    var p=e.GetPosition(this);
    var k=View.Lens((p.X-ActualWidth/2)/(ActualWidth*.72),(p.Y-ActualHeight*.39)/(ActualHeight*.76));
    if(Math.Abs(focus-k)<.015)return;
    focus=k;Magnify(Elevation);
  }
  void Magnify(double amount){
    scale.ScaleX=scale.ScaleY=1+.105*focus*Math.Min(1.17,Math.Max(0,amount))-.075*Math.Min(1,Math.Max(0,-amount/.28));
  }
  TranslateTransform arrival;
  internal void StopWave(){
    if(arrival==null)return;
    arrival.BeginAnimation(TranslateTransform.YProperty,null);
    ((Grid)Content).BeginAnimation(OpacityProperty,null);
  }
  internal void Enter(double far,Look look){
    if(arrival==null){arrival=new TranslateTransform();((Grid)Content).RenderTransform=arrival;}
    double near=Math.Max(0,1-far/400);
    double delay=Math.Min(120,far/8)/look.Speed;
    var slide=new DoubleAnimationUsingKeyFrames{Duration=TimeSpan.FromMilliseconds(delay+300/look.Speed),FillBehavior=FillBehavior.Stop};
    // Freeze the hit area while the artwork rises in order of pointer distance.
    var hold=KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay));
    slide.KeyFrames.Add(new DiscreteDoubleKeyFrame(18,KeyTime.FromTimeSpan(TimeSpan.Zero)));
    slide.KeyFrames.Add(new DiscreteDoubleKeyFrame(18,hold));
    slide.KeyFrames.Add(new EasingDoubleKeyFrame(0,KeyTime.FromTimeSpan(slide.Duration.TimeSpan),
        new Response(23+4*near,look.Calm?1:.78-.24*near,300)));
    var fade=View.Anim(0,1,150);
    fade.FillBehavior=FillBehavior.Stop;
    // Opacity and the short rise share a clock start. Delay only the rise.
    ((Grid)Content).BeginAnimation(OpacityProperty,fade);
    arrival.BeginAnimation(TranslateTransform.YProperty,slide);
  }
  internal void SetState(bool selected,bool pressed,bool animate){
    double target=pressed?-.28:selected?1:0;
    if(!animate){
      pushed=false;focus=1;lift.Reset(0);Paint(0);highlight.Opacity=pressed?1:selected?.85:0;
      return;
    }
    if(pressed)lift.To(target,32,1,132);
    else if(pushed&&selected)lift.To(1,25,.42,325);
    else lift.To(target);
    pushed=pressed;
  }
  void Paint(double amount){
    double up=Math.Min(1.17,Math.Max(0,amount)),push=Math.Min(1,Math.Max(0,-amount/.28));
    rise.Y=-9*up+2.4*push;
    Magnify(amount);
    highlight.Opacity=Math.Min(1,up+.8*push);
    if(up<.002){iconHost.Effect=null;return;}
    if(shadow==null)shadow=new System.Windows.Media.Effects.DropShadowEffect{Color=Color.FromRgb(8,11,27),Direction=270,
      RenderingBias=System.Windows.Media.Effects.RenderingBias.Performance};
    shadow.BlurRadius=6+12*up;
    shadow.ShadowDepth=2+8*up;
    shadow.Opacity=(Look.Active.Night?.62:.39)*up;
    if(iconHost.Effect==null)iconHost.Effect=shadow;
  }
 }
 internal sealed class PanelAction:Button{
   readonly ScaleTransform scale=new ScaleTransform();
   readonly SpringValue feel;
   internal PanelAction(string glyph,string hint){
     View.StyleButton(this,hint,14,false);
     var icon=View.Text(glyph,19);
     icon.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
     Content=icon;ToolTip=hint;Height=Width=40;
     Margin=new Thickness(8,0,0,0);
     RenderTransform=scale;RenderTransformOrigin=new Point(.5,.5);
     feel=new SpringValue(x=>scale.ScaleX=scale.ScaleY=x);
     Themed();
   }
   internal void Themed(){
     Background=Look.Active.Well;((TextBlock)Content).Foreground=Look.Active.Text;
     feel.Reset(1);
   }
   protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e){
     base.OnPropertyChanged(e);
     if(feel==null||(e.Property!=IsMouseOverProperty&&e.Property!=IsPressedProperty))return;
     if(!View.Motion){feel.Reset(1);return;}
     if(IsPressed)feel.To(.88,32,1,140);
     else if(IsMouseOver)feel.To(1.045,25,.6,275);
     else feel.To(1);
   }
 }
 internal sealed partial class FolderWindow:Window{
  [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr hwnd);
  internal const int PanelWidth=552,PanelHeight=732,Radius=28;
  const int Head=76,Foot=54;
  readonly Grid root=new Grid(), body=new Grid{Width=PanelWidth,Height=PanelHeight};
  readonly UniformGrid cells=new UniformGrid{Rows=4,Columns=4,Margin=new Thickness(12,8,12,2)};
  readonly StackPanel dots=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
  readonly Border rail=new Border{CornerRadius=new CornerRadius(17),Padding=new Thickness(5,0,5,0),
    Height=32,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,0,8)};
  readonly Border pip=new Border{Width=18,Height=8,CornerRadius=new CornerRadius(4),IsHitTestVisible=false,
    HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,0,0)};
  readonly TranslateTransform glide=new TranslateTransform();
  readonly Border rule=new Border{Height=1,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(22,0,22,0)};
  readonly Border rim=new Border{CornerRadius=new CornerRadius(Radius),BorderThickness=new Thickness(1),IsHitTestVisible=false};
  readonly SpringValue indicator,opening;
  string dir;
  System.Drawing.Point launchPoint;
  long secondClickUntil;
  bool deferred;
  bool ignoreRelease;
  Look look=Look.Active;
  readonly Image wall=new Image{Stretch=Stretch.UniformToFill,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
  readonly Border wash=new Border{IsHitTestVisible=false};
  CardGlass glass;
  long followUntil;
  Viewbox canvas;
  TextBlock title,count;
  PanelAction explorer,plus;
  readonly ScaleTransform zoom=new ScaleTransform();
  readonly TranslateTransform move=new TranslateTransform();
  double originX,originY;
  readonly bool demo;
  Tiles.Entry[] files;int page;bool adding,exiting;
  volatile int revision;
  Point? press;
  readonly Border pane=new Border{CornerRadius=new CornerRadius(Radius),IsHitTestVisible=false};
  readonly Border card=new Border{ClipToBounds=true};
  internal FolderWindow(string path,bool preview=false){
    dir=path;demo=preview;deferred=path==null;fan=look.Fan;
    body.Width=GridWidth;body.Height=GridHeight;
    if(fan){cells.Rows=3;cells.Columns=5;cells.Margin=new Thickness(16,8,16,0);}
    files=deferred?new Tiles.Entry[0]:Tiles.Contents(dir);
    anchor=launchPoint=System.Windows.Forms.Cursor.Position;
    Title=deferred?"":Path.GetFileName(dir);WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;
    WindowStartupLocation=WindowStartupLocation.Manual;AllowsTransparency=true;Background=Brushes.Transparent;
    root.Background=Brushes.Transparent;
    root.Children.Add(wash);wash.Background=look.Frost(false);
    pane.Background=look.Frost(true);
    indicator=new SpringValue(x=>glide.X=x);
    opening=new SpringValue(Frame);
    // Keep the expensive blur off the live content tree. Hover changes only
    // invalidate a single icon instead of rasterising the entire folder.
    pane.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=30,ShadowDepth=8,Opacity=.26,RenderingBias=System.Windows.Media.Effects.RenderingBias.Performance};
    pane.CacheMode=new BitmapCache();
    canvas=new Viewbox{Stretch=Stretch.Uniform,Child=body,Margin=new Thickness(22),MaxWidth=PanelWidth*look.Size,MaxHeight=PanelHeight*look.Size,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    var transforms=new TransformGroup();transforms.Children.Add(zoom);transforms.Children.Add(move);
    canvas.RenderTransform=transforms;canvas.RenderTransformOrigin=new Point(.5,.5);
    Content=root;root.Children.Add(canvas);
    body.Background=Brushes.Transparent;
    body.RowDefinitions.Add(new RowDefinition{Height=new GridLength(Head)});
    body.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
    body.RowDefinitions.Add(new RowDefinition{Height=new GridLength(Foot)});
    var texture=new Grid{Clip=new RectangleGeometry(new Rect(0,0,GridWidth,GridHeight),Radius,Radius),IsHitTestVisible=false};
    texture.Children.Add(wall);
    foreach(var child in new FrameworkElement[]{texture,pane,rim}){Grid.SetRowSpan(child,3);body.Children.Add(child);}
    var tools=new DockPanel{Margin=new Thickness(25,0,20,0)};
    if(fan){DockPanel.SetDock(badge,Dock.Left);tools.Children.Add(badge);}
    explorer=new PanelAction("\uE838","エクスプローラーで開く");
    plus=new PanelAction("\uE710","ショートカットを追加");
    explorer.Click+=delegate{Open(dir);};plus.Click+=delegate{Add();};
    var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    actions.Children.Add(explorer);actions.Children.Add(plus);DockPanel.SetDock(actions,Dock.Right);tools.Children.Add(actions);
    count=View.Text("",13);count.Margin=new Thickness(8,3,12,0);
    DockPanel.SetDock(count,Dock.Right);tools.Children.Add(count);
    title=View.Text(Title,24);title.FontWeight=FontWeights.SemiBold;title.ToolTip=Title;
    title.TextAlignment=TextAlignment.Left;
    if(fan){
      var openTitle=View.Btn(title,"フォルダーを開く",14);
      openTitle.Click+=delegate{Open(dir);};openTitle.Height=43;
      openTitle.ToolTip=View.FileManager!=null?"Glint で開く":"エクスプローラーで開く";
      tools.Children.Add(openTitle);
    }else tools.Children.Add(title);
    body.Children.Add(tools);body.Children.Add(rule);
    card.Child=cells;Grid.SetRow(card,1);body.Children.Add(card);
    var strip=new Grid();strip.Children.Add(dots);strip.Children.Add(pip);pip.RenderTransform=glide;
    rail.Child=strip;Grid.SetRow(rail,2);body.Children.Add(rail);
    if(fan)title.FontSize=21;
    ThemePanel();
    card.AddHandler(Button.ClickEvent,new RoutedEventHandler(delegate(object sender,RoutedEventArgs e){
      var button=e.OriginalSource as FolderItemButton;
      if(button!=null){e.Handled=true;Open(button.PathName);}
    }));
    if(!deferred)Draw(0);
    SourceInitialized+=delegate{
      if(!deferred){Place();BackgroundMode();}
    };
    Loaded+=delegate{
      Activate();SetForegroundWindow(new WindowInteropHelper(this).Handle);
      TrackGlass();
      AnimateIn(originX,originY);
    };
    Closed+=delegate{revision++;ReleaseGlass();FolderItemButton.Recycle(cells);};
    Deactivated+=delegate{if(!adding&&!exiting&&IsLoaded)Dismiss();};
    PreviewKeyDown+=delegate(object s,KeyEventArgs e){
      if(e.Key==Key.Escape){Dismiss();e.Handled=true;}
      else if(e.Key==Key.Left||e.Key==Key.PageUp){Go(-1);e.Handled=true;}
      else if(e.Key==Key.Right||e.Key==Key.PageDown){Go(1);e.Handled=true;}
    };
    MouseWheel+=delegate(object s,MouseWheelEventArgs e){Go(e.Delta<0?1:-1);e.Handled=true;};
    PreviewMouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){
      // The second press on the same desktop icon belongs to the opening gesture.
      // Do not dismiss the popup or launch an app underneath the pointer.
      ignoreRelease=OpeningClick(launchPoint,System.Windows.Forms.Cursor.Position,secondClickUntil,Desk.Now);
      if(ignoreRelease){press=null;e.Handled=true;return;}
      var point=e.GetPosition(body);
      if(point.X<0||point.X>body.ActualWidth||point.Y<0||point.Y>body.ActualHeight||e.OriginalSource==root){Dismiss();e.Handled=true;}
      else press=point;
    };
    PreviewMouseLeftButtonUp+=delegate(object s,MouseButtonEventArgs e){
      if(ignoreRelease){ignoreRelease=false;e.Handled=true;return;}
      if(!press.HasValue)return;
      double delta=e.GetPosition(body).X-press.Value.X;press=null;
      if(Math.Abs(delta)>53){e.Handled=true;Mouse.Capture(null);Go(delta<0?1:-1);}
    };
  }
  internal static bool OpeningClick(System.Drawing.Point start,System.Drawing.Point pos,long until,long timestamp){
    if(until<=0||timestamp>until)return false;
    var delta=System.Windows.Forms.SystemInformation.DoubleClickSize;
    return Math.Abs(start.X-pos.X)<=Math.Max(6,delta.Width)&&Math.Abs(start.Y-pos.Y)<=Math.Max(6,delta.Height);
  }
  void Place(){
    var target=HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).CompositionTarget;
    var work=System.Windows.Forms.Screen.FromPoint(launchPoint).Bounds;
    var factor=target.TransformFromDevice;
    Left=work.Left*factor.M11;Top=work.Top*factor.M22;Width=work.Width*factor.M11;Height=work.Height*factor.M22;
    originX=(anchor.X-work.Left-work.Width*.5)*factor.M11;originY=(anchor.Y-work.Top-work.Height*.5)*factor.M22;
    PositionPanel();
  }
  internal void Prepare(){
    new WindowInteropHelper(this).EnsureHandle();
    Place();
    BackgroundMode();
    root.Measure(new Size(Width,Height));root.Arrange(new Rect(0,0,Width,Height));
  }
  internal void Present(string path,System.Drawing.Point point,long until){
    dir=path;launchPoint=point;secondClickUntil=until;
    anchor=fan?DeskHover.IconCentre(DeskHover.Find(),point):point;
    if(System.Windows.Forms.Screen.FromPoint(anchor).DeviceName!=System.Windows.Forms.Screen.FromPoint(point).DeviceName)anchor=point;
    Title=Path.GetFileName(dir);title.Text=Title;
    title.ToolTip=Title;
    Place();
    deferred=false;
    UpdateBadge();
    if(View.Motion){Frame(0);body.Opacity=0;}
    // Let the real popup receive further clicks before touching any shortcut or icon.
    Show();
    Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{
      if(!IsVisible||exiting)return;
      try{files=Tiles.Contents(dir);Draw(0);Wave();Desk.RefreshLater(dir,files);}
      catch(Exception e){Desk.Log("Folder load "+e.GetType().Name);Close();}
    }));
  }
  void BackgroundMode(){
    ReleaseGlass();
    // The outer window is always transparent. Even in solid mode or if the
    // compositor fails, only the rounded rectangle can obscure the desktop.
    Background=Brushes.Transparent;
    pane.Background=look.Frost(true);
    if(look.Live)try{glass=new CardGlass();}catch(Exception e){GlassFallback(e);}
    wall.Source=null;wall.Visibility=Visibility.Collapsed;
    if(look.Wallpaper&&File.Exists(look.WallFile))try{
      using(var file=File.OpenRead(look.WallFile)){
        var src=new BitmapImage();src.BeginInit();src.CacheOption=BitmapCacheOption.OnLoad;src.DecodePixelWidth=280;src.StreamSource=file;src.EndInit();src.Freeze();
        wall.Source=src;wall.Effect=new System.Windows.Media.Effects.BlurEffect{Radius=34};wall.RenderTransformOrigin=new Point(.5,.5);
        wall.RenderTransform=new ScaleTransform(1.16,1.16);wall.Visibility=Visibility.Visible;
      }
    }catch(Exception e){GlassFallback(e);}
    if(look.Wallpaper&&wall.Source==null)pane.Background=View.Ink(look.Night?"#CA191B27":"#D9F8FAFF");
    if(IsLoaded)TrackGlass();
  }
  void ReleaseGlass(){
    CompositionTarget.Rendering-=FollowGlass;
    if(glass!=null){glass.Dispose();glass=null;}
  }
  void GlassFallback(Exception e){
    ReleaseGlass();
    pane.Background=View.Ink(look.Night?"#CA191B27":"#D9F8FAFF");
    Desk.Log("Card blur unavailable "+e.GetType().Name+" "+e.Message);
  }
  void TrackGlass(){
    if(glass==null||demo)return;
    followUntil=Desk.Now+(View.Motion?(long)(470/look.Speed):50);
    CompositionTarget.Rendering-=FollowGlass;
    CompositionTarget.Rendering+=FollowGlass;
  }
  void FollowGlass(object sender,EventArgs args){
    if(glass==null||!IsVisible){ReleaseGlass();return;}
    if(Desk.Now>=followUntil)CompositionTarget.Rendering-=FollowGlass;
    try{
      var a=pane.PointToScreen(new Point(0,0));
      var b=pane.PointToScreen(new Point(pane.ActualWidth,pane.ActualHeight));
      glass.PlaceBehind(new WindowInteropHelper(this).Handle,(int)Math.Round(a.X),(int)Math.Round(a.Y),
        (int)Math.Round(b.X-a.X),(int)Math.Round(b.Y-a.Y),Radius*(float)(b.X-a.X)/GridWidth);
    }catch(Exception e){GlassFallback(e);}
  }
  void ThemePanel(){
    title.Foreground=look.Text;count.Foreground=look.Dim;rule.Background=look.Line;
    rail.Background=look.Well;pip.Background=look.Accent;rim.BorderBrush=look.Rim;
    explorer.Themed();plus.Themed();
    explorer.ToolTip=View.FileManager!=null?"Glint で開く":"エクスプローラーで開く";
    canvas.MaxWidth=GridWidth*look.Size;canvas.MaxHeight=GridHeight*look.Size;
    wash.Background=look.Frost(false);pane.Background=look.Frost(true);
    UpdateBadge();
  }
  internal void UpdateLook(){
    if(exiting)return;
    look=Look.Active;
    if(!look.Popup||fan!=look.Fan){Dismiss();return;}

    if(!View.Motion){opening.Reset(1);Frame(1);body.BeginAnimation(OpacityProperty,null);body.Opacity=1;}
    ThemePanel();
    if(IsLoaded){PositionPanel();BackgroundMode();}
    Draw(0);
  }
  void Frame(double p){
    double start=fan?Clamp(46/(GridWidth*panelScale),.045,.16):.15;
    double q=Clamp(p,0,1.014);
    zoom.ScaleX=zoom.ScaleY=start+(1-start)*q;
    move.X=originX*(1-q)+dockX*q;move.Y=originY*(1-q)+dockY*q;
    if(fan)wash.Opacity=Clamp(q,0,1);
  }
  internal void AnimateIn(double x,double y){
    originX=x;originY=y;body.Opacity=1;
    if(!View.Motion){opening.Reset(1);Frame(1);return;}
    Frame(0);if(fan)opening.To(1,22,.88,315);else opening.To(1,15,.78,430);
    body.BeginAnimation(OpacityProperty,View.Anim(.12,1,145));
  }
  void Dismiss(){
    if(exiting)return;exiting=true;
    if(!View.Motion){Close();return;}
    TrackGlass();
    root.IsHitTestVisible=false;
    AnimateOut();
  }
  internal void AnimateOut(){
    // Return via the exact same icon anchor, also on quick open/close.
    double alpha=body.Opacity;
    opening.To(0,fan?24:19,1,fan?238:300);
    var fade=View.Anim(alpha,0,fan?88:80);
    fade.BeginTime=TimeSpan.FromMilliseconds((fan?150:105)/look.Speed);
    body.BeginAnimation(OpacityProperty,null);body.Opacity=alpha;
    fade.Completed+=delegate{if(IsLoaded)Close();};body.BeginAnimation(OpacityProperty,fade);
  }
  void Open(string p){
    if(demo||exiting)return;
    Dismiss();View.Launch(p);
  }
  void Add(){
    if(demo||adding)return;
    adding=true;
    try{
      var dlg=new OpenFileDialog{Title="このフォルダーにショートカットを追加",Multiselect=true,DereferenceLinks=false,CheckFileExists=true};
      if(dlg.ShowDialog(this)!=true)return;
      foreach(string src in dlg.FileNames){
        if(String.Equals(Path.GetDirectoryName(src),dir,StringComparison.OrdinalIgnoreCase))continue;
        string ext=Path.GetExtension(src).ToLowerInvariant();
        bool link=ext==".lnk"||ext==".url"; string dest=Path.Combine(dir,Path.GetFileNameWithoutExtension(src)+(link?ext:".lnk"));
        if(File.Exists(dest)||Directory.Exists(dest))continue;
        if(link)File.Copy(src,dest,false);
        else{
          dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
          dynamic shortcut=shell.CreateShortcut(dest);
          shortcut.TargetPath=src;shortcut.WorkingDirectory=Path.GetDirectoryName(src);shortcut.Save();
          Marshal.FinalReleaseComObject(shortcut);Marshal.FinalReleaseComObject(shell);
        }
      }
      files=Tiles.Contents(dir);Draw(0);Desk.RefreshLater(dir,files);
    }catch(Exception e){MessageBox.Show(this,e.Message,"追加できません");}
    finally{adding=false;}
  }
  int Count{get{return Math.Max(1,(files.Length+Capacity-1)/Capacity);}}
  internal void Go(int by){int next=Math.Max(0,Math.Min(Count-1,page+by));if(page!=next){page=next;Draw(by);}}
  static void SetArt(Border box,BitmapSource src,string name){
    box.Background=null;
    if(src==null){
      box.Background=View.Ink("#606984");box.Child=View.Text(name.Substring(0,Math.Min(1,name.Length)),33);
    }else{
      var pic=new Image{Source=src,Stretch=Stretch.Uniform};
      RenderOptions.SetBitmapScalingMode(pic,BitmapScalingMode.HighQuality);
      box.Child=pic;
    }
  }
  void LoadArt(Tiles.Entry entry,Border box,string name,int version){
    box.Background=View.Ink("#13FFFFFF");
    Desk.Background(delegate{
      if(revision!=version)return;
      BitmapSource src=null;
      try{src=Tiles.Picture(entry);}catch(Exception e){Desk.Log("Icon "+e.GetType().Name);}
      if(revision!=version||Dispatcher.HasShutdownStarted)return;
      Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
        if(revision==version&&!exiting)SetArt(box,src,name);
      }));
    });
  }
  internal void Wave(){
    if(!View.Motion||demo||exiting)return;
    double x=Clamp(GridWidth*.5+(originX-dockX)/panelScale,0,GridWidth);
    double y=Clamp(GridHeight*.5+(originY-dockY)/panelScale,Head,GridHeight-Foot);
    int i=0;
    foreach(FolderItemButton button in cells.Children){
      double dx=cells.Margin.Left+(i%cells.Columns+.5)*(GridWidth-2*cells.Margin.Left)/cells.Columns-x;
      double dy=Head+(i/cells.Columns+.5)*(GridHeight-Head-Foot)/cells.Rows-y;
      button.Enter(Math.Sqrt(dx*dx+dy*dy),look);i++;
    }
  }
  void Pages(bool movePip){
    // A moving nine-page window keeps huge folders bounded.
    int visible=Math.Min(9,Count),first=Math.Min(Math.Max(0,page-4),Count-visible);
    rail.Visibility=visible>1?Visibility.Visible:Visibility.Collapsed;
    count.Text=files.Length+" 項目"+(Count>visible?"   ·   "+(page+1)+" / "+Count:"");
    for(int i=0;visible>1&&i<visible;i++){
      int num=i+first;
      var dot=new Border{CornerRadius=new CornerRadius(4),Background=View.Ink(look.Night?"#72FFFFFF":"#64000000"),
        Width=7,Height=7,HorizontalAlignment=HorizontalAlignment.Center};
      var btn=View.Btn(dot,"ページ "+(num+1),14);btn.Width=28;btn.Height=28;
      btn.Click+=delegate{Go(num-page);};dots.Children.Add(btn);
    }
    double x=28*(page-first);
    if(movePip)indicator.To(x);else indicator.Reset(x);
  }
  void Draw(int direction){
    revision++;
    page=Math.Min(Count-1,page);

    cells.BeginAnimation(OpacityProperty,null);cells.RenderTransform=Transform.Identity;
    dots.Children.Clear();FolderItemButton.Recycle(cells);
    if(files.Length==0)card.Child=View.Text("このフォルダーは空です",16);
    else card.Child=cells;
    foreach(var entry in files.Skip(page*Capacity).Take(Capacity)){
      var p=entry.Path;
      var src=demo?Tiles.Picture(entry):Tiles.Cached(entry);
      var readyButton=FolderItemButton.Take(p,src);
      if(readyButton!=null){cells.Children.Add(readyButton);continue;}
      var file=p;string name=Path.GetFileName(p),ext=Path.GetExtension(p).ToLowerInvariant();
      if(ext==".lnk"||ext==".url"||ext==".exe")name=Path.GetFileNameWithoutExtension(p);
      int edge=fan?60:78;
      var box=new Border{Width=edge,Height=edge,CornerRadius=new CornerRadius(edge*.28),HorizontalAlignment=HorizontalAlignment.Center};
      if(ext==".url")box.Clip=new RectangleGeometry(new Rect(0,0,edge,edge),edge*.27,edge*.27);
      if(src!=null||demo)SetArt(box,src,name);
      else LoadArt(entry,box,name,revision);
      var b=new FolderItemButton(box,name){ToolTip=Path.GetFileName(p),PathName=file};
      cells.Children.Add(b);
    }
    bool turning=direction!=0&&View.Motion&&!demo;
    Pages(turning);
    if(turning){
      var offset=new TranslateTransform();cells.RenderTransform=offset;
      offset.BeginAnimation(TranslateTransform.XProperty,look.Spring(Math.Sign(direction)*38,0,false,true));cells.BeginAnimation(OpacityProperty,View.Anim(.12,1,150));
    }
  }
  internal void Preview(string file){
    root.Background=look.Night?View.Shade("#221934","#384F70",67):View.Shade("#D7DDF2","#B7CEDB",67);var size=new Size(GridWidth+74,GridHeight+82);root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
    var bmp=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);bmp.Render(root);
    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using(var stream=File.Create(file))encoder.Save(stream);
  }
 }
}
