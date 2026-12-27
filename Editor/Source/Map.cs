using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Security.Cryptography;

namespace VibeBlueprint.Source {
    [Serializable] public class Record {
        public string guid="",path="",version="",encoding="",key="",name="",kind="",pass="",condition="",scope="",platform="",keywords="";
        public string hash="",dependency="",snippet="",design="",stamp="",author="",date="",signature="",before="",after="";
        public int line,column,start,length,last;
        public string Position=>path+":"+line+":"+column;
    }
    [Serializable] public class Explanation : Item {
        public string text="",actor="",job="",evidence="",when="",block="";
    }
    [Serializable] public class Anchor : Item {
        public Record basis=new Record();
        public List<Record> history=new List<Record>();
        public List<Explanation> notes=new List<Explanation>();
        public bool detached;
        public string Description=>basis.name+" · "+basis.Position;
        public void Confirm(Record r){
            if(basis!=null&&basis.path!="")history.Add(basis);
            basis=r;detached=false;
        }
        public static string Design(Node n){
            return string.Join("\n\n",n.blocks.Where(b=>b.type=="公式"||b.type=="代码"||b.type=="表格").Select(b=>b.title+"\n"+b.text));
        }
    }
    public class Comparison {
        public string state="",why="",design="";
        public bool obsolete,changed,changedDesign,relocated;
        public Part current;
        public List<Part> candidates=new List<Part>();
        public bool Available=>current!=null;
    }
    public sealed class SourceMap {
        public readonly Catalog db;
        readonly Dictionary<string,SourceFile> paths;
        readonly ILookup<string,SourceFile> assets;
        readonly ILookup<int,Part> members;
        readonly ILookup<string,Part> named;
        public readonly Dictionary<int,List<(Part part,Use use)>> incoming=new Dictionary<int,List<(Part,Use)>>();
        public SourceMap(Catalog c){
            db=c;
            paths=c.files.ToDictionary(f=>f.path,StringComparer.OrdinalIgnoreCase);
            assets=c.files.ToLookup(f=>f.guid);
            members=c.parts.ToLookup(p=>p.file);named=c.parts.ToLookup(p=>p.name);
            foreach(var p in c.parts)foreach(var u in p.links)foreach(int id in u.ids){
                if(!incoming.TryGetValue(id,out var rows))incoming[id]=rows=new List<(Part,Use)>();
                rows.Add((p,u));
            }
        }
        public SourceFile File(string path)=>path!=null&&paths.TryGetValue(path,out var f)?f:null;
        public SourceFile File(Part p)=>db.files[p.file];
        public string Raw(Part p)=>File(p).raw.Substring(p.start,p.length);
        public string Label(Part p)=>File(p).path+":"+p.line+":"+p.column;
        public IEnumerable<Part> Members(Part p)=>members[p.file];
        public IEnumerable<Part> At(string path,int line)=>db.parts.Where(p=>File(p).path==path&&p.line<=line&&p.last>=line).OrderBy(p=>p.length);
        public static string Stamp(string path){
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","");
        }
        public static string Digest(string text){
            using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","");
        }
        public Record Capture(Part p,Node n,string author){
            var file=File(p);
            Item.Require(file.issue==""&&file.stamp!="","文件不可读，无法接受基线");
            return new Record{guid=file.guid,path=file.path,version=file.stamp,encoding=file.encoding,key=p.key,signature=p.signature,
                name=p.name,kind=p.kind,pass=p.pass,condition=p.condition,scope=p.context,platform=db.platform,keywords=db.keywords,hash=p.hash,
                dependency=p.dependency,snippet=Raw(p),design=Anchor.Design(n),stamp=db.ticket,author=author,date=db.date,line=p.line,
                column=p.column,start=p.start,length=p.length,last=p.last,before=file.raw.Substring(Math.Max(0,p.start-80),Math.Min(80,p.start)),
                after=file.raw.Substring(p.start+p.length,Math.Min(80,file.raw.Length-p.start-p.length))};
        }
        public static string Evidence(Record r,string design)=>Digest(string.Join("|",r.guid,r.key,r.hash,r.dependency,r.platform,r.keywords,design));
        public string Evidence(Comparison c,Node n)=>c.Available?Evidence(Capture(c.current,n,"索引"),Anchor.Design(n)):"";
        public Comparison Compare(Node n,Anchor a){
            var b=a.basis;
            var d=new Comparison{design=Anchor.Design(n)};
            d.changedDesign=d.design!=b.design;
            Comparison Unknown(string state,string why){
                d.state=state;d.why=why;d.obsolete=true;return d;
            }
            if(a.detached)return Unknown("已解除","保留最后一次定位、讨论与基线");
            var files=string.IsNullOrEmpty(b.guid)?db.files.Where(f=>f.path==b.path):assets[b.guid];
            var fset=files.ToList();
            var file=fset.Count==1?fset[0]:null;
            var own=file==null?new List<Part>():members[db.files.IndexOf(file)].Where(p=>p.kind==b.kind).ToList();
            var exact=own.Where(p=>p.key==b.key&&p.pass==b.pass&&p.condition==b.condition).ToList();
            if(exact.Count!=1||file==null||file.issue!=""||string.IsNullOrEmpty(b.guid)&&file.stamp!=b.version){
                d.candidates=exact.Concat(own.Where(p=>p.name==b.name||p.hash==b.hash||Rename(p,b)))
                    .Concat(named[b.name].Where(p=>p.kind==b.kind)).Distinct().ToList();
                if(file!=null&&file.issue!="")return Unknown("未知",file.issue);
                if(fset.Count>1||exact.Count>1||d.candidates.Count>1)return Unknown("歧义","同名、重复签名或条件有多种可能，不自动重连");
                if(d.candidates.Count>0)return Unknown("待重连","GUID、声明、条件或签名变化，需手动确认");
                if(!b.path.StartsWith(db.folder+"/",StringComparison.OrdinalIgnoreCase)&&file==null)return Unknown("未覆盖","请扫描原目录或整个 Assets");
                return Unknown("关联丢失","文件已移走、被删或符号不再存在");
            }
            var p=exact[0];
            d.current=p;
            d.relocated=p.start!=b.start||p.line!=b.line||file.path!=b.path;
            d.changed=p.hash!=b.hash||p.dependency!=b.dependency||db.platform!=b.platform;
            d.state=d.changed&&d.changedDesign?"冲突":d.changed?"外部变化":d.changedDesign?"待实现":d.relocated?"已重定位":"同版本";
            d.obsolete=d.changed||d.changedDesign;
            d.why=d.changed?(p.hash!=b.hash?"源码片段已变化":"依赖或平台条件已变化"):
                d.changedDesign?"蓝图设计已改变，尚未与实现核对":d.relocated?"同一资产和签名，已按新位置定位":
                file.stamp!=b.version?"文件其他位置发生了变化":"已定位到相同版本";
            if(p.issue!="")d.why+=" · "+p.issue;
            return d;
        }
        bool Rename(Part p,Record b){
            if(b.kind=="文件"||p.name==""||b.name=="")return false;
            return Regex.Replace(Raw(p),@"\b"+Regex.Escape(p.name)+@"\b","_")==Regex.Replace(b.snippet,@"\b"+Regex.Escape(b.name)+@"\b","_");
        }
        public Anchor Attach(Node node,Part p,string who){
            var a=new Anchor();a.Confirm(Capture(p,node,who));node.anchors.Add(a);return a;
        }
        public IEnumerable<(Node node,Anchor anchor)> Reverse(Document d,Part p){
            foreach(var n in d.nodes)foreach(var a in n.anchors)if(Compare(n,a).current==p)yield return (n,a);
        }
        public static string Difference(string left,string right){
            if(left==right)return "原文相同";
            var a=left.Split('\n');var b=right.Split('\n');int i=0,j=0;
            while(i<a.Length&&i<b.Length&&a[i]==b[i])i++;
            while(j<a.Length-i&&j<b.Length-i&&a[a.Length-j-1]==b[b.Length-j-1])j++;
            return "第 "+(i+1)+" 行起\n"+string.Join("\n",a.Skip(i).Take(a.Length-i-j).Select(x=>"− "+x).Concat(b.Skip(i).Take(b.Length-i-j).Select(x=>"+ "+x)));
        }
        public Document Graph(Part root,int depth=3,int limit=100,bool upstream=true){
            var d=new Document{title="源码 · "+root.name};
            var c=d.Page("从 "+root.name+" 出发");
            var map=new Dictionary<int,Place>();
            var queue=new Queue<(Part p,int level)>();
            var rows=new Dictionary<int,int>();
            int clipped=0;
            Place Put(Part p,int level){
                if(map.TryGetValue(p.id,out var prior))return prior;
                if(map.Count>=limit){clipped++;return null;}
                var kind=Node.Kinds.Contains(p.kind)?p.kind:p.kind=="Kernel"||p.kind=="入口"?"Pass":"功能";
                var n=Node.Create(kind,p.name,p.name);
                n.file=File(p).path;n.stage=p.stage;n.signature=p.signature;n.macro=p.condition;n.threads=p.threads;n.passName=p.pass;
                int gaps=p.links.Count(x=>!x.certain);
                n.summary=Path.GetFileName(n.file)+" · 第 "+p.line+" 行"+(gaps>0?" · "+gaps+" 项待核对":"");
                Attach(n,p,"代码提取");
                rows.TryGetValue(level,out int row);rows[level]=row+1;
                var place=d.Add(n,level*328,224*row);place.condition=p.condition;
                map[p.id]=place;queue.Enqueue((p,level));return place;
            }
            var edges=new Dictionary<string,Wire>();
            void Edge(Part x,Part y,Use u,int level){
                var left=Put(x,level);var right=Put(y,level);if(left==null||right==null||left==right)return;
                string type=u.kind=="入口"?"执行":u.kind=="Include"?"引用":u.kind;
                string key=left.id+":"+right.id+":"+type;
                if(edges.TryGetValue(key,out var prev)){prev.text+="\n"+u.name+" · L"+u.line+" "+u.condition;return;}
                var w=c.Connect(left,d.Of(left).ports.First(z=>z.output),right,d.Of(right).ports.First(z=>!z.output),type,u.name+" · L"+u.line);
                w.condition=u.condition;edges[key]=w;
            }
            Put(root,0);
            while(queue.Count>0){
                var pair=queue.Dequeue();var p=pair.p;int level=pair.level;
                if(Math.Abs(level)>=depth)continue;
                if(level>=0)foreach(var use in p.links.Where(u=>u.certain&&u.ids.Count==1))Edge(p,db.parts[use.ids[0]],use,level+1);
                if(level<=0&&upstream&&incoming.TryGetValue(p.id,out var incomingRows))
                    foreach(var x in incomingRows.Where(x=>x.use.certain))Edge(x.part,p,x.use,level-1);
            }
            if(clipped>0)d.Of(map[root.id]).Add("文字","范围提示","节点上限 "+limit+"，有 "+clipped+" 项未展开。",true);
            d.migration="只读索引 · "+db.platform+" · 层数 "+depth+"；歧义与未知保留在源码页，未作为已确认依赖连线。";
            d.Validate();return d;
        }
    }
}
