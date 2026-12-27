using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VibeBlueprint.Source;
using static VibeBlueprint.Item;

namespace VibeBlueprint.Release {
    public sealed class Review {
        public Document board;
        public string summary="",format="",original="",raw="";
        public List<string> warnings=new List<string>();
        public bool blocked;
        public bool CanCopy=>board!=null&&!blocked;
        public string Report=>summary+(warnings.Count==0?"":"\n\n"+string.Join("\n",warnings));
        public Document Copy(){
            Require(CanCopy,"当前内容只读，不能覆盖或升级");
            var d=Clone(board);d.revision=0;d.id=Key();d.title+=" · 导入副本";
            foreach(var j in d.ai.jobs)if(j.state=="active")j.state="paused";
            d.migration=(d.migration+"\n来源 "+original+" · "+format+" · 需在本工程核对来源。导入不继承原写入权限。").Trim();
            d.Validate();return d;
        }
    }

    // Store only unknown properties, addressed by stable item ID where available.
    internal static class Extra {
        public static JObject Parse(string json){
            using(var reader=new JsonTextReader(new StringReader(json)){MaxDepth=72,DateParseHandling=DateParseHandling.None}){
                var value=JObject.Load(reader,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
                Require(!reader.Read(),"JSON 末尾有额外数据");return value;
            }
        }
        static void Visit(JToken current,JToken source,JObject more,string key,bool restore){
            var obj=current as JObject;
            if(obj!=null){
                if(restore&&more[key] is JObject old)
                    foreach(var p in old.Properties().Where(t=>obj.Property(t.Name)==null).ToList())obj[p.Name]=p.Value.DeepClone();
                if(!restore&&source is JObject input){
                    var rest=new JObject();
                    foreach(var p in input.Properties().Where(t=>obj.Property(t.Name)==null&&t.Name!="extensionData"))rest[p.Name]=p.Value.DeepClone();
                    if(rest.HasValues)more[key]=rest;
                }
                foreach(var f in obj.Properties().ToArray()){
                    if(f.Value.Type!=JTokenType.Object&&f.Value.Type!=JTokenType.Array)continue;
                    var origin=(source as JObject)?[f.Name];
                    Visit(f.Value,origin,more,key+"/"+f.Name,restore);
                }
            }else if(current is JArray list){
                var origin=source as JArray;
                for(int i=0;i<list.Count;i++){
                    if(!(list[i] is JObject child))continue;
                    string id=child.Value<string>("id");
                    Visit(child,origin!=null&&i<origin.Count?origin[i]:null,more,key+"/"+(string.IsNullOrEmpty(id)?"#"+i:"@"+Uri.EscapeDataString(id)),restore);
                }
            }
        }
        public static int Capture(Document d,JObject original){
            var extra=new JObject();
            Visit(Parse(JsonUtility.ToJson(d)),original,extra,"",false);
            if(extra.HasValues)d.extensionData=extra.ToString(Formatting.None);
            return extra.Count;
        }
        public static string Emit(Document d){
            var data=Parse(JsonUtility.ToJson(d));data.Remove("extensionData");
            if(!string.IsNullOrEmpty(d.extensionData))Visit(data,null,Parse(d.extensionData),"",true);
            return data.ToString(Formatting.Indented);
        }
    }

    public static partial class Exchange {
        public const string Version="1.0.1";
        const long Limit=160L*1024*1024;
        static readonly Encoding utf=new UTF8Encoding(false,true);
        public static string Digest(byte[] data){
            using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(data)).Replace("-","");
        }
        public static string Json(Document d){d.Validate();return Extra.Emit(d);}
        static IEnumerable<Node> All(Document d)=>d.nodes.Concat(d.templates).Concat(d.trash.Select(x=>x.node));
        static string ImageType(byte[] b){
            if(b.Length>=24&&b.Take(8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))return "png";
            if(b.Length>=4&&b[0]==255&&b[1]==216&&b[2]==255)return "jpeg";
            return "";
        }
        static string ArtPath(string id)=>Path.Combine(UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(Exchange).Assembly).resolvedPath,"Editor","Art",id+".png");
        public static Dictionary<string,byte[]> Images(Document d,List<string> issues){
            var files=new Dictionary<string,byte[]>();
            foreach(var n in All(d)){
                foreach(var b in n.blocks.Where(x=>x.type=="图片")){
                    try{
                        Require(b.text!=null&&b.text.Length<=4*1024*1024,"超出图片大小");
                        var bytes=Convert.FromBase64String(b.text);string ext=ImageType(bytes);
                        Require(ext!="","格式未知");files["assets/"+Digest(bytes)+"."+ext]=bytes;
                    }catch(Exception){issues.Add("图片缺失或不可识别 · "+n.name+" / "+b.id);}
                }
                if(d.HasSampleArt(n)){
                    string path=ArtPath(n.art);
                    if(File.Exists(path))files["assets/art-"+n.art+".png"]=File.ReadAllBytes(path);
                    else issues.Add("缺少内置图 "+n.art);
                }
            }
            return files;
        }
        static void VerifyGraph(Document d){
            Require(d.sheets.Any(s=>s.id==d.current),"找不到当前画布");
            var marks=new Dictionary<string,int>();
            var sheets=d.sheets.ToDictionary(x=>x.id);
            void Walk(string id,int depth){
                Require(depth<=128,"子画布嵌套过深");
                if(marks.TryGetValue(id,out int mark)){Require(mark==2,"子画布循环引用");return;}
                marks[id]=1;
                foreach(var p in sheets[id].places){
                    string child=d.Of(p).child;
                    if(!string.IsNullOrEmpty(child))Walk(child,depth+1);
                }
                marks[id]=2;
            }
            foreach(var s in d.sheets)Walk(s.id,0);
            foreach(var n in All(d))Require(n.rules.level>=0&&n.rules.level<=3,"严格度无效");
        }
        static string Counts(Document d)=>d.sheets.Count+" 张画布 · "+d.nodes.Count+" 个定义 · "+d.sheets.Sum(x=>x.places.Count)+" 处摆放 · "+d.sheets.Sum(x=>x.wires.Count)+" 条连线";
        public static Review ReadJson(string raw){
            var r=new Review{raw=raw};
            var data=Extra.Parse(raw);r.format=data.Value<string>("format")??"旧样本";
            r.original=data.Value<string>("id")??"无编号";
            if(data["format"]!=null&&r.format!=Document.Format&&!new[]{"0.1","0.2","0.3","0.4","0.5"}.Any(x=>r.format=="vibe-blueprint/"+x)){
                r.blocked=true;r.summary="未支持的版本 "+r.format+" · 只读原文，不能降级覆盖";return r;
            }
            var d=data["format"]==null?Legacy.Import(raw):Document.Parse(raw);
            VerifyGraph(d);
            if(data["format"]!=null){
                var preserved=Extra.Capture(d,data);
                if(preserved>0)r.warnings.Add("保留 "+preserved+" 处扩展字段");
                int before=(data["nodes"] as JArray)?.Count??0;
                Require(before==d.nodes.Count,"节点数量不一致");
                if(r.format!=Document.Format)r.warnings.Add("迁移副本 "+r.format+" → "+Document.Format+"，原件保留。");
            }
            int photos=Images(d,r.warnings).Count;
            int missing=All(d).SelectMany(n=>n.anchors).Where(a=>!a.detached&&a.basis.path.StartsWith("Assets/",StringComparison.Ordinal))
                .Count(a=>string.IsNullOrEmpty(a.basis.guid)||string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(a.basis.guid)));
            if(missing!=0)r.warnings.Add(missing+" 处工程来源在当前副本未定位，保留原基线。");
            int orphans=d.ai.questions.Count(q=>!d.sheets.Any(s=>s.id==q.sheet&&(CollabOps.Owner(d,s,q.target)!=null||s.wires.Any(w=>w.id==q.target))));
            if(orphans>0)r.warnings.Add(orphans+" 个问题的目标待重新定位。");
            r.board=d;
            r.summary=d.title+" · "+r.format+" · r"+d.revision+"\n"+Counts(d)+"\n"+photos+" 份可用图片 · "+d.ai.questions.Count+" 个问题 · "+d.ai.jobs.Count+" 个任务\n导入后产生新蓝图，原任务、授权和源码不会自动执行。";
            if(!string.IsNullOrEmpty(d.migration)){
                if(data["format"]==null)r.warnings.Add(d.migration);
                else r.summary+="\n"+d.migration;
            }
            return r;
        }

        static string Text(byte[] b)=>utf.GetString(b).TrimStart('\ufeff');
        static Dictionary<string,byte[]> ReadArchive(string path){
            var files=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);long total=0;
            using(var zip=ZipFile.OpenRead(path)){
                Require(zip.Entries.Count<=4096,"条目数量过多");
                foreach(var entry in zip.Entries){
                    var name=entry.FullName;
                    Require(name=="manifest.json"||name=="blueprint.json"||name=="README.md"||
                        System.Text.RegularExpressions.Regex.IsMatch(name,@"\Aassets/(?:[A-F0-9]{64}|art-(?:cloud|[012]))\.(?:png|jpeg)\z"),"包内含未知路径 "+name);
                    Require(!files.ContainsKey(name)&&entry.Length>=0&&entry.Length<=Limit-total,"重复条目或包过大");
                    total+=entry.Length;
                    var data=new byte[(int)entry.Length];
                    using(var stream=entry.Open()){
                        int pos=0,n;
                        while(pos<data.Length&&(n=stream.Read(data,pos,data.Length-pos))>0)pos+=n;
                        Require(pos==data.Length&&stream.ReadByte()==-1,"压缩内容长度不符 "+name);
                    }
                    files.Add(name,data);
                }
            }
            return files;
        }
        public static Review Read(string path){
            Require(new FileInfo(path).Length<=Limit,"文件超出 160 MiB");
            if(path.EndsWith(".json",StringComparison.OrdinalIgnoreCase))return ReadJson(File.ReadAllText(path,utf));
            var files=ReadArchive(path);
            Require(files.ContainsKey("manifest.json")&&files.ContainsKey("blueprint.json"),"包内缺少清单或蓝图");
            var m=Extra.Parse(Text(files["manifest.json"]));
            Require(m.Value<string>("format")=="vibe-blueprint-bundle/1.0"&&m["files"] is JArray,"未知归档格式");
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var file in m["files"]){
                var name=file.Value<string>("path");
                Require(name!=null&&names.Add(name)&&name!="manifest.json"&&files.TryGetValue(name,out _),"清单条目重复或缺失 "+name);
                Require(file.Value<long>("bytes")==files[name].Length&&file.Value<string>("sha256")==Digest(files[name]),"文件校验失败 "+name);
            }
            Require(files.Count==names.Count+1&&names.Contains("README.md")&&names.Contains("blueprint.json"),"清单与实际内容不一致");
            var r=ReadJson(Text(files["blueprint.json"]));
            if(!r.CanCopy)return r;
            var d=r.board;
            Require(d.id==m.Value<string>("board")&&d.revision==m.Value<int>("revision")&&d.nodes.Count==m.Value<int>("definitions")&&d.sheets.Count==m.Value<int>("sheets")&&d.sheets.Sum(s=>s.places.Count)==m.Value<int>("placements")&&d.sheets.Sum(s=>s.wires.Count)==m.Value<int>("edges"),"对象清单不一致");
            var expected=Images(d,new List<string>());
            foreach(var pair in expected){
                Require(files.ContainsKey(pair.Key),"缺少附件 "+pair.Key);
                if(!pair.Value.SequenceEqual(files[pair.Key])){
                    Require(pair.Key.StartsWith("assets/art-"),"图像内容不符");
                    r.warnings.Add("内置示例图已跨版本，归档保留原图 "+pair.Key);
                }
            }
            // Old bundles included demo textures even in unrelated documents.
            // Their manifest hashes were checked above. Ignore only referenced legacy IDs.
            var legacy=new HashSet<string>(StringComparer.Ordinal);
            if(m.Value<string>("plugin")=="1.0.0"&&string.IsNullOrEmpty(d.sampleArt)){
                foreach(var n in All(d).Where(n=>Document.KnownArt(n.art))){
                    var key="assets/art-"+n.art+".png";
                    if(names.Contains(key))legacy.Add(key);
                }
                if(legacy.Count!=0)r.warnings.Add("已忽略旧版示例配图，保留用户图片和节点数据。");
            }
            Require(expected.Count+legacy.Count==names.Count(x=>x.StartsWith("assets/")),"有孤立的附件");
            r.summary+="\n已校验 "+names.Count+" 份文件。包版本 "+m.Value<string>("plugin")+"  ·  "+m.Value<string>("unity");
            return r;
        }
        public static byte[] Bundle(Document d){
            VerifyGraph(d);var issues=new List<string>();var files=Images(d,issues);
            Require(issues.Count==0,string.Join("\n",issues));
            files.Add("blueprint.json",utf.GetBytes(Json(d)));
            files.Add("README.md",utf.GetBytes(Markdown(d,true)));
            var list=new JArray();
            foreach(var pair in files)list.Add(new JObject{{"path",pair.Key},{"bytes",pair.Value.Length},{"sha256",Digest(pair.Value)}});
            var deps=new JObject();
            foreach(var p in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages().OrderBy(x=>x.name))deps[p.name]=p.version;
            var m=new JObject{{"format","vibe-blueprint-bundle/1.0"},{"plugin",Version},{"schema",d.format},{"board",d.id},{"revision",d.revision},
                {"definitions",d.nodes.Count},{"placements",d.sheets.Sum(x=>x.places.Count)},{"edges",d.sheets.Sum(x=>x.wires.Count)},{"sheets",d.sheets.Count},
                {"unity",Application.unityVersion},{"graphics",SystemInfo.graphicsDeviceType.ToString()},{"dependencies",deps},{"files",list},
                {"scope","蓝图、内嵌图片、阅读稿与来源记录。工程文件、外部链接、授权、撤销栈与写回备份不在包内。"}};
            files.Add("manifest.json",utf.GetBytes(m.ToString(Formatting.Indented)));
            Require(files.Sum(x=>(long)x.Value.Length)<=Limit&&files.Count<=4096,"归档超出 160 MiB 或 4096 项");
            using(var memory=new MemoryStream()){
                using(var zip=new ZipArchive(memory,ZipArchiveMode.Create,true)){
                    foreach(var pair in files){
                        using(var s=zip.CreateEntry(pair.Key,System.IO.Compression.CompressionLevel.Optimal).Open())s.Write(pair.Value,0,pair.Value.Length);
                    }
                }
                return memory.ToArray();
            }
        }
        public static void Write(Document d,string path){
            string full=Path.GetFullPath(path),ext=Path.GetExtension(full).ToLowerInvariant();
            Require(new[]{".json",".md",".zip"}.Contains(ext),"请选择 .json、.md 或 .zip");
            foreach(var folder in new[]{Shelf.DefaultRoot,"Assets","Packages","ProjectSettings","Library"}){
                string root=Path.GetFullPath(folder).TrimEnd('/','\\')+Path.DirectorySeparatorChar;
                Require(!full.StartsWith(root,StringComparison.OrdinalIgnoreCase),"请导出到工程数据目录以外的位置");
            }
            string temp=full+"."+Key()+".tmp";
            try{
                var bytes=ext==".zip"?Bundle(d):utf.GetBytes(ext==".json"?Json(d):Markdown(d));
                Require(bytes.Length<=Limit,"导出文件超过 160 MiB");
                using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes,0,bytes.Length);f.Flush(true);}
                Require(SourceMap.Stamp(temp)==Digest(bytes),"导出文件回读失败");
                if(ext==".zip")Require(Read(temp).CanCopy,"导出包未能重新打开");
                if(ext==".json")Require(ReadJson(Text(bytes)).CanCopy,"导出文件未能重新打开");
                if(File.Exists(full))File.Replace(temp,full,null);else File.Move(temp,full);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }
}
