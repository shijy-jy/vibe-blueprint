using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace VibeBlueprint.Source
{
    internal static class Program {
        public static int Main(string[] args) {
            // Use the compiler shipped with this installation of the Editor. No project assemblies are loaded.
            AssemblyLoadContext.Default.Resolving+=(ctx,id)=>id.Name=="Microsoft.CodeAnalysis"||id.Name=="Microsoft.CodeAnalysis.CSharp"
                ?ctx.LoadFromAssemblyPath(Path.Combine(args[0],id.Name+".dll")):null;
            try {
                var options=new JsonSerializerOptions { IncludeFields=true, MaxDepth=32,
                    Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
                var req=JsonSerializer.Deserialize<IndexRequest>(File.ReadAllText(args[1]),options);
                var index=new Indexer(req,args[2]);
                index.Build();
                using(var s=File.Create(args[2]+".tmp"))JsonSerializer.Serialize(s,index.db,options);
                File.Move(args[2]+".tmp",args[2],true);
                return 0;
            } catch(Exception ex) {
                File.WriteAllText(args[2]+".error",ex.GetType().Name+" · "+ex.TargetSite?.Name+" · "+ex.Message.Split('\n')[0].Substring(0,Math.Min(180,ex.Message.Split('\n')[0].Length)));
                return 1;
            }
        }
    }
    internal partial class Indexer {
        readonly IndexRequest req;
        public readonly Catalog db;
        readonly string output;
        readonly Dictionary<string,Unit> inventory=new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,int> byPath=new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<int,List<int>> members=new();
        readonly List<int[]> offsets=new();
        readonly Dictionary<int,List<int>> deps=new();
        readonly Dictionary<int,List<int>> reverse=new();
        static readonly Regex ext=new(@"\.(cs|shader|compute|cginc|hlsli?)$",RegexOptions.IgnoreCase);
        public Indexer(IndexRequest r,string path) {
            req=r;output=path;
            db=new Catalog{folder=r.folder,platform=r.platform,keywords=r.keywords,ticket=r.ticket,date=DateTime.UtcNow.ToString("o")};
            foreach(var u in r.units)inventory[u.path]=u;
        }
        void Progress(string value) {
            try { File.WriteAllText(output+".step",value); } catch(IOException) {}
        }
        static string Hash(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        static string Norm(string path)=>path.Replace('\\','/');
        static bool CS(string path)=>path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase);
        int Line(int f,int pos) {
            int i=Array.BinarySearch(offsets[f],pos);
            return i<0?~i:i+1;
        }
        Part Add(int f,int a,int b,string kind,string name,string key="",string signature="") {
            var z=db.files[f];
            var p=new Part{id=db.parts.Count,file=f,start=a,length=b-a,line=Line(f,a),last=Line(f,Math.Max(a,b-1)),name=name,kind=kind,
                signature=signature,key=key==""?kind+" "+name:key,hash=Hash(z.raw.Substring(a,b-a))};
            p.column=a-offsets[f][p.line-1]+1;
            members[f].Add(p.id);
            db.parts.Add(p);
            return p;
        }
        Use Link(Part p,int pos,int len,string name,string kind,string when="") {
            var u=new Use{start=pos,line=Line(p.file,pos),length=len,kind=kind,name=name,condition=when};
            p.links.Add(u);return u;
        }
        int Read(Unit u,bool outside) {
            if(byPath.TryGetValue(u.path,out int found))return found;
            int f=db.files.Count;byPath[u.path]=f;
            var file=new SourceFile{path=u.path,guid=u.guid,outside=outside};
            members[f]=new();deps[f]=new();reverse[f]=new();db.files.Add(file);
            try {
                var before=new FileInfo(u.disk);
                file.ticks=before.LastWriteTimeUtc.Ticks;
                file.bytes=before.Length;
                byte[] bytes=File.ReadAllBytes(u.disk);
                file.stamp=Convert.ToHexString(SHA256.HashData(bytes));
                using var sr=new StreamReader(new MemoryStream(bytes),new UTF8Encoding(false,true),true);
                file.raw=sr.ReadToEnd();file.encoding=sr.CurrentEncoding.WebName;
                if(bytes.Length>=3&&bytes[0]==239&&bytes[1]==187&&bytes[2]==191)file.encoding+=" BOM";
                if(new FileInfo(u.disk).LastWriteTimeUtc.Ticks!=file.ticks)file.issue="扫描时文件变化，需复扫";
                if(string.IsNullOrEmpty(file.guid)&&File.Exists(u.disk+".meta"))
                    file.guid=File.ReadLines(u.disk+".meta").FirstOrDefault(x=>x.StartsWith("guid:"))?.Substring(5).Trim()??"";
            } catch(Exception e) {file.issue="读取失败，保持未知 · "+e.GetType().Name;}
            var lines=new List<int>{0};
            for(int i=0;i<file.raw.Length;++i)if(file.raw[i]=='\n'||(file.raw[i]=='\r'&&(i+1==file.raw.Length||file.raw[i+1]!='\n')))lines.Add(i+1);
            offsets.Add(lines.ToArray());
            var p=Add(f,0,file.raw.Length,"文件",Path.GetFileName(u.path),"file",u.path);p.issue=file.issue;
            return f;
        }
        void BuildVersions() {
            // Per-root reachable versions, not a single global "everything changed" stamp.
            for(int f=0;f<db.files.Count;f++) {
                var group=new HashSet<int>();
                var work=new Stack<int>();work.Push(f);
                while(work.Count>0) {
                    var k=work.Pop();if(!group.Add(k))continue;
                    foreach(var d in deps[k]) work.Push(d);
                }
                group.Remove(f);
                var doc=db.files[f];
                doc.dependencies=Hash(req.platform+"|"+(CS(doc.path)?doc.scope:req.keywords)+"|"+
                    string.Join("|",group.Select(x=>db.files[x].path+"="+db.files[x].stamp).OrderBy(x=>x,StringComparer.Ordinal)));
                foreach(var id in members[f]) {
                    var p=db.parts[id];
                    p.dependency=Hash(doc.dependencies+"|"+p.condition+"|"+p.context+"|"+string.Join(";",p.links.Select(l=>
                        l.name+"="+l.reason+":"+string.Join(",",l.ids.Select(k=>db.parts[k].key+"/"+db.parts[k].hash)))));
                }
            }
        }
        public void Build() {
            var files=req.units.Where(u=>ext.IsMatch(u.path)&&u.path.StartsWith(req.folder+"/",StringComparison.OrdinalIgnoreCase)).OrderBy(u=>u.path).ToList();
            int i=0;
            foreach(var u in files) {
                if(i++%16==0)Progress("读取 "+i+" / "+files.Count);
                Read(u,false);
            }
            Progress("Shader · 包含关系与变体");
            for(int f=0;f<db.files.Count;f++){
                if(f%16==0)Progress("着色器与依赖 "+(f+1)+" / "+db.files.Count);
                if(!CS(db.files[f].path))Shader(f);
            }
            Progress("整理 Include 与调用点");ResolveShader();
            Roslyn();
            Progress("复核来源版本");BuildVersions();
        }
    }
}
