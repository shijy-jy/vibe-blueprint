using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace VibeBlueprint
{
    [Serializable] public sealed class Envelope
    {
        public bool sources,drafts;public string project="";
        public string view="",code="OK",message="",board="",canvas="",session="",title="",page="",grant="",lockMode="",activeTask="",result="",state="";
        public int revision,more;
        public bool following;
        public string[] selected=Array.Empty<string>(),writeTargets=Array.Empty<string>();
        public List<Summary> rows=new List<Summary>();
        public List<Inquiry> questions=new List<Inquiry>();
    }
    [Serializable] public sealed class Summary{
        public string evidence="";
        public string file="",signature="",stage="",passName="",threads="",macro="",role="",step="",args="",condition="",before="",after="";
        public bool unresolved;
        public string note="",kind="",id="",definition="",name="",symbol="",text="",status="",source="",target="",from="",to="",parent="",child="";
        public bool positionLock,contentLock,structureLock;
        public float x,y;
        public List<Port> ports=new List<Port>();
        public List<Content> blocks=new List<Content>();
    }
    public sealed class Access{
        public const int Off=0, Read=1, Propose=2, Live=3;
        public static string[] names={"关闭","只读","仅提案","协作"};
        public string session=Item.Key(),boundSheet="",lockMode="";
        public int level;
        public bool follow,limited,readLimited,sources,drafts;
        public List<string> frozen=new List<string>();
        public string[] selection=Array.Empty<string>();
        public bool Permit(Document d,string id,bool read=false){
            if(!limited||(read&&!readLimited))return true;
            if(boundSheet!=d.Active.id)return false;
            return CollabOps.InScope(d,d.Active,new Job{limited=true,scope=frozen},id);
        }
        public void Pin(Document d,IEnumerable<string> selected,bool read){
            boundSheet=d.Active.id;frozen=selected.ToList();limited=true;readLimited=read;
        }
    }
    public sealed class Gateway
    {
        public static bool IsWrite(string method) => method=="vb_begin"||method=="vb_batch"||method=="vb_ask"||method=="vb_process"||method=="vb_progress"||method=="vb_resume";
        public static Envelope Header(Document d,Access a){
            return new Envelope{sources=a.sources,drafts=a.drafts,project=Source.SourceAccess.Project,view=Logic.Views[d.Active.lens],session=a.session,board=d.id,canvas=d.Active.id,revision=d.revision,title=d.title,page=d.Active.name,
                grant=Access.names[a.level]+(a.limited?(a.readLimited?" · 固定选区可读写":" · 仅固定选区可写"):" · 当前画布"),
                lockMode=a.lockMode,activeTask=d.ai.Active?.id??"",following=a.follow,
                selected=a.selection.Where(id=>a.Permit(d,id,true)).ToArray(),writeTargets=a.limited?a.frozen.ToArray():Array.Empty<string>()};
        }
        public static string Cut(string s,int limit=340){
            if(string.IsNullOrEmpty(s))return "";return s.Length>limit?s.Substring(0,limit)+"…":s;
        }
        public static Envelope Read(Document d,Access a,Call r){
            CollabOps.Must(a.level!=Access.Off,"OFFLINE 未授权访问");
            var c=d.Active;var result=Header(d,a);var rows=result.rows;
            var limit=Math.Min(40,Math.Max(1,r.limit<=0?15:r.limit));var at=Math.Max(0,r.offset);
            if(r.tool=="vb_context"){
                foreach(var item in d.sheets.Where(x=>!a.readLimited||x.id==c.id).Take(40))
                    rows.Add(new Summary{id=item.id,kind="canvas",name=item.name,status=item==c?"current":"other"});
                return result;
            }
            if(r.tool=="vb_source"){Source.SourceAccess.Read(d,a,r,result);return result;}
            if(r.tool=="vb_read"){
                string query=r.text??"";var id=r.target??"";
                if(r.mode=="boards"){
                    foreach(var v in d.sheets.Where(x=>!a.readLimited||x.id==c.id))rows.Add(new Summary{kind="canvas",id=v.id,name=v.name});
                }else{
                    foreach(var p in c.places){
                        if(!a.Permit(d,p.id,true))continue;
                        var n=d.Of(p);
                        if(!string.IsNullOrEmpty(id)&&p.id!=id&&n.id!=id&&!n.ports.Any(k=>k.id==id)&&!n.blocks.Any(k=>k.id==id))continue;
                        if(r.mode=="selection"&&!a.selection.Contains(p.id))continue;
                        if(query!=""&&string.Join(" ",n.name,n.symbol,n.summary,n.file,n.stage,n.passName,n.macro,p.args,p.condition,p.note,
                            string.Join(" ",n.blocks.Where(v=>v.type!="图片").Select(b=>b.title+" "+b.text))).IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
                        var line=new Summary{file=Cut(n.file),signature=Cut(n.signature),stage=Cut(n.stage),passName=Cut(n.passName),threads=Cut(n.threads),macro=Cut(n.macro),role=Cut(p.role),step=Cut(p.step),args=Cut(p.args),condition=Cut(p.condition),before=Cut(p.before),after=Cut(p.after),
                            kind=n.kind,id=p.id,definition=n.id,name=n.name,symbol=n.symbol,text=Cut(n.summary),x=p.x,y=p.y,parent=p.parent,child=n.child,
                            positionLock=CollabOps.Locked(d,c,p,"position"),contentLock=CollabOps.Locked(d,c,p,"content"),structureLock=CollabOps.Locked(d,c,p,"structure")};
                        if(id!=""||r.mode=="selection"||r.mode=="detail"){
                            line.note=Cut(p.note,1600);line.text=Cut(n.summary,2800);line.ports=n.ports.Take(64).ToList();
                            foreach(var b in n.blocks.Where(q=>id==""||id==n.id||id==p.id||n.ports.Any(k=>k.id==id)||q.id==id).Take(32)){
                                var item=Item.Clone(b);item.text=b.type=="图片"?"[本地图片，未发送]":Cut(b.text,2200);line.blocks.Add(item);
                            }
                        }
                        rows.Add(line);
                    }
                    foreach(var w in c.wires){
                        if(!a.Permit(d,w.id,true))continue;
                        if(id!=""&&id!=w.id&&id!=w.source&&id!=w.target&&id!=w.from&&id!=w.to)continue;
                        if(r.mode=="selection"&&!a.selection.Contains(w.id)&&!a.selection.Contains(w.source)&&!a.selection.Contains(w.target))continue;
                        if((w.label+" "+w.text+" "+w.note+" "+w.condition+" "+w.type).IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
                        rows.Add(new Summary{kind="edge",status=w.type,condition=Cut(w.condition),unresolved=w.unresolved,id=w.id,name=w.label,source=w.source,target=w.target,from=w.from,to=w.to,text=Cut(w.text,1400),note=Cut(w.note,1400)});
                    }
                }
            }else if(r.tool=="vb_questions"){
                var list=d.ai.questions.Where(q=>q.sheet==c.id&&a.Permit(d,q.target,true)&&(string.IsNullOrEmpty(r.task)||q.task==r.task)&&(string.IsNullOrEmpty(r.state)||q.state==r.state)).ToList();
                result.questions=list.Skip(at).Take(limit).ToList();result.more=Math.Max(0,list.Count-at-limit);return result;
            }else if(r.tool=="vb_tasks"){
                foreach(var j in d.ai.jobs.AsEnumerable().Reverse().Where(j=>j.sheet==c.id&&(string.IsNullOrEmpty(r.task)||j.id==r.task))){
                    if(a.readLimited&&(!j.limited||!j.scope.All(a.frozen.Contains)))continue;
                    rows.Add(new Summary{id=j.id,name=j.title,kind=j.mode,symbol=j.actor,status=j.state,evidence=j.evidence,text=(!string.IsNullOrEmpty(j.project)&&j.project!=Source.SourceAccess.Project?"[工程已切换] ":!string.IsNullOrEmpty(j.evidence)&&j.evidence!=Source.SourceAccess.Handoff(d,j)?"[交接过期 · 源码或答案有变化] ":"")+Cut(j.handoff,2000),x=j.step,y=j.total});
                    if(r.task==j.id)foreach(var set in j.sets)rows.Add(new Summary{id=set.id,name=set.title,symbol=set.author,status=set.state,kind=set.strategy,text=Cut(string.Join("\n",set.descriptions),1200)});
                }
            }else if(r.tool=="vb_trace"){
                CollabOps.Must((r.mode=="up"||r.mode=="down"||r.mode=="between")&&c.At(r.target)!=null&&a.Permit(d,r.target,true),"SCOPE 需要有权读取的起点摆放 ID");
                if(r.mode=="between")CollabOps.Must(c.At(r.other)!=null&&a.Permit(d,r.other,true),"SCOPE 需要终点摆放 ID");
                HashSet<string> allowed=null;
                if(a.readLimited){
                    allowed=new HashSet<string>(a.frozen);
                    foreach(var wire in c.wires)if(allowed.Contains(wire.source)&&allowed.Contains(wire.target))allowed.Add(wire.id);
                }
                Func<string,bool> permit=allowed==null?null:(Func<string,bool>)(x=>allowed.Contains(x));
                var t=Logic.Trace(c,r.target,r.mode,r.other,64,5000,permit);
                result.message=t.Summary+" · 排除非计算关系 "+t.skipped+" · 仅表示结构可达，条件未求值";
                result.state=t.reached?"reachable":"no_route";
                var wires=c.wires.ToDictionary(v=>v.id);
                foreach(var k in t.order){
                    var edge=wires[k];
                    rows.Add(new Summary{kind="edge",id=k,status=edge.type,source=edge.source,target=edge.target,from=edge.from,to=edge.to,
                        name=Cut(Logic.Caption(d,c.At(edge.source))+" → "+Logic.Caption(d,c.At(edge.target))),condition=Cut(edge.condition),text=Cut(edge.text)});
                }
            }else if(r.tool=="vb_focus"){
                CollabOps.Must(a.follow&&a.Permit(d,r.target,true),"NO_FOLLOW 请在白板开启跟随演示");
                CollabOps.Must(CollabOps.Owner(d,c,r.target)!=null||c.wires.Any(w=>w.id==r.target),"NOT_FOUND 当前画布没有目标");result.result=r.target;
            }else throw new InvalidDataException("UNKNOWN_TOOL 不支持该操作");
            result.more=Math.Max(0,rows.Count-at-limit);result.rows=rows.Skip(at).Take(limit).ToList();return result;
        }

        public static Envelope Execute(ref Document d,Access a,Call r,Shelf storage){
            var c=d.Active;
            CollabOps.Must(a.level>0&&a.session==r.session,"DISCONNECTED 连接已改变，请重新读取上下文");
            if(!IsWrite(r.tool))return Read(d,a,r);
            CollabOps.Must(a.level>=Access.Propose&&a.lockMode!="read","READ_ONLY 当前为只读模式");
            CollabOps.Must(d.id==r.board&&c.id==r.canvas,"WRONG_TARGET 已切换蓝图或画布，先重新定位");
            CollabOps.Must(!string.IsNullOrWhiteSpace(r.requestId)&&r.requestId.Length<=120,"REQUEST_ID 需要唯一的 requestId");
            var key=r.actor+"|"+r.requestId; string stamp=CollabOps.Signature(r);
            var old=d.ai.receipts.LastOrDefault(x=>x.key==key);
            if(old!=null){
                CollabOps.Must(stamp==old.stamp,"KEY_CONFLICT 同一个请求 ID 被用于不同操作");
                var repeat=Header(d,a);repeat.result=old.result;repeat.code="REPLAY";repeat.message="已处理，未重复提交。请读取当前状态。";return repeat;
            }
            CollabOps.Must(d.revision==r.revision,"STALE 版本已变化，原有修改已保留。请重新读取并对比。");
            var copy=Item.Clone(d);string message="已记录";
            var result=Modify(copy,a,r,ref message);
            copy.ai.receipts.Add(new Receipt{key=key,stamp=stamp,result=result});
            copy.Validate();
            storage.Save(copy);
            d=copy;var response=Header(d,a);response.result=result;response.message=message;return response;
        }
        static string Modify(Document d,Access a,Call r,ref string msg){
            var c=d.Active;
            if(r.tool=="vb_begin"){
                CollabOps.Must(d.ai.Active==null,"ACTIVE_TASK 已有活动任务，先续作或结束它");
                CollabOps.Must(!string.IsNullOrWhiteSpace(r.title)&&CollabOps.Modes.Contains(r.mode)&&r.mode!="read","MODE 请选择正确的工作模式和任务标题");
                CollabOps.Must(a.lockMode==""||a.lockMode==r.mode,"MODE_LOCKED 用户已锁定工作模式");
                if(a.limited)CollabOps.Must(a.boundSheet==c.id&&a.frozen.Count>0,"SCOPE 请重新指定选区");
                var job=new Job{project=Source.SourceAccess.Project,title=Cut(r.title,160),actor=r.actor,sheet=c.id,mode=r.mode,last=CollabOps.Now(),origin=d.id,limited=a.limited,scope=new List<string>(a.frozen)};
                d.ai.jobs.Add(job);msg="任务已建立";return job.id;
            }
            var j=d.ai.jobs.SingleOrDefault(t=>t.id==r.task);
            CollabOps.Must(j!=null&&j.sheet==c.id&&j.origin==d.id,"WRONG_TASK 未找到对应蓝图和画布的任务");
            CollabOps.Must(string.IsNullOrEmpty(j.project)||j.project==Source.SourceAccess.Project,"WRONG_PROJECT 原任务属于其他工程副本");
            if(r.tool=="vb_batch"&&r.ops!=null&&r.ops.Any(x=>x.op=="sourceDraft"))CollabOps.Must(a.sources&&a.drafts,"DRAFT_PERMISSION 需用户在协作面板单独开启源码草案");
            if(r.tool=="vb_batch"&&r.ops!=null&&r.ops.Any(x=>x.op=="explain"))CollabOps.Must(a.sources,"SOURCE_PERMISSION 需要单独的源码片段授权");
            if(r.tool=="vb_resume"&&j.state=="paused"&&string.IsNullOrEmpty(j.actor))j.actor=r.actor;
            CollabOps.Must(j.actor==r.actor,"OWNER 该任务属于另一客户端，请在白板转交");
            CollabOps.Must(a.lockMode==""||a.lockMode==j.mode,"MODE_LOCKED 当前工作模式不允许此修改");
            CollabOps.Must(!a.limited||(j.limited&&j.scope.All(a.frozen.Contains)&&a.boundSheet==c.id),"SCOPE 已收窄授权，请重新建任务");
            j.last=CollabOps.Now();
            if(r.tool=="vb_resume"){
                CollabOps.Must(j.state=="paused"&&d.ai.Active==null,"CANNOT_RESUME 仅可恢复已暂停且不与活动任务冲突的任务");
                if(!string.IsNullOrEmpty(j.evidence)&&j.evidence!=Source.SourceAccess.Handoff(d,j))msg="交接过期，继续前请重新读取源码和答案";
                j.state="active";return j.id;
            }
            CollabOps.Must(j.state=="active"&&d.ai.Active==j,"PAUSED 任务已暂停或结束");
            if(r.tool=="vb_batch"){
                var plan=CollabOps.Plan(d,j,r,a.level==Access.Live);
                if(plan.strategy=="live"){CollabOps.Apply(d,j,plan);msg="新内容已实时添加";}
                else msg=plan.strategy=="branch"?"方案待另存副本":"草案待人工确认";
                j.sets.Add(plan);return plan.id;
            }
            if(r.tool=="vb_ask"){
                var id=r.target;
                CollabOps.Must(!string.IsNullOrWhiteSpace(r.text)&&InPage(d,c,id)&&CollabOps.InScope(d,c,j,id),"SCOPE 请选择有效的问题目标和文本");
                var q=new Inquiry{sheet=c.id,target=id,task=j.id,title=Cut(r.text,2500),author=j.actor,location=CollabOps.Caption(d,c,id),choices=(r.choices??Array.Empty<string>()).Take(10).Select(x=>Cut(x,150)).ToArray()};
                d.ai.questions.Add(q);msg="问题已送到白板";return q.id;
            }
            if(r.tool=="vb_process"){
                var q=d.ai.questions.SingleOrDefault(t=>t.id==r.question&&t.sheet==c.id);
                CollabOps.Must(q!=null&&(q.task==j.id||string.IsNullOrEmpty(q.task))&&q.state=="answered"&&q.answerVersion==r.answerVersion&&CollabOps.InScope(d,c,j,q.target),"ANSWER_CHANGED 请重新读取最新回答");
                CollabOps.Must(!string.IsNullOrWhiteSpace(r.text),"EMPTY 需要填写处理说明");
                q.response=Cut(r.text,2800);q.state="processed";msg="处理意见已记录，等待用户确认";return q.id;
            }
            CollabOps.Must(r.tool=="vb_progress","UNKNOWN_TOOL");
            CollabOps.Must(r.step>=0&&r.total>=r.step,"PROGRESS 步数不正确");
            j.evidence=Source.SourceAccess.Handoff(d,j);j.step=r.step;j.total=r.total;j.handoff=Cut(r.text,4000);
            if(r.state=="paused"||r.state=="finished")j.state=r.state;
            msg="任务进度已保存";return j.id;
        }
        static bool InPage(Document d,Sheet c,string id)=>CollabOps.Owner(d,c,id)!=null||c.wires.Any(x=>x.id==id);
    }
}
