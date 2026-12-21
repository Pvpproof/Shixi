// Exercise the real preferences class in a unique directory under build/.
using System;
using System.IO;
using System.Threading;
using Shixi;

internal static class PreferencesTests {
 static int passed;
 static void Check(bool ok,string why){if(!ok)throw new Exception(why);passed++;}
 static void Reject(Action action){try{action();}catch(IOException){passed++;return;}catch(InvalidOperationException){passed++;return;}throw new Exception("expected failure");}
 static void AutomaticChecks(string path){
   const string official=Preferences.OfficialFeed,custom="https://example.invalid/shixi/";
   var day=new DateTime(2026,12,31,23,59,58,DateTimeKind.Local);
   Func<DateTime> now=()=>day;
   int requests=0;
   bool reserved=false,fail=false;
   Func<UpdateOffer> probe=delegate{
     requests++;
     reserved=Preferences.Read().LastAutoUpdateDay==day.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
     if(fail)throw new IOException("simulated network error");
     return new UpdateOffer("0.2.8","test",10,"test");
   };
   Func<Preferences,AutomaticUpdates> session=p=>new AutomaticUpdates(p,"synthetic",probe,now);
   File.WriteAllText(path,"{\"Feed\":null,\"Tray\":true}");
   var prefs=Preferences.Read();
   Check(prefs.AutoUpdate&&prefs.Feed==official&&prefs.Tray,"upgrade defaults");
   Check(new AutomaticUpdates(prefs,"",probe,now).CheckAsync().Result==null&&requests==0,"no key");
   Check(requests==0&&Preferences.Read().LastAutoUpdateDay==null,"unsupported checks do not reserve a day");
   foreach(string feed in new[]{custom,official+"other/",""}){
     prefs.SaveOptions(feed,true,true);
     Check(session(Preferences.Read()).CheckAsync().Result==null&&requests==0,"only exact official source");
   }
   prefs.SaveOptions(official,true,true,autoUpdate:false);
   prefs.SaveOptions(official,false,true,"day",false,10);
   prefs=Preferences.Read();
   Check(!prefs.AutoUpdate&&session(prefs).CheckAsync().Result==null&&requests==0,"persisted opt-out");
   Directory.CreateDirectory(path+".new");
   Reject(()=>prefs.SaveOptions(custom,true,false,autoUpdate:true));
   Check(!prefs.AutoUpdate&&prefs.Feed==official&&prefs.Tray&&!prefs.Pin,"failed options rollback");
   Directory.Delete(path+".new");
   prefs.SaveOptions(official,false,true,autoUpdate:true);
   var auto=session(prefs);
#if PREVIEW || SMOKE
   Check(!auto.Enabled&&auto.CheckAsync().Result==null&&requests==0,"no automatic requests in non-production builds");
#else
   Check(auto.Enabled&&auto.CheckAsync().Result=="0.2.8"&&requests==1&&reserved,"reserve before requesting");
   Check(auto.CheckAsync().Result==null&&session(Preferences.Read()).CheckAsync().Result==null&&requests==1,"same day, restart");
   day=day.AddSeconds(5);fail=true;reserved=false;
   Check(auto.CheckAsync().Result==null&&requests==2&&reserved,"local midnight and silent failure");
   Check(session(Preferences.Read()).CheckAsync().Result==null&&requests==2,"no retry on restart after failure");
   day=day.AddDays(1);fail=false;
   Directory.CreateDirectory(path+".new");
   Check(auto.CheckAsync().Result==null&&requests==2&&prefs.LastAutoUpdateDay=="2027-01-01","no request on reservation failure");
   Directory.Delete(path+".new");
   auto=session(Preferences.Read());
   auto.DeferToday();
   Check(auto.CheckAsync().Result==null&&requests==2,"manual check or preference change takes priority");
   Check(session(Preferences.Read()).CheckAsync().Result=="0.2.8"&&requests==3,"restoring the official source defers until next launch");
   day=day.AddDays(1);
   Check(auto.CheckAsync().Result=="0.2.8"&&requests==4,"resume next day");
   foreach(string action in new[]{"defer","reload","midnight","disable"}){
     day=day.AddDays(1);
     prefs=Preferences.Read();
     using(var entered=new ManualResetEventSlim())
     using(var resume=new ManualResetEventSlim()){
       auto=new AutomaticUpdates(prefs,"synthetic",delegate{
         entered.Set();
         if(!resume.Wait(5000))throw new TimeoutException();
         return new UpdateOffer("0.2.8","",10,"test");
       },now);
       var running=auto.CheckAsync();
       Check(entered.Wait(3000)&&!running.IsCompleted,"probe must not block the caller");
       Check(auto.CheckAsync().Result==null,"no second automatic request during a check");
       if(action=="defer")auto.DeferToday();
       if(action=="reload")auto.Invalidate();
       if(action=="midnight")day=day.AddDays(1);
       if(action=="disable")prefs.SaveOptions(official,false,false,autoUpdate:false);
       resume.Set();
       Check(running.Result==null,"stale offer after "+action);
     }
   }
#endif
   File.WriteAllText(path,"{\"AutoUpdate\":\"bad\"}");
   Check(!Preferences.Read().AutoUpdate,"invalid opt-out fails closed");
   File.WriteAllText(path,"{broken");
   prefs=Preferences.Read();prefs.AutoUpdate=true;prefs.Feed=official;
   Check(!session(prefs).Enabled&&File.ReadAllText(path)=="{broken","read failures stay offline");
 }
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
   AutomaticChecks(path);
   File.Delete(path);Directory.Delete(home,false);
   Console.WriteLine("PASS isolated preference tests "+passed);
 }
}
