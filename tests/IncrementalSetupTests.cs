// Same installer code and embedded compact payload, with the registry, shortcut,
// production mutex and network excluded. Every path belongs to this test.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;

namespace Shixi.Setup {
    static partial class Installer {
        static string Hex(Stream stream){
            using(var digest=SHA256.Create())return BitConverter.ToString(digest.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
        static string FileDigest(string path){using(var s=File.OpenRead(path))return Hex(s);}
        static string EntryName(string name){return name==RemoveName?RemoveEntry:name;}
        static void Seed(string archive,string name){
            using(var file=File.OpenRead(archive))
            using(var zip=new ZipArchive(file,ZipArchiveMode.Read))
            using(var input=zip.GetEntry(EntryName(name)).Open())
            using(var output=File.Create(Path.Combine(Root,name)))input.CopyTo(output);
        }
        static void Compare(string target){
            using(var file=File.OpenRead(target))
            using(var zip=new ZipArchive(file,ZipArchiveMode.Read)){
                Require(zip.Entries.Count==Files.Length,"Offline file count.");
                foreach(var name in Files)using(var entry=zip.GetEntry(EntryName(name)).Open()){
                    Require(FileDigest(Path.Combine(Root,name))==Hex(entry),"Different final file: "+name);
                }
            }
            Require(AssemblyName.GetAssemblyName(MainFile).Version==BuildVersion,"Wrong installed version.");
            CheckNoTemp();
        }
        static void CheckNoTemp(){
            Require(!Directory.EnumerateDirectories(Root).Any(),"Unexpected staging directory.");
            Require(!Directory.EnumerateFiles(Root,"*.packed").Any(),"Retained repair data.");
        }
        static void Fails<T>(Action run) where T:Exception{
            try{run();}catch(T){CheckNoTemp();return;}
            throw new Exception("Expected "+typeof(T).Name);
        }
        static void ProgressInstall(Func<string,bool> approve,InstallOffer offer=null){
            int last=-1;
            Install(n=>{Require(n>=last&&n<=100,"Progress outside expected range.");last=n;},approve,null,CancellationToken.None,offer);
            Require(last==100,"Incomplete progress.");
        }
        static InstallOffer Launch(string marker,params string[] args){
            return LaunchDesktop(marker,"1",args);
        }
        static InstallOffer LaunchDesktop(string marker,string choice,params string[] args){
            Environment.SetEnvironmentVariable(InstallOffer.Marker,marker);
            Environment.SetEnvironmentVariable(InstallOffer.DesktopMarker,choice);
            try{return new InstallOffer(args);}
            finally{Require(Environment.GetEnvironmentVariable(InstallOffer.Marker)==null&&
                    Environment.GetEnvironmentVariable(InstallOffer.DesktopMarker)==null,"Launcher marker leaked.");}
        }

        static InstallOffer CheckFreshOffer(ComponentPlan.Index index){
            const string confirmed="/setup-confirmed";
            var manual=Launch(null);
            Require(!manual.Update&&!manual.AutoStart&&manual.Source==new Uri(index.baseUrl).Authority,
                "Fresh installation must disclose its fixed download origin and wait for the button.");
            string size=String.Format("{0:0.#} MiB",index.files.Sum(b=>(long)b.compressed)/1048576.0);
            Require(manual.Detail.Contains(size),"Fresh size was not computed from the compressed ranges.");
            Require(!Launch(null,confirmed).AutoStart&&!Launch("1").AutoStart&&!Launch("true",confirmed).AutoStart,
                "Missing or wrong marker bypassed the install button.");
            Fails<ArgumentException>(()=>Launch("1",confirmed,"https://example.invalid/"));
            Fails<ArgumentException>(()=>Launch("1","/setup-confirmed=1"));
            Require(manual.CreateDesktop&&!manual.AlreadyInstalled,"Fresh install must offer a desktop shortcut by default.");
            Require(!LaunchDesktop("1",null,confirmed).AutoStart&&!LaunchDesktop("1","yes",confirmed).AutoStart,
                "Missing or invalid desktop selection must not skip confirmation.");
            var without=LaunchDesktop("1","0",confirmed);
            Require(without.AutoStart&&!without.CreateDesktop,"Native desktop opt-out not honored.");
            Require(LaunchDesktop(null,"0",confirmed).CreateDesktop,"Stray environment variable changed selection.");
            var first=Launch("1",confirmed);
            Require(first.AutoStart&&first.CreateDesktop&&!first.Update&&first.Source==manual.Source&&first.Detail==manual.Detail,
                "Preconfirmed setup did not use the same fresh install offer.");
            Require(!new InstallOffer(new[]{confirmed}).AutoStart,"Consumed a preconfirmation twice.");
            Fails<OperationCanceledException>(()=>Install(delegate{}));
            using(var cancel=new CancellationTokenSource()){
                int calls=0;
                ComponentPlan.TestFetch=(address,length,offset,count,output,progress,token)=>{
                    Require(address.Authority==manual.Source,"Wrong first-install host.");
                    calls++;cancel.Cancel();token.ThrowIfCancellationRequested();
                };
                Fails<OperationCanceledException>(()=>Install(delegate{},text=>{throw new Exception("Duplicate confirmation.");},null,cancel.Token,manual));
                Require(calls==1&&!Directory.EnumerateFileSystemEntries(Root).Any(),"Cancelled fresh install left files.");
            }
            return first;
        }

        static void CheckRuntimeProbe(){
            const string suffix=@"\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
            const string machine=@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node"+suffix;
            const string user=@"HKEY_CURRENT_USER\Software"+suffix;
            Require(HasRuntime(key=>key==machine?"120.0.1.4":null)&&
                    HasRuntime(key=>key==user?"120.0.1.4":null),"A WebView2 install scope was ignored.");
            Require(!HasRuntime(key=>key==machine?"0.0.0.0":"")&&!HasRuntime(key=>null)&&
                    !HasRuntime(key=>"invalid"),"Missing or invalid WebView2 runtime accepted.");
            Require(HasRuntime(key=>{if(key==machine)throw new UnauthorizedAccessException();return "0.0.0.1";}),
                "Could not read the other scope when a registry key was inaccessible.");
        }

        static ComponentPlan.Index LoadIndex(){
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("reuse.json"))
            using(var reader=new StreamReader(stream))return new JavaScriptSerializer().Deserialize<ComponentPlan.Index>(reader.ReadToEnd());
        }
        static void Clean(){
            // Fixture is a new GUID directory under the isolated test build.
            if(Directory.Exists(Root))foreach(var name in Files.Concat(new[]{"keep.txt"}))File.Delete(Path.Combine(Root,name));
            foreach(var name in new[]{"preferences.json","planner.sqlite3"})File.Delete(Path.Combine(Fixture,name));
            if(Directory.Exists(Root))Directory.Delete(Root,false);
            if(Directory.Exists(Fixture))Directory.Delete(Fixture,false);
        }
        static int Exercise(string[] args){
            if(args.Length!=1&&args.Length!=3)throw new ArgumentException("Target ZIP, optional previous ZIP and authentic full source EXE.");
            string target=args[0],old=args.Length==1?target:args[1],anchor=args.Length==3?args[2]:null;
            var index=LoadIndex();
            var model=index.files.Single(b=>b.name=="model.int8.onnx");
            var small=index.files.Where(b=>b.size<1024*1024).OrderBy(b=>b.name=="tokens.txt"?0:1).First();
            if(anchor!=null)Require(new FileInfo(anchor).Length==index.size&&FileDigest(anchor)==index.sha256,"Wrong repair source.");
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("package.zip"))
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)){
                Require(zip.GetEntry(model.name)==null,"Model included in compact package.");
                Require(zip.Entries.Count+index.files.Length==Files.Length,"Unexpected compact entry count.");
                foreach(var b in index.files)Require(zip.GetEntry(b.name)==null,"Redundant component.");
            }
            Directory.CreateDirectory(Root);
            try{
                int calls=0;
                CheckRuntimeProbe();
                var fresh=CheckFreshOffer(index);
                ComponentPlan.TestFetch=delegate{throw new Exception("Unexpected repair request.");};
                Seed(old,RemoveName);
                var partial=Launch("1","/setup-confirmed");
                Require(partial.Update&&!partial.AutoStart&&!partial.AlreadyInstalled&&partial.Source==null,"Missing app EXE converted an update to a fresh install.");
                foreach(string name in Files)Seed(old,name);
                var update=Launch("1","/setup-confirmed");
                Require(update.Update&&!update.AutoStart&&update.Source==null,"Preconfirmed update started automatically.");
                Fails<InvalidOperationException>(()=>ProgressInstall(null,fresh));
                Console.WriteLine("PASS offline WebView2 probe, fresh download disclosure, single-use handoff, cancellation and stale-state guard");
                string database=Path.Combine(Fixture,"planner.sqlite3"),prefs=Path.Combine(Fixture,"preferences.json"),other=Path.Combine(Root,"keep.txt");
                File.WriteAllText(database,"private");File.WriteAllText(prefs,"prefs");File.WriteAllText(other,"other");
                var oldVersion=AssemblyName.GetAssemblyName(MainFile).Version;
                Require(update.AlreadyInstalled==(oldVersion==BuildVersion),"Incorrect open/upgrade choice for the installed version.");
                var previous=Files.ToDictionary(name=>name,name=>FileDigest(Path.Combine(Root,name)));
                Action preserved=()=>{
                    foreach(var pair in previous)
                        Require(FileDigest(Path.Combine(Root,pair.Key))==pair.Value,"Changed before commit: "+pair.Key);
                };
                string path=Path.Combine(Root,model.name),tiny=Path.Combine(Root,small.name);
                var stamp=new DateTime(2007,1,2,3,4,6,DateTimeKind.Utc);
                File.SetLastWriteTimeUtc(path,stamp);
                using(Reserve())Fails<InvalidOperationException>(()=>Install(delegate{}));
                using(var cancel=new CancellationTokenSource()){
                    Fails<OperationCanceledException>(()=>Install(n=>{if(n>=12)cancel.Cancel();},null,null,cancel.Token));
                }
                preserved();
                Fails<IOException>(()=>Install(n=>{if(n==99)throw new IOException("Interrupted after replacements.");}));
                preserved();
                // Holding the model read-only prevents any replace or write during upgrade.
                using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))ProgressInstall(null,update);
                Require(File.GetLastWriteTimeUtc(path)==stamp,"Unchanged model was rewritten.");
                Require(Launch(null).AlreadyInstalled,"Same version should offer Open and Repair, not another update.");
                Compare(target);
                Console.WriteLine("PASS incremental {0} -> {1}, same 14 files as offline ZIP, no network, unchanged model, cancellation and rollback",
                    oldVersion.ToString(3),BuildVersion.ToString(3));

                // Same length, different content: length alone must not permit reuse.
                var bytes=File.ReadAllBytes(tiny);bytes[0]^=1;File.WriteAllBytes(tiny,bytes);
                string bad=FileDigest(tiny);
                bool prompt=false;
                Fails<OperationCanceledException>(()=>Install(delegate{},text=>{
                    prompt=true;
                    Require(text.Contains(new Uri(index.baseUrl).Authority)&&text.Contains("1 个组件")&&!text.Contains("包括离线语音模型"),"Wrong consent message.");
                    return false;
                },null,CancellationToken.None,update));
                Require(prompt&&FileDigest(tiny)==bad,"Decline changed the installation.");
                ComponentPlan.TestFetch=(url,length,offset,count,output,progress,token)=>{
                    Require(offset==small.offset&&count==small.compressed,"Unrequested range.");
                    output.Write(new byte[count],0,count);
                };
                Fails<InvalidDataException>(()=>Install(delegate{},s=>true));
                Require(FileDigest(tiny)==bad,"Corrupt transfer was committed.");
                using(var cancel=new CancellationTokenSource()){
                    ComponentPlan.TestFetch=(url,length,offset,count,output,progress,token)=>{
                        output.WriteByte(1);cancel.Cancel();token.ThrowIfCancellationRequested();
                    };
                    Fails<OperationCanceledException>(()=>Install(delegate{},s=>true,null,cancel.Token));
                }
                Require(FileDigest(tiny)==bad&&File.GetLastWriteTimeUtc(path)==stamp,"Cancellation touched components.");
                Console.WriteLine("PASS repair consent, same-size corruption, wrong digest, interrupted download and cleanup");
                if(anchor!=null){
                    // Real, immutable published bytes, read locally instead of issuing HTTP requests.
                    var requested=new List<string>();
                    ComponentPlan.TestFetch=(url,length,offset,count,output,progress,token)=>{
                        Require(url==new Uri(new Uri(index.baseUrl),"ShixiSetup-"+index.version+".exe")&&length==index.size,"Wrong repair object.");
                        var entry=index.files.Single(b=>b.offset==offset&&b.compressed==count);
                        requested.Add(entry.name);calls++;
                        using(var data=File.OpenRead(anchor)){
                            data.Position=offset;
                            var buffer=new byte[65536];int done=0;
                            while(done<count){
                                token.ThrowIfCancellationRequested();
                                int n=data.Read(buffer,0,Math.Min(count-done,buffer.Length));
                                if(n==0)throw new EndOfStreamException();
                                output.Write(buffer,0,n);done+=n;progress(done);
                            }
                        }
                    };
                    ProgressInstall(s=>true);
                    Require(calls==1&&requested.Single()==small.name&&File.GetLastWriteTimeUtc(path)==stamp,"Repaired unrelated files.");
                    Compare(target);
                    Console.WriteLine("PASS only {0} repaired, {1} bytes, model untouched",small.name,small.compressed);
                    File.Delete(path);
                    Fails<OperationCanceledException>(()=>Install(delegate{},text=>{
                        Require(text.Contains("包括离线语音模型"),"Missing model not disclosed.");return false;
                    }));
                    Require(!File.Exists(path)&&calls==1,"Missing model downloaded without consent.");
                    ProgressInstall(s=>true);
                    Require(calls==2&&requested.Last()==model.name,"Unexpected model repair ranges.");
                    Compare(target);
                    Console.WriteLine("PASS model repaired from exactly {0} compressed bytes after approval",model.compressed);
                    // A new device gets all and only the missing components, never app code from the base version.
                    Uninstall();
                    File.Delete(other);
                    requested.Clear();
                    Fails<InvalidOperationException>(()=>ProgressInstall(null,update));
                    ProgressInstall(text=>{throw new Exception("Unexpected second download prompt.");},fresh);
                    Require(requested.Count==index.files.Length&&requested.Distinct().Count()==requested.Count,"Duplicate fresh repair requests.");
                    Compare(target);
                    Console.WriteLine("PASS fresh compact installation using {0} approved ranges",requested.Count);
                }
                Require(File.ReadAllText(prefs)=="prefs"&&File.ReadAllText(database)=="private","User data changed.");
                Uninstall();
                return 0;
            }finally{Clean();}
        }
    }
}
