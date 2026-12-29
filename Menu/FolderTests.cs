// Only compiled for the isolated -TestFolders target.
#if TEST
using System;
using System.IO;
using System.Threading;
namespace LizeDesk {
 internal sealed partial class FolderWindow {
  internal bool CheckPanel(){
   if(cells.Columns!=5||cells.Rows!=3||Count!=2||cells.Children.Count!=15)return false;
   Preview(Path.Combine(Tiles.Home,"first.png"));
   Go(1);
   Preview(Path.Combine(Tiles.Home,"second.png"));
   return page==1&&cells.Children.Count==1;
  }
 }
 internal static partial class Desk {
  internal static bool ApplyTest(){
   FolderMode(true);
   if(worker!=0){
    using(var done=new ManualResetEvent(false)){
     Background(delegate{done.Set();});
     if(!done.WaitOne(15000))throw new TimeoutException("icon worker");
    }
   }
   return attached;
  }
 }
 internal static class FolderTests {
  static void Check(bool ok,string msg) {
   if(!ok)throw new Exception(msg);
   Console.WriteLine("OK "+msg);
  }
  [STAThread] static int Main(){
   try{
    if(Directory.Exists(Tiles.Home)||!Path.GetFileName(Tiles.Home).StartsWith("QA-Folders-")||
       Tiles.Root!=Path.Combine(Tiles.Home,"TestDesktop"))return 2;
    var a=Directory.CreateDirectory(Path.Combine(Tiles.Root,"Sample")).FullName;
    var b=Directory.CreateDirectory(Path.Combine(Tiles.Root,"Custom")).FullName;
    var ini=Path.Combine(a,"desktop.ini");var own=Path.Combine(b,"desktop.ini");
    File.WriteAllText(own,"private");
    for(int n=0;n<16;n++)File.WriteAllText(Path.Combine(a,"File"+n+".txt"),"test");
    var initial=File.GetAttributes(a);
    var path=Path.Combine(Tiles.Home,"config.toml");
    string defaults=File.ReadAllText(Path.Combine("..","defaults.toml"));
    File.WriteAllText(path,defaults);
    Check(Look.Reload(true)&&!Desk.ApplyTest()&&!File.Exists(ini)&&!Directory.Exists(Tiles.Icons)&&Look.Active.Menu&&Look.Active.Expand,"fresh default off, context menu on");
    string legacy="[look]\ntheme=\"dark\"\ndesk_tiles=true\ndesk_lift=true\ndesk_popup=true\n";
    File.WriteAllText(path,legacy);
    File.WriteAllText(Path.Combine(Tiles.Home,"smooth-menu.ini"),"desk_folders=true\ndesk_tiles=true\n");
    Check(Look.Reload(true)&&!Desk.ApplyTest()&&!Look.Active.Lift&&!Look.Active.Popup&&!Look.Active.TilesOn&&!File.Exists(ini),"legacy settings and stale cache remain off");
    File.WriteAllText(path,legacy+"desk_folders=true\n");
    Check(Look.Reload(true)&&Desk.ApplyTest()&&Look.Active.Fan&&Look.Active.Lift&&Look.Active.Popup&&Tiles.Managed(a)&&!Desk.Listed(b),"opt in, skip custom folder");
    var window=new FolderWindow(a,true);
    Check(window.CheckPanel(),"five columns, three rows, 16 files over two pages");window.Close();
    File.WriteAllText(path,defaults);
    Check(Look.Reload(true)&&!Desk.ApplyTest()&&!File.Exists(ini)&&File.GetAttributes(a)==initial&&File.ReadAllText(own)=="private"&&Directory.GetFiles(a).Length==16,"turn off restores attributes and keeps files");
    return 0;
   }catch(Exception e){Console.Error.WriteLine(e);return 1;}
  }
 }
}
#endif
