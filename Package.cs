// Smooth LIZE 0.7.5 packaging, 2026-12-27. GPL-3.0-only.
// Creates a per-user MSI using the Windows Installer SDK that's part of Windows.
// Tables are ASCII. The user-selected path is passed via MsiInstallProductW.
using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;
class Package {
    const string M = "msi.dll";
    [DllImport(M, CharSet=CharSet.Unicode)] static extern uint MsiOpenDatabase(string path,IntPtr mode,out uint h);
    [DllImport(M, CharSet=CharSet.Unicode)] static extern uint MsiDatabaseImport(uint db,string dir,string file);
    [DllImport(M, CharSet=CharSet.Unicode)] static extern uint MsiDatabaseOpenView(uint db,string sql,out uint view);
    [DllImport(M, CharSet=CharSet.Unicode)] static extern uint MsiRecordSetStream(uint rec,uint n,string file);
    [DllImport(M, CharSet=CharSet.Unicode)] static extern uint MsiGetSummaryInformation(uint db,string path,uint count,out uint h);
    [DllImport(M, CharSet=CharSet.Unicode)] static extern uint MsiSummaryInfoSetProperty(uint h,uint key,uint kind,int iv,IntPtr time,string str);
    [DllImport(M)] static extern uint MsiSummaryInfoPersist(uint h);
    [DllImport(M)] static extern uint MsiDatabaseCommit(uint db);
    [DllImport(M)] static extern uint MsiCreateRecord(uint count);
    [DllImport(M)] static extern uint MsiViewExecute(uint v,uint r);
    [DllImport(M)] static extern uint MsiCloseHandle(uint h);
    static uint db;
    static void Check(uint status,string where) {if(status!=0) throw new Exception(where+" / MSI "+status);}
    static void Table(string header,string types,string key,params string[] rows) {
        string file=key.Split('|')[0]+".idt";
        string text=String.Join("\r\n",new[]{header,types,key}.Concat(rows))+"\r\n";
        File.WriteAllText(file,text.Replace('|','\t').Replace('~','|'),Encoding.ASCII);
        Check(MsiDatabaseImport(db,Environment.CurrentDirectory,file),file);
    }
    static void Blob(string table,string name,string file) {
        uint view,rec=MsiCreateRecord(1);
        Check(MsiDatabaseOpenView(db,"INSERT INTO `"+table+"` (`Name`,`Data`) VALUES ('"+name+"', ?)",out view),"view");
        Check(MsiRecordSetStream(rec,1,Path.GetFullPath(file)),file);
        Check(MsiViewExecute(view,rec),table+" blob"); MsiCloseHandle(view); MsiCloseHandle(rec);
    }
    static string GuidText(){return Guid.NewGuid().ToString("B").ToUpperInvariant();}
    static int Size(string f){return checked((int)new FileInfo(f).Length);}
    static int Main(string[] args) {
        try {Build(args);return 0;}catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
    }
    static void Build(string[] args) {
        bool test=args.Contains("test");
        string tag=test?"Smooth LIZE QA 08":"Smooth LIZE";
        string app=test?"SmoothLIZE.Test08":"SmoothLIZE";
        string product=test?"{819D143F-F06D-4113-80AD-05734897C849}":"{232FC433-0B60-484A-BF21-67FDEF90E1CB}";
        string upgrade=test?"{BA1A6205-6456-4A77-A9F2-5924554344D2}":"{0AA4B2DE-7C97-43AB-AA6A-FCF3D35428B1}";
        string name=test?"qa.msi":"SmoothLIZE.msi";
        Check(MsiOpenDatabase(Path.GetFullPath(name),new IntPtr(3),out db),"create database");
        try {
            uint info;
            Check(MsiGetSummaryInformation(db,null,16,out info),"summary");
            Action<uint,string> s=(i,v)=>Check(MsiSummaryInfoSetProperty(info,i,30,0,IntPtr.Zero,v),"summary string");
            Action<uint,int> n=(i,v)=>Check(MsiSummaryInfoSetProperty(info,i,3,v,IntPtr.Zero,null),"summary int");
            s(2,"Installation Database");s(3,tag);s(4,"Smooth LIZE contributors");s(5,"Installer");s(7,"x64;1041");s(9,GuidText());
            n(14,500);n(15,10);s(18,"Smooth LIZE Setup");n(19,2);
            Check(MsiSummaryInfoPersist(info),"summary save");MsiCloseHandle(info);
            Table("Property|Value","s72|l0","Property|Property",
                "ProductCode|"+product,"ProductLanguage|1041","ProductName|"+tag,"ProductVersion|0.7.5","UpgradeCode|"+upgrade,
                "Manufacturer|Smooth LIZE contributors","ARPPRODUCTICON|SmoothIcon","ARPNOMODIFY|1","ARPNOREPAIR|1",
                "SecureCustomProperties|OLDJA","MSIRESTARTMANAGERCONTROL|Disable","ARPCOMMENTS|Independent customized build of Smooth for Windows 11. GPL-3.0-only.");
            Table("UpgradeCode|VersionMin|VersionMax|Language|Attributes|Remove|ActionProperty","s38|S20|S20|S255|i4|S255|s72",
                "Upgrade|UpgradeCode|VersionMin|VersionMax|Language|Attributes",upgrade+"|0.5.0|0.7.5||256||OLDJA");
            Table("Condition|Description","s255|l255","LaunchCondition|Condition",
                "Installed OR (VersionNT64 AND NOT ALLUSERS)|Use the per-user setup on Windows 11 x64.");
            Table("Directory|Directory_Parent|DefaultDir","s72|S72|l255","Directory|Directory",
                "TARGETDIR||SourceDir","LocalAppDataFolder|TARGETDIR|.","ProgramsRoot|LocalAppDataFolder|Programs",
                "INSTALLFOLDER|ProgramsRoot|"+(test?"SMLZQ7~":"SMLIZE~")+app,"DesktopFolder|TARGETDIR|.","ProgramMenuFolder|TARGETDIR|.");
            Table("Signature|FileName|MinVersion|MaxVersion|MinSize|MaxSize|MinDate|MaxDate|Languages",
                "s72|s255|S20|S20|I4|I4|I4|I4|S255","Signature|Signature");
            Table("Property|Signature_","s72|s72","AppSearch|Property|Signature_","INSTALLFOLDER|HomeSearch");
            Table("Signature_|Root|Key|Name|Type","s72|i2|s255|S255|I2","RegLocator|Signature_",
                "HomeSearch|1|Software\\"+app+"|InstallFolder|18");
            Table("Component|ComponentId|Directory_|Attributes|Condition|KeyPath","s72|S38|s72|i2|S255|S72","Component|Component",
                "Main|"+(test?"{B06926CE-405C-447F-A701-B6B5EABB3CA7}":"{C9B57780-44BC-4A9B-A06B-59230D7873A2}")+"|INSTALLFOLDER|256||SmoothApp",
                "GlintKit|"+(test?"{7E8617FB-681F-48E7-B783-314E85903403}":"{DD3634F1-7C42-4C40-9935-7D588AD8A962}")+"|INSTALLFOLDER|256|GLINTKIT = 1|GlintSetup",
                "Desktop|"+(test?"{C255CDA8-7092-48EA-99BA-E44A27BEE467}":"{F07E5E91-5F82-4B55-9CDB-5ABF7F4AE5CF}")+"|INSTALLFOLDER|260|DESKTOPLINK = 1|DesktopMarker");
            Table("Registry|Root|Key|Name|Value|Component_","s72|i2|l255|L255|L0|s72","Registry|Registry",
                "Location|1|Software\\"+app+"|InstallFolder|[INSTALLFOLDER]|Main",
                "DesktopMarker|1|Software\\"+app+"|DesktopShortcut|#1|Desktop");
            Table("Feature|Feature_Parent|Title|Description|Display|Level|Directory_|Attributes","s38|S38|L64|L255|I2|i2|S72|i2","Feature|Feature",
                "Smooth||"+tag+"||1|1|INSTALLFOLDER|0");
            Table("Feature_|Component_","s38|s72","FeatureComponents|Feature_|Component_","Smooth|Main","Smooth|Desktop","Smooth|GlintKit");
            Table("File|Component_|FileName|FileSize|Version|Language|Attributes|Sequence","s72|s72|l255|i4|S72|S20|I2|i4","File|File",
                "SmoothApp|Main|smooth.exe|"+Size("smooth.exe")+"|0.7.5.0||512|1",
                "License|Main|LICENSE.txt|"+Size("LICENSE.txt")+"|||512|2",
                "Guide|Main|Readme.txt|"+Size("Readme.txt")+"|||512|3",
                "Source|Main|source.zip|"+Size("source.zip")+"|||512|4",
                "MenuApp|Main|SMLMENU.EXE~SmoothMenu.exe|"+Size("SmoothMenu.exe")+"|0.7.5.0||512|5",
                "GlintSetup|GlintKit|GLINTLZ.EXE~Glint-LIZE-Setup-1.1.0-r2-x64.exe|"+Size("Glint-LIZE-Setup-1.1.0-r2-x64.exe")+"|||512|6");
            Table("DiskId|LastSequence|DiskPrompt|Cabinet|VolumeLabel|Source","i2|i4|L64|S255|S32|S72","Media|DiskId","1|6||#smooth.cab||");
            Table("Name|Data","s72|v0","Icon|Name");
            string link=(test?"SMLZQ7":"SMLZ")+"~"+tag;
            Table("Shortcut|Directory_|Name|Component_|Target|Arguments|Description|Hotkey|Icon_|IconIndex|ShowCmd|WkDir|DisplayResourceDLL|DisplayResourceId|DescriptionResourceDLL|DescriptionResourceId",
                "s72|s72|l128|s72|s72|S255|L255|I2|S72|I2|I2|S72|S255|I2|S255|I2","Shortcut|Shortcut",
                "Start|ProgramMenuFolder|"+link+"|Main|[#SmoothApp]||"+tag+"||SmoothIcon|0|1|INSTALLFOLDER||||",
                "Desk|DesktopFolder|"+link+"|Desktop|[#SmoothApp]||"+tag+"||SmoothIcon|0|1|INSTALLFOLDER||||");
            Table("Action|Condition|Sequence","s72|S255|I2","InstallExecuteSequence|Action",
                "FindRelatedProducts|NOT Installed|25","LaunchConditions||100","AppSearch|Installed|400","CostInitialize||800","FileCost||900","CostFinalize||1000","InstallValidate||1400",
                "InstallInitialize||1500","RemoveExistingProducts|OLDJA|1550","ProcessComponents||1600","UnpublishFeatures||1800","RemoveRegistryValues||2600",
                "RemoveShortcuts||3200","RemoveFiles||3500","InstallFiles||4000","CreateShortcuts||4500",
                "WriteRegistryValues||5000","RegisterUser||6000","RegisterProduct||6100","PublishFeatures||6300",
                "PublishProduct||6400","InstallFinalize||6600");
            Blob("_Streams","smooth.cab","smooth.cab");Blob("Icon","SmoothIcon","smooth.ico");
            Check(MsiDatabaseCommit(db),"commit");
        } finally { MsiCloseHandle(db); }
    }
}
