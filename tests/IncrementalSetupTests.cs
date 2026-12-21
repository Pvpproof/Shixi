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
        static void ProgressInstall(Func<string,bool> approve){
            int last=-1;
            Install(n=>{Require(n>=last&&n<=100,"Progress outside expected range.");last=n;},approve);
            Require(last==100,"Incomplete progress.");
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
                ComponentPlan.TestFetch=delegate{throw new Exception("Unexpected repair request.");};
                foreach(string name in Files)Seed(old,name);
                string database=Path.Combine(Fixture,"planner.sqlite3"),prefs=Path.Combine(Fixture,"preferences.json"),other=Path.Combine(Root,"keep.txt");
                File.WriteAllText(database,"private");File.WriteAllText(prefs,"prefs");File.WriteAllText(other,"other");
                var oldVersion=AssemblyName.GetAssemblyName(MainFile).Version;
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
                using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))ProgressInstall(null);
                Require(File.GetLastWriteTimeUtc(path)==stamp,"Unchanged model was rewritten.");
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
                }));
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
                    ProgressInstall(s=>true);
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
