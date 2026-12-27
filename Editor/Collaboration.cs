using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace VibeBlueprint
{
    [Serializable] public sealed class Collaboration
    {
        public List<Job> jobs=new List<Job>();
        public List<Inquiry> questions=new List<Inquiry>();
        public List<Receipt> receipts=new List<Receipt>();
        public Job Active=>jobs.LastOrDefault(j=>j.state=="active");
        public int Waiting=>jobs.Sum(t=>t.sets.Count(c=>c.state=="pending"))+questions.Count(q=>q.state!="closed");
    }
    [Serializable] public sealed class Job:Item
    {
        public string project="",evidence="";
        public string title="",actor="",sheet="",mode="",state="active",handoff="",last="",origin="";
        public int step,total;
        public bool limited;
        public List<string> scope=new List<string>();
        public List<Proposal> sets=new List<Proposal>();
    }
    [Serializable] public sealed class Inquiry:Item
    {
        public string task="",sheet="",target="",title="",author="",answer="",response="",state="open",location="";
        public string[] choices=Array.Empty<string>();
        public int answerVersion;
    }
    [Serializable] public sealed class Proposal:Item
    {
        public string author="",title="",state="pending",strategy="",at="",branch="";
        public List<Patch> delta=new List<Patch>();
        public List<string> descriptions=new List<string>();
    }
    [Serializable] public sealed class Patch
    {
        public string kind,id,before,after;
    }
    [Serializable] public sealed class Receipt
    {
        public string key, stamp, result;
    }
    [Serializable] public sealed class Operation
    {
        public string op="",target="",alias="",name="",value="",type="",field="",source="",destination="",from="",to="",symbol="",data="";
        public float x,y;
    }
    [Serializable] public sealed class Call
    {
        public string tool="", actor="", client="", session="", board="", canvas="", requestId="",task="",title="",mode="",intent="",target="",text="",question="",state="",other="";
        public int revision,offset,limit,step,total,answerVersion;
        public string[] choices=Array.Empty<string>();
        public Operation[] ops=Array.Empty<Operation>();
    }

    public static partial class CollabOps
    {
        public static string[] Modes={"read","teach","design","review","implement","debug"};
        public static string[] Labels={"阅读","教学","设计","审查","实现","调试"};
        public static string LocalMode(string mode){int i=Array.IndexOf(Modes,mode);return i<0?"自动":Labels[i];}
        public static void Must(bool condition,string error){if(!condition)throw new InvalidOperationException(error);}
        public static Place Owner(Document d,Sheet c,string key){
            if(string.IsNullOrEmpty(key))return null;
            var direct=c.At(key); if(direct!=null)return direct;
            return c.places.FirstOrDefault(p=>{var n=d.Of(p);return n.id==key||n.ports.Any(x=>x.id==key)||n.blocks.Any(x=>x.id==key);});
        }
        public static string Caption(Document d,Sheet c,string id){
            if(c==null)return "原画布不可用";
            var w=c.wires.Find(e=>e.id==id);
            if(w!=null)return d.Of(c.At(w.source)).name+" → "+d.Of(c.At(w.target)).name;
            var p=Owner(d,c,id); if(p==null)return "原对象已移除";
            var n=d.Of(p);var part=n.blocks.Find(b=>b.id==id)?.title??n.ports.Find(b=>b.id==id)?.name;
            return n.name+(part!=null?" / "+part:"");
        }
        public static bool Locked(Document d,Sheet c,Place p,string kind){
            while(p!=null){
                var n=d.Of(p);
                if(kind=="position"?p.locked:kind=="structure"?n.lockStructure:n.lockContent)return true;
                p=c.At(p.parent);
            }return false;
        }
        public static void EnsureUnlocked(Document d,Sheet c,Place p,string kind,bool shared=false){
            Must(p!=null,"NOT_FOUND 目标已移除");
            Must(!Locked(d,c,p,kind),"LOCKED 该对象或分组已锁定");
            if(shared)foreach(var sheet in d.sheets)foreach(var copy in sheet.places.Where(x=>x.node==p.node))
                Must(!Locked(d,sheet,copy,kind),"LOCKED 共享定义在其他位置受保护");
        }
        public static bool InScope(Document d,Sheet c,Job job,string id){
            if(!job.limited)return true;
            var w=c.wires.Find(a=>a.id==id);
            if(w!=null)return job.scope.Contains(id)||(job.scope.Contains(w.source)&&job.scope.Contains(w.target));
            var p=Owner(d,c,id);
            return p!=null&&job.scope.Contains(p.id);
        }
        static void Limit(Document d,Sheet c,Job job,string id){
            Must(InScope(d,c,job,id),"OUT_OF_SCOPE 超出任务开始时冻结的选区");
        }
        static bool LocalField(string value)=>value=="note"||value=="role"||value=="step"||value=="args"||value=="condition"||value=="before"||value=="after";
        static void CheckName(string text){
            Must(!string.IsNullOrWhiteSpace(text)&&text.Length<=110,"BAD_NAME 名称为空或过长");
        }
        static void Coordinate(Operation a){
            Must(Math.Abs(a.x)<=1000000&&Math.Abs(a.y)<=1000000,"BAD_POSITION 坐标无效");
        }
        static Port FindPort(Node n,string name,bool output){
            var list=n.ports.Where(p=>p.output==output&&(string.IsNullOrEmpty(name)||name==p.id||name==p.name)).ToList();
            Must(list.Count==1,"PORT_REQUIRED 端口不存在或不唯一，请指定名称或 ID");return list[0];
        }
        static void LinkGuard(Document d,Sheet c,Job job,Place p,string kind){
            Must(p!=null,"UNKNOWN_NODE 请使用当前画布摆放 ID");
            Limit(d,c,job,p.id);EnsureUnlocked(d,c,p,kind);
        }
        public static Proposal Plan(Document original,Job job,Call req,bool live){
            Must(req.ops!=null&&req.ops.Length>=1&&req.ops.Length<=64,"BATCH_SIZE 每批 1～64 项");
            var d=Item.Clone(original);var c=d.Active;
            var aliases=new Dictionary<string,string>();
            Func<string,string> resolve=s=>!string.IsNullOrEmpty(s)&&aliases.TryGetValue(s,out string result)?result:s;
            var localJob=Item.Clone(job);
            var set=new Proposal{author=job.actor,title=string.IsNullOrWhiteSpace(req.title)?"蓝图修改":req.title,at=Now()};
            bool newOnly=true;
            foreach(var op in req.ops){
                string id=resolve(op.target);
                var p=Owner(d,c,id);
                var w=c.wires.Find(k=>k.id==id);
                var n=d.Of(p);
                string made=null;
                var where=Caption(d,c,id);
                if(op.op=="edit")op.value=op.value??"";
                if(op.op!="addNode"&&op.op!="connect"){
                    Must(p!=null||w!=null,"UNKNOWN_TARGET 未找到目标对象");
                    Must(p!=null||op.op=="edit"||op.op=="remove","TARGET_KIND 该操作不能用于连线");
                    Limit(d,c,localJob,id);
                    if(!aliases.ContainsValue(id))newOnly=false;
                    if(p!=null&&(op.op=="sourceDraft"||op.op=="explain"||op.op=="addBlock"||op.op=="addPort"||op.op=="edit"&&!LocalField(op.field))){
                        var shared=d.sheets.SelectMany(s=>s.places).Where(t=>t.node==p.node).ToList();
                        Must(!job.limited||shared.All(t=>job.scope.Contains(t.id)),"OUT_OF_SCOPE 共享定义还有未授权的摆放");
                        if(shared.Count>1)set.descriptions.Add("共享定义 · 影响 "+shared.Count+" 处摆放");
                    }
                }
                if(p!=null&&Managed.Policy.Level(d,n)==3&&op.op!="move"){
                    Managed.Policy.Allow(d,n);
                    Must(!(op.op=="edit"&&n.blocks.Any(x=>x.id==id&&x.type=="公式")||op.op=="addBlock"&&op.type=="公式"),
                        "STRICT_FORMULA 请先向用户提问，保留原公式并以文字列出拟议差异");
                }
                switch(op.op){
                    case "sourceDraft":{
                        Managed.Policy.Allow(d,n,true);
                        var a=n.anchors.SingleOrDefault(x=>x.id==op.source);
                        var map=Source.IndexSession.Map;
                        var diff=a==null?null:map?.Compare(n,a);
                        Source.SourceAccess.Fresh(map,diff?.current);
                        Must(!diff.changed&&map.Evidence(diff,n)==op.data,"SOURCE_CHANGED 请重新读取源码并核对基线");
                        Must(!string.IsNullOrWhiteSpace(op.name)&&!string.IsNullOrWhiteSpace(op.value)&&op.value.Length<=32000&&map.Raw(diff.current)!=op.value,"BAD_DRAFT 需要意图和完整候选片段");
                        n.suggestions.Add(new Managed.CodeSuggestion{project=Source.SourceAccess.Project,version=map.File(diff.current).stamp,batch=set.id,job=job.id,actor=job.actor,anchor=a.id,evidence=op.data,code=op.value,intent=op.name,when=Now()});
                        set.descriptions.Add("仅保存源码草案 · "+op.name+"\n"+map.Label(diff.current)+"\n"+Source.SourceMap.Difference(map.Raw(diff.current),op.value));
                        newOnly=false;break;
                    }
                    case "addNode":{
                        Must(!job.limited,"OUT_OF_SCOPE 选区任务不能新建画布对象");
                        CheckName(op.name); Coordinate(op);
                        string kind=string.IsNullOrEmpty(op.type)?"功能":op.type;
                        Must(Node.Kinds.Contains(kind),"UNKNOWN_KIND 未知节点模板");
                        var add=Node.Create(kind,op.name,op.symbol??"");add.summary=op.value??"";
                        var place=d.Add(add,op.x,op.y);
                        if(kind=="分组"){place.w=380;place.h=240;}
                        made=place.id;
                        set.descriptions.Add("新增 "+kind+"  ·  "+add.name+" "+add.symbol+"  ("+op.x+", "+op.y+")\n"+add.summary);break;
                    }
                    case "connect":{
                        var from=c.At(resolve(op.source));var to=c.At(resolve(op.destination));
                        LinkGuard(d,c,localJob,from,"structure");LinkGuard(d,c,localJob,to,"structure");
                        if(!aliases.ContainsValue(from.id)||!aliases.ContainsValue(to.id))newOnly=false;
                        string kind=string.IsNullOrEmpty(op.type)?"数据":op.type;
                        Must(Wire.Types.Contains(kind),"UNKNOWN_KIND 未知连接种类");
                        var edge=c.Connect(from,kind=="自由"?null:FindPort(d.Of(from),resolve(op.from),true),to,kind=="自由"?null:FindPort(d.Of(to),resolve(op.to),false),kind,op.value??"");
                        edge.label=op.name??"";made=edge.id;set.descriptions.Add(kind+"连线  "+Caption(d,c,edge.id)+"  "+edge.label+"\n"+edge.text);break;
                    }
                    case "edit":{
                        string previous;
                        if(w!=null){
                            EnsureUnlocked(d,c,c.At(w.source),"content");EnsureUnlocked(d,c,c.At(w.target),"content");
                            switch(op.field){
                                case "text":previous=w.text;w.text=op.value;break;
                                case "label":previous=w.label;w.label=op.value;break;
                                case "note":previous=w.note;w.note=op.value;break;
                                case "condition":previous=w.condition;w.condition=op.value;break;
                                case "unresolved":Must(op.value=="true"||op.value=="false","BAD_FIELD true 或 false");previous=w.unresolved?"true":"false";w.unresolved=op.value=="true";break;
                                default:throw new InvalidDataException("BAD_FIELD 连线允许 text、label、note、condition、unresolved");
                            }
                        }else{
                            EnsureUnlocked(d,c,p,"content",!LocalField(op.field));
                            var b=n.blocks.Find(x=>x.id==id);var pt=n.ports.Find(x=>x.id==id);
                            if(b!=null){
                                Must(op.field=="text"&&b.type!="图片","BAD_FIELD 图片与未知属性不可改写");previous=b.text;b.text=op.value;
                            }else if(pt!=null){
                                EnsureUnlocked(d,c,p,"structure",true);Must(op.field=="name","BAD_FIELD 端口只允许改名");CheckName(op.value);previous=pt.name;pt.name=op.value;
                            }else switch(op.field){
                                case "name":CheckName(op.value);previous=n.name;n.name=op.value;break;
                                case "summary":previous=n.summary;n.summary=op.value;break;
                                case "symbol":previous=n.symbol;n.symbol=op.value;break;
                                case "note":previous=p.note;p.note=op.value;break;
                                case "file":previous=n.file;n.file=op.value;break;
                                case "signature":previous=n.signature;n.signature=op.value;break;
                                case "stage":Must(Logic.Stages.Contains(op.value),"BAD_FIELD 未知阶段");previous=n.stage;n.stage=op.value;break;
                                case "passName":previous=n.passName;n.passName=op.value;break;
                                case "threads":previous=n.threads;n.threads=op.value;break;
                                case "macro":previous=n.macro;n.macro=op.value;break;
                                case "role":Must(Logic.Roles.Contains(op.value),"BAD_FIELD 未知角色");previous=p.role;p.role=op.value;break;
                                case "step":previous=p.step;p.step=op.value;break;
                                case "args":previous=p.args;p.args=op.value;break;
                                case "condition":previous=p.condition;p.condition=op.value;break;
                                case "before":previous=p.before;p.before=op.value;break;
                                case "after":previous=p.after;p.after=op.value;break;
                                default:throw new InvalidDataException("BAD_FIELD 未知节点或调用字段");
                            }
                        }
                        set.descriptions.Add(where+" · "+op.field+"\n原  "+previous+"\n新  "+op.value);break;
                    }
                    case "explain":{
                        EnsureUnlocked(d,c,p,"content",true);
                        Source.SourceAccess.Explain(n,op,job,set);break;
                    }
                    case "addBlock":{
                        EnsureUnlocked(d,c,p,"content",true);
                        Must(Content.Types.Contains(op.type)&&op.type!="图片","BAD_BLOCK 不支持此内容块");
                        var b=n.Add(op.type,string.IsNullOrEmpty(op.name)?op.type:op.name,op.value??"");made=b.id;
                        set.descriptions.Add(where+" · 添加"+b.type+"  "+b.title+"\n"+b.text);break;
                    }
                    case "addPort":{
                        EnsureUnlocked(d,c,p,"structure",true);CheckName(op.name);
                        Must(n.kind!="分组"&&(op.type=="in"||op.type=="out"),"BAD_PORT 只允许输入或输出端口");
                        made=n.AddPort(op.type=="out",op.name,op.data).id;set.descriptions.Add(where+" · 添加"+(op.type=="in"?"输入":"输出")+"端口 "+op.name+"  "+op.data);break;
                    }
                    case "move":{
                        EnsureUnlocked(d,c,p,"position");Coordinate(op);Must(c.At(id)!=null&&n.kind!="分组","MOVE 请选择单个摆放");
                        p.x=op.x;p.y=op.y;set.descriptions.Add(where+" · 移至 ("+p.x+", "+p.y+")");break;
                    }
                    case "group":{
                        var parent=c.At(resolve(op.destination));LinkGuard(d,c,localJob,parent,"structure");
                        EnsureUnlocked(d,c,p,"structure");EnsureUnlocked(d,c,p,"position");
                        if(!aliases.ContainsValue(parent.id))newOnly=false;
                        Must(c.At(id)!=null&&d.Of(parent).kind=="分组"&&string.IsNullOrEmpty(p.parent),"GROUP 需要空闲节点和一个分组");
                        p.parent=parent.id;set.descriptions.Add("分组  "+where+" → "+d.Of(parent).name);break;
                    }
                    case "remove":{
                        newOnly=false;
                        if(w!=null){
                            EnsureUnlocked(d,c,c.At(w.source),"structure");EnsureUnlocked(d,c,c.At(w.target),"structure");
                            c.wires.Remove(w);set.descriptions.Add("移除连线  "+where);
                        }else{
                            Must(c.At(id)!=null&&n.kind!="分组","REMOVE 只允许移除当前摆放");
                            EnsureUnlocked(d,c,p,"structure");EnsureUnlocked(d,c,p,"position");
                            foreach(var edge in c.wires.Where(q=>q.source==id||q.target==id)){
                                Limit(d,c,localJob,edge.id);LinkGuard(d,c,localJob,c.At(edge.source),"structure");LinkGuard(d,c,localJob,c.At(edge.target),"structure");
                                set.descriptions.Add("同时移除  "+Caption(d,c,edge.id));
                            }
                            c.Remove(new HashSet<string>{p.id});set.descriptions.Add("移除摆放  "+where+"，保留定义");
                        }break;
                    }
                    default:throw new InvalidDataException("UNKNOWN_OP 未支持的操作");
                }
                if(made!=null&&!string.IsNullOrWhiteSpace(op.alias)) {
                    Must(op.alias.StartsWith("$")&&!aliases.ContainsKey(op.alias),"ALIAS 需要唯一的 $ 别名");
                    aliases.Add(op.alias,made);
                }
            }
            d.Validate();
            Diff(original.nodes,d.nodes,"node",set);Diff(original.Active.places,c.places,"place",set);Diff(original.Active.wires,c.wires,"wire",set);
            Must(set.delta.Count>0,"NO_CHANGE 没有发生变化");
            set.strategy=req.intent=="branch"?"branch":(live&&newOnly&&req.intent!="draft"&&job.mode=="design"?"live":"draft");
            return set;
        }
        public static string Now()=>DateTime.UtcNow.ToString("o");
        static void Diff<T>(List<T> a,List<T> b,string kind,Proposal set)where T:Item{
            var left=a.ToDictionary(x=>x.id);var right=b.ToDictionary(x=>x.id);
            foreach(var id in left.Keys.Union(right.Keys)){
                string before=left.TryGetValue(id,out T old)?JsonUtility.ToJson(old):"";
                string after=right.TryGetValue(id,out T current)?JsonUtility.ToJson(current):"";
                if(before!=after)set.delta.Add(new Patch{kind=kind,id=id,before=before,after=after});
            }
        }
    }
}
