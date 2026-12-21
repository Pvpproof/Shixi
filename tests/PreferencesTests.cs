// Exercise the real preferences class in a unique directory under build/.
using System;
using System.IO;
using Shixi;

internal static class PreferencesTests {
 static int passed;
 static void Check(bool ok,string why){if(!ok)throw new Exception(why);passed++;}
 static void Reject(Action action){try{action();}catch(IOException){passed++;return;}catch(InvalidOperationException){passed++;return;}throw new Exception("expected failure");}
 public static void Main(){
   string home=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"prefs-"+Guid.NewGuid().ToString("N"));
   Directory.CreateDirectory(home);
   Program.Home=home;
   string path=Path.Combine(home,"preferences.json");
   string old="{\"Tray\":false,\"Pin\":true,\"Feed\":\"https://reserved.example.invalid/updates/\"}";
   var empty=Preferences.Read(); Check(!empty.ReadFailed&&empty.SideDay&&empty.SideSplit==42,"new");
   empty.Save();Check(File.Exists(path),"create");
   File.WriteAllText(path,old);
   var orig=Preferences.Read();Check(!orig.ReadFailed&&orig.Pin&&!orig.Tray&&orig.Feed=="https://reserved.example.invalid/updates/"&&orig.SideDay&&orig.SideSplit==42,"0.2.0");
   Preferences locked;
   using(var hold=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
       locked=Preferences.Read();Check(locked.ReadFailed,"read lock");
       Reject(()=>orig.SaveOptions("changed",false,true));
       Check(orig.Pin&&!orig.Tray&&orig.Feed=="https://reserved.example.invalid/updates/","rollback");
   }
   Reject(()=>locked.Save());
   Reject(()=>locked.SaveOptions("x",true,true));
   Check(File.ReadAllText(path)==old&&locked.Feed==null&&!locked.Tray&&!locked.Pin,"locked source remains");
   string fresh=path+".new";
   if(File.Exists(fresh))File.Delete(fresh);
   Directory.CreateDirectory(fresh);
   Reject(()=>orig.SaveOptions("other",false,true));
   Check(orig.Pin&&!orig.Tray&&orig.Feed=="https://reserved.example.invalid/updates/"&&File.ReadAllText(path)==old,"read-only");
   Directory.Delete(fresh,false);
   orig.SideDay=false;orig.SideSplit=0;orig.TimelineZoom=160;
   orig.SaveOptions("https://example.invalid/test/",false,true);
   var saved=Preferences.Read();
   Check(!saved.ReadFailed&&!saved.Pin&&saved.Tray&&saved.SideSplit==0&&!saved.SideDay&&saved.TimelineZoom==160&&saved.Feed=="https://example.invalid/test/","successful commit");
   Check(!File.ReadAllText(path).Contains("ReadFailed"),"no transient fields");
   foreach(string invalid in new[]{"", "null", "{broken", "{\"Tray\":true,\"SideSplit\":{"}){
     File.WriteAllText(path,invalid);var fail=Preferences.Read();
     Check(fail.ReadFailed,"malformed");Reject(()=>fail.Save());
     Check(File.ReadAllText(path)==invalid,"preserved invalid file");
   }
   File.Delete(path);Directory.Delete(home,false);
   Console.WriteLine("PASS isolated preference tests "+passed);
 }
}
