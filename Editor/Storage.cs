using System;
using System.IO;
using System.Text;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace VibeBlueprint
{
    // A document has one writer. A complete staged record survives a failed replacement.
    public sealed class Shelf
    {
        public readonly string root;
        string knownId, knownJson;
        public void Remember(Document d){
            var path=FileFor(d.id);
            knownId=d.id;
            knownJson=File.Exists(path)?File.ReadAllText(path):null;
        }
        public string Pointer => Path.Combine(root,"last.txt");
        public string Folder => Path.Combine(root,"Boards");
        public string FileFor(string id) {
            Item.Require(Guid.TryParseExact(id,"N",out _),"无效的蓝图编号");
            return Path.Combine(Folder,id+".json");
        }
        public Shelf(string dir) {root=dir;}
        public static string DefaultRoot => Path.Combine(Directory.GetParent(Application.dataPath).FullName,"VibeBlueprint");
        public string LastID(){
            if(File.Exists(Pointer)){
                string id=File.ReadAllText(Pointer).Trim();
                if(Guid.TryParseExact(id,"N",out _))return id;
            }
            return All().FirstOrDefault();
        }
        public IEnumerable<string> All() {
            if(!Directory.Exists(Folder))return Array.Empty<string>();
            return Directory.GetFiles(Folder,"*.json*").OrderByDescending(File.GetLastWriteTimeUtc)
                .Select(p=>Path.GetFileName(p).Split('.')[0]).Where(k=>Guid.TryParseExact(k,"N",out _)).Distinct();
        }
        public static void WriteFile(string path,string text){
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp=path+"."+Item.Key()+".temp";
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                byte[] b=new UTF8Encoding(false).GetBytes(text); f.Write(b,0,b.Length); f.Flush(true);
            }
            if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
        }
        public Document Open(string id,out string recovery){
            var file=FileFor(id);
            Document best=null;string choice="";
            foreach(var suffix in new[]{"",".pending",".prev"}){
                if(!File.Exists(file+suffix))continue;
                try {
                    var raw=File.ReadAllText(file+suffix);
                    var d=Document.Parse(raw);
                    if(!raw.Contains("\"extensionData\""))Release.Extra.Capture(d,Release.Extra.Parse(raw));
                    if(d.id==id&&(best==null||d.revision>best.revision)){best=d;choice=suffix;}
                }catch(Exception){ /* Preserve the unparseable original. */ }
            }
            if(best==null)throw new InvalidDataException("没有可用版本，原件已保留。可在磁盘上检查备份。");
            recovery=choice==""?"":choice==".pending"?"找到未完成提交，已作为新副本恢复":"主文件失效，已从上次保存恢复为副本";
            if(recovery!=""){best.id=Item.Key();best.title+=" · 恢复";best.revision=0;}
            return best;
        }
        public string[] Versions(string id){
            var dir=Path.Combine(root,"History",id);
            return Directory.Exists(dir)?Directory.GetFiles(dir,"*.json").OrderByDescending(x=>x).ToArray():Array.Empty<string>();
        }
        // Keep 1.0.0 journal identity for ordinary boards. Only the empty, root-level
        // sample namespace is new; never ignore changes to nodes or real attachments.
        static string Fingerprint(Document d){
            var json=JsonUtility.ToJson(d);
            const string field="\"sampleArt\":\"\",";
            if(string.IsNullOrEmpty(d.sampleArt)){
                int i=json.IndexOf(field,StringComparison.Ordinal);
                if(i>=0)json=json.Remove(i,field.Length);
            }
            return Source.SourceMap.Digest(json);
        }
        string Journal(Document d)=>Path.Combine(root,"Undo",d.id,d.revision.ToString("D10")+".gz");
        public Timeline LoadTimeline(Document d,out string issue){
            issue="";
            var path=Journal(d);
            if(!File.Exists(path))return new Timeline();
            try{
                return Timeline.Load(path,Fingerprint(d));
            }catch(Exception){
                issue="撤销记录不完整或与蓝图版本不同，原文件已保留。可从历史恢复。";return new Timeline();
            }
        }
        public void Save(Document d,bool snapshot=false,Timeline history=null){
            d.Validate();
            var file=FileFor(d.id);
            int before=d.revision;
            if(File.Exists(file)){
                var text=File.ReadAllText(file);
                Item.Require(knownId!=d.id || text==knownJson,"文件被外部修改，请另存副本。");
                var old=Document.Parse(text);
                if(!text.Contains(Document.Format)){
                    var copy=Path.Combine(root,"Before10",d.id+"."+before+".json");
                    if(!File.Exists(copy))WriteFile(copy,text);
                    Item.Require(File.ReadAllText(copy)==text,"升级前副本不一致，请另存。");
                }
                Item.Require(old.revision==before&&old.id==d.id,"磁盘版本已变化，请另存副本。");
            } else Item.Require(before==0,"原文件已移动，请另存副本。");
            if(File.Exists(file+".pending")){
                var previous=Document.Parse(File.ReadAllText(file+".pending"));
                Item.Require(previous.revision<=before,"已有未完成的保存，请重新打开或另存副本。");
            }
            try{
                d.revision++;
                var json=JsonUtility.ToJson(d,true);
                if(history!=null&&(history.UndoCount>0||history.RedoCount>0)){
                    history.Write(Journal(d),Fingerprint(d));
                }
                WriteFile(file+".pending",json);
                if(File.Exists(file))File.Replace(file+".pending",file,file+".prev");else File.Move(file+".pending",file);
                knownId=d.id;knownJson=json;
            }catch{d.revision=before;throw;}
            WriteFile(Pointer,d.id);
            try{
                var dir=Path.GetDirectoryName(Journal(d));
                if(Directory.Exists(dir))foreach(var path in Directory.GetFiles(dir,"*.gz"))
                    if(int.TryParse(Path.GetFileNameWithoutExtension(path),out var rev)&&rev<d.revision-1)File.Delete(path);
            }catch(IOException){}catch(UnauthorizedAccessException){}
            if(snapshot||before==0){
                string dir=Path.Combine(root,"History",d.id);
                WriteFile(Path.Combine(dir,d.revision.ToString("D10")+".json"),JsonUtility.ToJson(d,true));
                // Only expire generated, numbered snapshots inside this document's history.
                foreach(var path in Versions(d.id).Skip(20)){
                    string k=Path.GetFileNameWithoutExtension(path);
                    if(k.Length==10&&k.All(char.IsDigit))File.Delete(path);
                }
            }
        }
    }

    public sealed class Timeline
    {
        readonly List<string> back=new List<string>(),forward=new List<string>();
        // Stored by revision, before the board commit. A different board revision cannot replay it.
        public void Write(string path,string fingerprint){
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tmp=path+"."+Item.Key()+".tmp";
            using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                using(var gz=new GZipStream(stream,System.IO.Compression.CompressionLevel.Fastest,true))
                using(var data=new BinaryWriter(gz,Encoding.UTF8)){
                    data.Write(fingerprint);
                    foreach(var list in new[]{back,forward}){
                        data.Write(list.Count);
                        foreach(string text in list)data.Write(text);
                    }
                }
                stream.Flush(true);
            }
            if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
        }
        public static Timeline Load(string path,string fingerprint){
            var t=new Timeline();
            using(var stream=new GZipStream(File.OpenRead(path),CompressionMode.Decompress))
            using(var r=new BinaryReader(stream,Encoding.UTF8)){
                Item.Require(r.ReadString()==fingerprint,"撤销基线不匹配");
                foreach(var list in new[]{t.back,t.forward}){
                    int count=r.ReadInt32();
                    Item.Require(count>=0&&count<=60,"撤销记录损坏");
                    for(int i=0;i<count;i++)list.Add(r.ReadString());
                }
            }
            return t;
        }
        public int UndoCount=>back.Count;
        public int RedoCount=>forward.Count;
        public void Push(string before){
            if(back.Count==0||back[back.Count-1]!=before)back.Add(before);
            forward.Clear();Trim(back);
        }
        static void Trim(List<string> list){
            long budget=12000000;
            for(int i=list.Count-1;i>=0;i--){
                budget-=list[i].Length;
                if(i<list.Count-1&&(budget<0||list.Count-i>60)){list.RemoveRange(0,i+1);break;}
            }
        }
        public Document Step(Document current,bool redo){
            var src=redo?forward:back;var dst=redo?back:forward;
            if(src.Count==0)return current;
            var d=Document.Parse(src.Last());Item.Require(d.id==current.id,"历史记录不属于本蓝图");src.RemoveAt(src.Count-1);
            dst.Add(JsonUtility.ToJson(current));Trim(dst);d.revision=current.revision;return d;
        }
    }
}
