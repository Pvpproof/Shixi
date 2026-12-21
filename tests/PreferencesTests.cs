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
   const string official="https://www.psylovecl.com/shixi/";
   Check(UpdateClient.ValidateBaseUrl(Preferences.OfficialFeed).AbsoluteUri==official,"official update directory");
   Check(Preferences.Read(false).Feed==null,"new preview without an update key");
   var empty=Preferences.Read(); Check(!empty.ReadFailed&&empty.SideDay&&empty.SideSplit==42&&empty.Scene=="auto"&&empty.Motion&&empty.PauseSeconds==6,"new");
   Check(empty.Feed==official&&!File.Exists(path),"a fresh install inherits the official feed without writing");
   empty.Save();Check(File.Exists(path),"create");
   Check(Preferences.Read().Feed==official&&!File.ReadAllText(path).Contains("OfficialFeed"),"persist the effective feed, not the default constant");
   foreach(var original in new[]{"{\"Tray\":true}", "{\"Tray\":true,\"Feed\":null}"}){
     File.WriteAllText(path,original);
     var inherited=Preferences.Read();
     Check(inherited.Tray&&inherited.Feed==official&&!inherited.ReadFailed,"older install with unset feed");
     Check(Preferences.Read(false).Feed==null&&File.ReadAllText(path)==original,"no migration writes or preview fallback");
     inherited.SaveOptions(inherited.Feed,true,true,"night",false,10);
     Check(Preferences.Read().Feed==official,"unrelated settings preserve inherited feed");
   }
   File.WriteAllText(path,"{\"Feed\":\"\",\"Pin\":true}");
   var disabled=Preferences.Read();
   Check(disabled.Feed==""&&disabled.Pin&&!disabled.ReadFailed,"earlier opt-out is not overwritten");
   disabled.SaveOptions(official,true,true);
   Check(Preferences.Read().Feed==official,"restore the official feed");
   disabled.SaveOptions("",false,true);
   var reopened=Preferences.Read();
   Check(reopened.Feed==""&&reopened.Tray,"explicit clear survives restart");
   reopened.SaveOptions(reopened.Feed,false,false,"dawn",true,3);
   Check(Preferences.Read().Feed=="","changing other settings never re-enables updates");
   File.WriteAllText(path,old);
   var orig=Preferences.Read();Check(!orig.ReadFailed&&orig.Pin&&!orig.Tray&&orig.Feed=="https://reserved.example.invalid/updates/"&&orig.SideDay&&orig.SideSplit==42&&orig.Scene=="auto"&&orig.Motion&&orig.PauseSeconds==6,"0.2.0");
   Preferences locked;
   using(var hold=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
       locked=Preferences.Read();Check(locked.ReadFailed,"read lock");
       Reject(()=>orig.SaveOptions("changed",false,true,"night",false,10));
       Check(orig.Pin&&!orig.Tray&&orig.Feed=="https://reserved.example.invalid/updates/"&&orig.Scene=="auto"&&orig.Motion&&orig.PauseSeconds==6,"rollback");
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
   foreach(string scene in new[]{"dawn","day","dusk","night","auto"}){
     saved.SaveOptions(saved.Feed,false,true,scene,false);
     var changed=Preferences.Read();
     Check(changed.Scene==scene&&!changed.Motion&&!changed.ReadFailed,"scene persisted");
     changed.SaveOptions(changed.Feed,true,false);
     var after=Preferences.Read();
     Check(after.Scene==scene&&!after.Motion&&after.Pin&&!after.Tray,"unrelated changes preserve scene");
   }
   foreach(int value in new[]{3,10,6,8,0,-1}){
     saved.SaveOptions(saved.Feed,false,true,"auto",false,value);
     var stored=Preferences.Read();
     int expected=value==3||value==10?value:6;
     Check(stored.PauseSeconds==expected&&!stored.ReadFailed,"voice pause");
     stored.SaveOptions(stored.Feed,true,false);
     Check(Preferences.Read().PauseSeconds==expected,"voice pause not reset");
   }
   string before=File.ReadAllText(path);
   try{saved.SaveOptions("invalid",true,false,"unknown",true);throw new Exception("invalid scene saved");}
   catch(ArgumentException){Check(File.ReadAllText(path)==before&&saved.Scene=="auto"&&!saved.Motion,"rejected scene");}
   File.WriteAllText(path,"{\"Pin\":true,\"Scene\":\"unknown\",\"Motion\":false}");
   var fallback=Preferences.Read();
   Check(!fallback.ReadFailed&&fallback.Scene=="auto"&&!fallback.Motion&&fallback.Pin,"unknown scene fallback");
   File.WriteAllText(path,"{\"Tray\":true,\"Scene\":[],\"Motion\":null,\"PauseSeconds\":\"x\",\"WideBounds\":[20,30,900,500]}");
   fallback=Preferences.Read();
   Check(!fallback.ReadFailed&&fallback.Scene=="auto"&&fallback.Motion&&fallback.PauseSeconds==6&&fallback.Tray&&
       fallback.WideBounds.Length==4&&fallback.WideBounds[2]==900,"bad optional controls preserve other settings");
   foreach(string invalid in new[]{"", "null", "{broken", "{\"Tray\":true,\"SideSplit\":{"}){
     File.WriteAllText(path,invalid);var fail=Preferences.Read();
     Check(fail.ReadFailed&&fail.Feed==null,"malformed preferences do not pick an update source");Reject(()=>fail.Save());
     Check(File.ReadAllText(path)==invalid,"preserved invalid file");
   }
   File.Delete(path);Directory.Delete(home,false);
   Console.WriteLine("PASS isolated preference tests "+passed);
 }
}
