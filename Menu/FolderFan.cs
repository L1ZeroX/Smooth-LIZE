using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;

namespace LizeDesk {
 internal sealed partial class FolderWindow {
   // The fan belongs to the hover layer. Both open layouts use the same
   // virtualised grid, hit testing, page strip and thumbnail cache.
   readonly bool fan;
   int GridWidth {get{return fan?650:PanelWidth;}}
   int GridHeight {get{return fan?508:PanelHeight;}}
   int Capacity {get{return cells.Rows*cells.Columns;}}
   double dockX,dockY;
   double panelScale=1;
   System.Drawing.Point anchor;
   readonly Image badge=new Image{Width=40,Height=40,Margin=new Thickness(0,0,13,0),IsHitTestVisible=false};
   static double Clamp(double n,double a,double b){return Math.Max(a,Math.Min(n,b));}
   internal static double Offset(double mouse,double span,double content,double inset){
     double radius=Math.Min(span*.5,content*.5+inset);
     return Clamp(mouse,radius,span-radius)-span*.5;
   }
   void PositionPanel(){
     var screen=System.Windows.Forms.Screen.FromPoint(launchPoint);
     var area=screen.WorkingArea;
     double sx=Width/screen.Bounds.Width,sy=Height/screen.Bounds.Height;
     panelScale=Math.Max(.05,Math.Min(look.Size,Math.Min((area.Width*sx-48)/GridWidth,(area.Height*sy-48)/GridHeight)));
     canvas.MaxWidth=GridWidth*panelScale;canvas.MaxHeight=GridHeight*panelScale;
     if(!fan)return;
     dockX=Offset((anchor.X-area.Left)*sx,area.Width*sx,GridWidth*panelScale,24)+((area.Left-screen.Bounds.Left)+area.Width*.5)*sx-Width*.5;
     dockY=Offset((anchor.Y-area.Top)*sy-62*panelScale,area.Height*sy,GridHeight*panelScale,24)+((area.Top-screen.Bounds.Top)+area.Height*.5)*sy-Height*.5;
     move.X=dockX;move.Y=dockY;
   }
   void UpdateBadge(){
     if(fan&&dir!=null)badge.Source=Pocket.Icon(new Pocket.Snapshot(dir,new Tiles.Entry[0],look.Night));
   }
 }
}
