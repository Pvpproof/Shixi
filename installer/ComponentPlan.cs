// The small setup is authenticated as a whole by the existing signed updater.
// Its index names only fixed dependencies, never a user file or a path supplied by a server.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

#if PREVIEW || INSTALL_TEST
[assembly: AssemblyDescription("Shixi test setup")]
#else
[assembly: AssemblyDescription("Shixi incremental setup")]
#endif
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace Shixi.Setup {
    internal sealed class ComponentPlan : IDisposable {
        internal sealed class Block {
            public string name { get; set; }
            public int size { get; set; }
            public int compressed { get; set; }
            public long offset { get; set; }
            public string sha256 { get; set; }
            public string packedSha256 { get; set; }
        }

        internal sealed class Index {
            public string version { get; set; }
            public string baseUrl { get; set; }
            public int size { get; set; }
            public string sha256 { get; set; }
            public Block[] files { get; set; }
        }

        static readonly string[] Reusable={
            "model.int8.onnx","tokens.txt","VoiceNotices.txt","sherpa-onnx.dll",
            "sherpa-onnx-c-api.dll","onnxruntime.dll","Microsoft.Web.WebView2.Core.dll",
            "Microsoft.Web.WebView2.WinForms.dll","WebView2Loader.dll","LICENSE.txt"
        };
        const int Limit=256*1024*1024;
        const string BadIndex="增量更新信息有误，请使用完整安装包。";
        readonly List<FileStream> keepOpen=new List<FileStream>();
        readonly List<Block> missing=new List<Block>();
        internal readonly string[] Embedded;
        internal readonly string[] Replaced;
        internal readonly string RepairPrompt;
        readonly Uri source;
        readonly int packageSize;
        readonly int repairSize;

        static bool DigestValid(string value){
            return value!=null&&Regex.IsMatch(value,@"\A[0-9a-f]{64}\z");
        }
        static string Digest(Stream file){
            file.Position=0;
            using(var sha=SHA256.Create()){
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","").ToLowerInvariant();
            }
        }
        static Index ReadIndex(){
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("reuse.json")){
                if(stream==null||stream.Length>32768)throw new InvalidDataException(BadIndex);
                using(var reader=new StreamReader(stream,new UTF8Encoding(false,true))){
                    var json=new JavaScriptSerializer{MaxJsonLength=32768,RecursionLimit=6};
                    return json.Deserialize<Index>(reader.ReadToEnd());
                }
            }
        }
        // Prevent in-place modification and replacement of a checked file during commit.
        bool Preserve(string path,Block block){
            if(!File.Exists(path))return false;
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("不支持链接文件，请核对安装目录。");
            var handle=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,FileOptions.SequentialScan);
            bool kept=false;
            try{
                if(handle.Length!=block.size||Digest(handle)!=block.sha256)return false;
                keepOpen.Add(handle);
                kept=true;
                return true;
            }finally{if(!kept)handle.Dispose();}
        }
        internal ComponentPlan(string root,string[] files,CancellationToken token){
            var index=ReadIndex();
            Version version;
            if(index==null||index.files==null||index.files.Length==0||index.files.Length>Reusable.Length||
                index.size<=0||index.size>Limit||!DigestValid(index.sha256)||
                !Version.TryParse(index.version,out version)||version.Build<0||version.Revision!=-1||
                version.ToString(3)!=index.version||version>=Assembly.GetExecutingAssembly().GetName().Version)
                throw new InvalidDataException(BadIndex);
            source=new Uri(Shixi.UpdateClient.ValidateBaseUrl(index.baseUrl),"ShixiSetup-"+index.version+".exe");
            packageSize=index.size;
            var embedded=new HashSet<string>(files,StringComparer.Ordinal);
            var replace=new HashSet<string>(files,StringComparer.Ordinal);
            long end=0,total=0;
            try{
                foreach(var b in index.files.OrderBy(x=>x==null?-1:x.offset)){
                    token.ThrowIfCancellationRequested();
                    if(b==null||!Reusable.Contains(b.name)||!embedded.Remove(b.name)||
                        b.offset<end||b.compressed<=0||b.offset>packageSize-b.compressed||
                        b.size<=0||b.size>Limit||!DigestValid(b.sha256)||!DigestValid(b.packedSha256))
                        throw new InvalidDataException(BadIndex);
                    end=b.offset+b.compressed;
                    total+=b.size;
                    if(total>Limit)throw new InvalidDataException(BadIndex);
                    if(Preserve(Path.Combine(root,b.name),b))replace.Remove(b.name);
                    else missing.Add(b);
                }
                Embedded=files.Where(embedded.Contains).ToArray();
                Replaced=files.Where(replace.Contains).ToArray();
                repairSize=missing.Sum(b=>b.compressed);
                if(repairSize>0){
                    string size=repairSize<1048576?Math.Ceiling(repairSize/1024.0)+" KiB":(repairSize/1048576.0).ToString("F1")+" MiB";
                    string model=missing.Any(b=>b.name=="model.int8.onnx")?"，包括离线语音模型":"";
                    RepairPrompt=String.Format("还需要补齐 {0} 个组件{1}。是否从 {2} 下载 {3}？\n\n只下载缺失或校验不符的组件。选择“否”会停止安装，也可以改用完整离线安装包。",missing.Count,model,source.Authority,size);
                }
            }catch{Dispose();throw;}
        }
#if INSTALL_TEST
        internal static Action<Uri,long,long,int,Stream,Action<int>,CancellationToken> TestFetch;
#endif
        internal void Repair(string stage,CancellationToken token,Action<int> report){
            if(repairSize==0)return;
            int received=0;
            var buffer=new byte[131072];
            foreach(var b in missing){
                token.ThrowIfCancellationRequested();
                string path=Path.Combine(stage,b.name);
                using(var packed=new FileStream(path+".packed",FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,131072,FileOptions.DeleteOnClose)){
                    Action<int> progress=n=>report(12+(int)((received+(long)n)*64/repairSize));
#if INSTALL_TEST
                    if(TestFetch==null)throw new InvalidOperationException("Missing offline test source");
                    TestFetch(source,packageSize,b.offset,b.compressed,packed,progress,token);
#else
                    RepairSource.Fetch(source,packageSize,b.offset,b.compressed,packed,progress,token);
#endif
                    token.ThrowIfCancellationRequested();
                    if(packed.Length!=b.compressed||Digest(packed)!=b.packedSha256)
                        throw new InvalidDataException("组件下载不完整或校验失败，未更改已安装文件。");
                    packed.Position=0;
                    using(var input=new DeflateStream(packed,CompressionMode.Decompress,true))
                    using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
                        int n;
                        while((n=input.Read(buffer,0,buffer.Length))>0){
                            token.ThrowIfCancellationRequested();
                            if(output.Length+n>b.size)throw new InvalidDataException("组件大小异常。");
                            output.Write(buffer,0,n);
                        }
                        output.Flush(true);
                        if(output.Length!=b.size||Digest(output)!=b.sha256)
                            throw new InvalidDataException("组件解压校验失败，未更改已安装文件。");
                    }
                }
                received+=b.compressed;
            }
        }
        public void Dispose(){
            foreach(var file in keepOpen)file.Dispose();
            keepOpen.Clear();
        }
    }
}
