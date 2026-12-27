using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;

namespace VibeBlueprint.Source {
    public static class SourceAccess {
        public static string Project=>SourceMap.Digest(Path.GetFullPath(".").Replace('\\','/').TrimEnd('/').ToUpperInvariant()).Substring(0,24);
        public static void Fresh(SourceMap map,Part part){
            Item.Require(map!=null&&part!=null&&!IndexSession.Stale&&!IndexSession.Busy,"SOURCE_STALE 请先重扫或解决歧义");
            var seen=new HashSet<int>();var queue=new Queue<int>();queue.Enqueue(part.file);
            foreach(var u in part.links)foreach(var k in u.ids)queue.Enqueue(map.db.parts[k].file);
            while(queue.Count>0){
                int i=queue.Dequeue();
                if(!seen.Add(i))continue;
                var f=map.db.files[i];string path=Scan.Disk(f.path);
                Item.Require(path!=null&&File.Exists(path)&&SourceMap.Stamp(path)==f.stamp,"SOURCE_STALE "+f.path+" 已变化，请重扫后再确认");
                foreach(var u in map.Members(map.db.parts.First(p=>p.file==i)).First().links)
                    if(u.kind=="Include")foreach(int k in u.ids)queue.Enqueue(map.db.parts[k].file);
            }
        }
        public static void Read(Document d,Access a,Call call,Envelope result){
            var p=CollabOps.Owner(d,d.Active,call.target);
            CollabOps.Must(p!=null&&a.Permit(d,p.id,true),"SCOPE 只能访问授权画布中的摆放");
            var n=d.Of(p);
            var map=IndexSession.Map;
            foreach(var anchor in n.anchors.Where(v=>string.IsNullOrEmpty(call.other)||call.other==v.id)){
                var r=anchor.basis;
                var diff=map?.Compare(n,anchor);
                var row=new Summary{id=anchor.id,kind="source",definition=n.id,name=r.name,signature=Gateway.Cut(r.signature),file=r.Position,condition=r.condition,
                    status=IndexSession.Stale?"索引过期":diff?.state??"未扫描",text=diff?.why??"请先扫描",symbol=r.key};
                row.role="严格度 · "+Managed.Policy.Names[Managed.Policy.Level(d,n)];
                if(Managed.Policy.Level(d,n)==3){
                    row.note="缺失 "+Managed.Policy.Missing(n);
                    if(n.rules.confirmed!=Managed.Policy.Fingerprint(n))row.status+=" · STRICT_ASK 待补齐或复核";
                }
                result.rows.Add(row);
                if(!a.sources||diff?.current==null||IndexSession.Stale||IndexSession.Busy)continue;
                Fresh(map,diff.current);
                row.evidence=map.Evidence(diff,n);row.source=map.Label(diff.current);
                row.note=Gateway.Cut(row.note+" "+Anchor.Design(n),1400);row.args=Gateway.Cut(diff.current.context,600);
                if(call.other==anchor.id){
                    string body=call.mode=="base"?r.snippet:map.Raw(diff.current);
                    int index=Math.Min(body.Length,Math.Max(0,call.offset));
                    if(index>0&&index<body.Length&&char.IsLowSurrogate(body[index]))index--;
                    int length=Math.Min(3200,body.Length-index);
                    if(length>0&&char.IsHighSurrogate(body[index+length-1]))length--;
                    row.text=body.Substring(index,length);result.more=body.Length-index-length;result.result=(index+length).ToString();
                }
            }
            result.message=a.sources?"只读 · 仅有 evidence 时可提交解释，分歧需用户核对。":"片段未授权 · 用户可在 AI 协作中单独开启。";
        }
        public static void Explain(Node n,Operation op,Job job,Proposal set) {
            var anchor=n.anchors.SingleOrDefault(a=>a.id==op.source);
            var map=IndexSession.Map;
            CollabOps.Must(anchor!=null&&map!=null&&!IndexSession.Busy,"SOURCE_REQUIRED 需要已索引锚点");
            var diff=map.Compare(n,anchor);
            Fresh(map,diff.current);
            CollabOps.Must(op.data==map.Evidence(diff,n),"SOURCE_CHANGED 解释依赖已变化，保留原文并重新读取");
            CollabOps.Must(!string.IsNullOrWhiteSpace(op.value)&&op.value.Length<=6000,"BAD_EXPLANATION 解释不能为空或超过 6000 字");
            var block=n.Add("Markdown","AI 推断 · "+job.actor+" · "+anchor.basis.name,op.value);
            anchor.notes.Add(new Explanation{actor=job.actor,job=job.id,evidence=op.data,text=op.value,when=CollabOps.Now(),block=block.id});
            set.descriptions.Add("AI 补充解释 · "+map.Label(diff.current)+" · "+diff.state+"\n"+op.value);
        }
        public static void VerifyProposal(Node old,Node next){
            foreach(var a in next.anchors??new List<Anchor>()){
                var prior=old.anchors?.Find(v=>v.id==a.id);
                foreach(var e in a.notes.Where(v=>prior?.notes?.Any(x=>x.id==v.id)!=true)){
                    var m=IndexSession.Map;
                    var change=m?.Compare(next,a);
                    Fresh(m,change?.current);
                    Item.Require(e.evidence==m.Evidence(change,next),"SOURCE_CHANGED 提案依赖已过期，保留当前笔记。");
                }
            }
        }
        public static string Handoff(Document d,Job j) {
            var selected=d.Active.places.Where(x=>!j.limited||j.scope.Contains(x.id)).Select(p=>p.node).Distinct();
            var parts=new List<string>();
            foreach(string id in selected){
                var n=d.Get(id);if(n==null)continue;
                foreach(var a in n.anchors) {
                    var m=IndexSession.Map;var c=m?.Compare(n,a);
                    parts.Add(a.id+"="+(c?.current==null||IndexSession.Stale?"待复核":m.Evidence(c,n)));
                }
            }
            parts.AddRange(d.ai.questions.Where(q=>q.task==j.id).Select(q=>q.id+"="+q.answerVersion));
            return parts.Count==0?"":SourceMap.Digest(string.Join(";",parts.OrderBy(x=>x)));
        }
    }
}
