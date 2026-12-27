using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEditor;
using VibeBlueprint.Source;
using static VibeBlueprint.Item;

namespace VibeBlueprint.Managed {
    [Serializable] public sealed class Target {
        public string path,kind,before,after,format;
        public string State(){
            Files.Check(path);
            var now=Files.State(path);
            return now==before?(now==after?"未变":"原版"):now==after?"任务版":now==Files.None?"缺失":"外部修改";
        }
        public bool Protected=>State()=="缺失"||State()=="外部修改";
    }
    [Serializable] public sealed class Progress05 {
        public string stage="已备份",imported="待检查",compiled="待检查",indexed="待检查",last="",error="";
        public bool rollback,finished;
        public int written;
        public List<int> selection=new List<int>();
    }
    [Serializable] public sealed class Receipt {
        public string id,project,branch,folder,board,node,purpose,actor,when,keywords,seal,summary;
        public List<Target> files=new List<Target>();
        [NonSerialized] public Progress05 progress=new Progress05();
        public const string Root="VibeBlueprint/Recovery05",Config="VibeBlueprint/strictness.json";
        public string Dir=>Root+"/"+Guid.ParseExact(id,"N").ToString("N");
        public string Image(int i,bool after)=>Dir+"/"+i.ToString("D3")+(after?".new":".old");
        string Serialize()=>JsonUtility.ToJson(this,true);
        public void Save(){
            Files.Check(Dir);progress.last=CollabOps.Now();Shelf.WriteFile(Dir+"/progress.json",JsonUtility.ToJson(progress,true));
        }
        public static IEnumerable<string> List(){
            Files.Check(Root);
            if(!Directory.Exists(Root))return Enumerable.Empty<string>();
            return Directory.GetDirectories(Root).Where(x=>Guid.TryParseExact(Path.GetFileName(x),"N",out _))
                .OrderByDescending(Directory.GetCreationTimeUtc).Select(x=>Path.GetFileName(x));
        }
        static void Validate(Receipt r,string id){
            Require(r!=null&&id==r.id&&r.project==SourceAccess.Project&&r.files.Count>0,"清单损坏或工程不同");
            Files.Check(r.folder);
            Require(r.folder.StartsWith("Assets/")&&r.files.Select(t=>t.path.ToUpperInvariant()).Distinct().Count()==r.files.Count,"范围或路径异常");
            foreach(var t in r.files){
                Files.Check(t.path);
                string path=t.path.EndsWith(".meta")?t.path.Substring(0,t.path.Length-5):t.path;
                Require(t.path==Files.Board(r.board)||t.path==Config||path.StartsWith(r.folder+"/",StringComparison.Ordinal)&&Scan.Supported(path),"越界目标 "+path);
            }
        }
        public static Receipt Open(string id){
            var dir=Root+"/"+Guid.ParseExact(id,"N").ToString("N");
            Files.Check(dir);
            Receipt r=null;
            foreach(string key in new[]{"manifest","duplicate"}){
                string file=dir+"/"+key+".json";
                if(Files.State(file)!=File.ReadAllText(dir+"/manifest.sha256").Trim())continue;
                r=JsonUtility.FromJson<Receipt>(File.ReadAllText(file));break;
            }
            Validate(r,id);
            try{r.progress=JsonUtility.FromJson<Progress05>(File.ReadAllText(dir+"/progress.json"));}catch(Exception){r.progress=null;}
            if(r.progress==null||string.IsNullOrEmpty(r.progress.last))r.progress=new Progress05{stage="进度中断，请按磁盘状态核实"};
            return r;
        }
        void Include(string path,string kind,string expected,byte[] after,string format){
            int i=files.Count;Files.Check(path);
            Require(Files.State(path)==expected,"备份前已变化 "+path);
            if(expected!=Files.None)Files.Save(Image(i,false),File.ReadAllBytes(path));
            if(after!=null)Files.Save(Image(i,true),after);
            var t=new Target{path=path,kind=kind,before=expected,after=Files.State(Image(i,true)),format=format};
            Require(Files.State(Image(i,false))==expected&&(after==null||File.ReadAllBytes(Image(i,true)).SequenceEqual(after)),"备份回读失败 "+path);
            files.Add(t);
        }
        void Freeze(){
            Validate(this,id);
            Files.Save(Dir+"/manifest.json",Encoding.UTF8.GetBytes(Serialize()));
            File.Copy(Dir+"/manifest.json",Dir+"/duplicate.json");
            Shelf.WriteFile(Dir+"/manifest.sha256",Files.State(Dir+"/manifest.json"));
            var lines=new List<string>{"# 独立恢复清单  "+id,when+"  "+purpose,"副本  "+Path.GetFullPath("."),"先关闭 Unity。单独保存当前文件和 .meta，逐项用 PowerShell 的 Get-FileHash -Algorithm SHA256 核对。","当前等于旧值则跳过。只有等于新值才可用对应 .old 原字节还原，旧值为 - 表示原本不存在，先另存再移离 Assets。其他情况保留双方、人工合并，切勿清理整个工作区。","每组源码与 .meta 一起核对。恢复蓝图前核对其 ID 和版本，检查 .pending。重开后重新编译、扫描并核对资产 GUID 与图中关联。",".new 仅作候选参考。无插件也可执行，原始副本优先。"};
            for(int i=0;i<files.Count;i++){
                var t=files[i];lines.Add("\n## "+i.ToString("D3")+" · "+t.kind+" · "+t.path+"\n"+t.format+"\n\n旧  "+t.before+"\n\n新  "+t.after);
            }
            Shelf.WriteFile(Dir+"/RESTORE.md",string.Join("\n\n",lines));
            Save();Require(Open(id).Serialize()==Serialize(),"清单读回失败");
        }
        public static Receipt Apply(Plan p,WriteScope scope,string seal,Action<int> checkpoint=null){
            var next=p.Check(scope,seal);
            var r=new Receipt{id=Key(),project=SourceAccess.Project,branch=WriteScope.Branch(),folder=scope.folder,board=p.board,node=p.node,when=CollabOps.Now(),purpose=p.purpose,actor=p.actor,summary=p.summary,seal=seal,keywords=p.map.db.keywords};
            Files.Check(r.Dir);Directory.CreateDirectory(r.Dir);
            foreach(var c in p.changes)r.Include(c.path,c.kind,c.stamp,c.Result(),c.format);
            foreach(var c in p.changes){
                var file=c.path+".meta";byte[] bytes;
                if(c.kind=="新增")bytes=Encoding.UTF8.GetBytes("fileFormatVersion: 2\nguid: "+Key()+"\n");
                else bytes=c.kind=="删除"?null:File.ReadAllBytes(file);
                r.Include(file,"元数据",c.meta,bytes,"原始字节");
            }
            if(p.projectLevel!=0)r.Include(Config,"配置",p.settings,Encoding.UTF8.GetBytes(JsonUtility.ToJson(new Preferences{level=p.projectLevel},true)),"UTF-8");
            r.Include(Files.Board(p.board),"蓝图",p.baseHash,Encoding.UTF8.GetBytes(JsonUtility.ToJson(next,true)),"UTF-8 · "+p.revision+" → "+next.revision);
            r.Freeze();checkpoint?.Invoke(0);
            p.Check(scope,seal);
            r.Run(scope,false,r.files.Where(x=>x.before!=x.after).Select(x=>x.path),checkpoint,true);
            return r;
        }
        public string Diff(int i,bool rollback){
            var t=files[i];
            string show(string file)=>!File.Exists(file)?"":Files.Read(File.ReadAllBytes(file));
            return SourceMap.Difference(show(t.path),show(Image(i,!rollback)));
        }
        public void Restore(WriteScope scope,IEnumerable<string> selected,bool rollback=true,Action<int> checkpoint=null){
            Require(Open(id).Serialize()==Serialize(),"清单被更改");
            Run(scope,rollback,selected,checkpoint,false);
        }
        void Run(WriteScope scope,bool back,IEnumerable<string> targets,Action<int> checkpoint,bool first){
            Require(scope!=null&&scope.folder==folder&&branch==WriteScope.Branch()&&project==SourceAccess.Project,"请对同一副本和目录重新授权");
            Validate(this,id);
            var set=new HashSet<string>(targets);
            foreach(var t in files.Where(t=>Scan.Supported(t.path)&&set.Contains(t.path))){
                var meta=files.Single(z=>z.path==t.path+".meta");
                Require(!meta.Protected,"资产身份已变 "+t.path);
                if(meta.before!=meta.after)set.Add(meta.path);
            }
            var selected=new List<int>();
            foreach(var t in files.Where(x=>set.Contains(x.path))){
                var src=t.path.EndsWith(".meta")?t.path.Substring(0,t.path.Length-5):t.path;
                if(src.StartsWith("Assets/")){
                    scope.Check(src);
                    Require(set.Contains(src),"元数据必须随资产一起恢复");
                    if(!first&&t.before!=t.after&&((back?t.before:t.after)==Files.None))
                        Require(set.Contains(src+".meta"),"移除资产需连同元数据处理");
                }else{
                    scope.Check(files.First(v=>Scan.Supported(v.path)).path);
                    if(t.path==Files.Board(board))Require(!File.Exists(t.path+".pending"),"存在待恢复蓝图，请先处理");
                }
                Files.Writable(t.path);
                Require(!t.Protected,"保留外部修改 "+t.path);
                int i=files.IndexOf(t);
                Require(Files.State(Image(i,false))==t.before&&Files.State(Image(i,true))==t.after,"备份损坏 "+t.path);
                if(Files.State(t.path)!=(back?t.before:t.after))selected.Add(i);
            }
            Require(selected.Count>0,"没有可处理的差异");
            if(!first)Shelf.WriteFile(Dir+"/prior-"+Key()+".json",JsonUtility.ToJson(progress,true));
            progress=new Progress05{stage=first?"提交中":back?"恢复中":"重新应用中",rollback=back,selection=selected};Save();
            int count=0;
            try{
                foreach(int i in selected){
                    var t=files[i];
                    if(Scan.Supported(t.path))Require(!files.Single(x=>x.path==t.path+".meta").Protected,"元数据已变化 "+t.path);
                    Files.Install(t.path,back?t.after:t.before,Image(i,!back),back?t.before:t.after,Dir);
                    progress.written=++count;Save();checkpoint?.Invoke(count);
                }
                progress.stage="已落盘 · 待导入";Save();checkpoint?.Invoke(-1);
            }catch(Exception ex){progress.stage="中断 · 核对各文件";progress.error=ex.Message;Save();throw;}
            Monitor05.Track(this);
        }
    }
}
