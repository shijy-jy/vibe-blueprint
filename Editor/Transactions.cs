using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace VibeBlueprint
{
    public static partial class CollabOps
    {
        static void Replace<T>(List<T> list,Patch p,bool undo) where T:Item {
            string old=undo?p.after:p.before, update=undo?p.before:p.after;
            int i=list.FindIndex(item=>item.id==p.id);
            string current=i<0?"":JsonUtility.ToJson(list[i]);
            if(!string.IsNullOrEmpty(old)&&old!=current)old=JsonUtility.ToJson(JsonUtility.FromJson<T>(old));
            Must(old==current,"CONFLICT 目标已变，保留当前内容。请让 AI 重新读取后提出新方案。");
            if(string.IsNullOrEmpty(update)){list.RemoveAt(i);return;}
            var v=JsonUtility.FromJson<T>(update);
            Must(v!=null&&v.id==p.id,"INVALID_PATCH 无效的修改记录");
            if(i<0)list.Add(v);else list[i]=v;
        }
        // Called only on an isolated working copy. Commit the validated copy once.
        public static void Apply(Document d,Job job,Proposal set,bool undo=false){
            var c=d.sheets.Find(x=>x.id==job.sheet);
            Must(c!=null,"MISSING 原画布不存在");
            foreach(var edit in set.delta){
                if(edit.kind=="node"){
                    if(job.limited)Must(d.sheets.SelectMany(x=>x.places).Where(x=>x.node==edit.id).All(x=>job.scope.Contains(x.id)),
                        "OUT_OF_SCOPE 共享范围发生变化，请重新确认影响范围");
                    foreach(var p in c.places.Where(x=>x.node==edit.id)){
                        EnsureUnlocked(d,c,p,"content",true);
                        if(!string.IsNullOrEmpty(edit.before)&&!string.IsNullOrEmpty(edit.after)){
                            var a=JsonUtility.FromJson<Node>(edit.before);
                            var b=JsonUtility.FromJson<Node>(edit.after);
                            if(!undo){
                                var target=d.Get(a.id);
                                if(Managed.Policy.Level(d,target)==3){
                                    Managed.Policy.Allow(d,target);
                                    Must(Managed.Policy.Equations(a)==Managed.Policy.Equations(b),"STRICT_FORMULA 原公式需保留并由用户确认");
                                }
                                foreach(var s in b.suggestions??new List<Managed.CodeSuggestion>()){
                                    if(a.suggestions?.Any(x=>x.id==s.id)==true)continue;
                                    Managed.Policy.Allow(d,target,true);
                                    var anchor=target.anchors.Single(x=>x.id==s.anchor);
                                    var map=Source.IndexSession.Map;
                                    var diff=map?.Compare(target,anchor);
                                    Source.SourceAccess.Fresh(map,diff?.current);
                                    Must(s.project==Source.SourceAccess.Project&&s.version==map.File(diff.current).stamp&&!diff.changed&&s.evidence==map.Evidence(diff,target),"SOURCE_CHANGED 草案依据已变");
                                }
                                Source.SourceAccess.VerifyProposal(a,b);
                            }
                            if(!a.ports.Select(x=>x.id+x.name).SequenceEqual(b.ports.Select(x=>x.id+x.name)))EnsureUnlocked(d,c,p,"structure",true);
                        }
                    }
                    if(!undo&&edit.before!=""&&!c.places.Any(x=>x.node==edit.id))throw new InvalidOperationException("CONFLICT 原摆放已移除");
                }else if(edit.kind=="place"){
                    var p=c.At(edit.id);
                    var expected=undo?edit.after:edit.before;
                    var next=undo?edit.before:edit.after;
                    var prior=string.IsNullOrEmpty(expected)?null:JsonUtility.FromJson<Place>(expected);
                    var updated=string.IsNullOrEmpty(next)?null:JsonUtility.FromJson<Place>(next);
                    if(p!=null&&prior!=null){
                        if(updated==null||prior.x!=updated.x||prior.y!=updated.y||prior.parent!=updated.parent)EnsureUnlocked(d,c,p,"position");
                        if(updated==null||prior.parent!=updated.parent)EnsureUnlocked(d,c,p,"structure");
                        if(updated!=null&&(prior.note!=updated.note||prior.role!=updated.role||prior.step!=updated.step||prior.args!=updated.args||prior.condition!=updated.condition||prior.before!=updated.before||prior.after!=updated.after))EnsureUnlocked(d,c,p,"content");
                    }
                    if(updated!=null&&!string.IsNullOrEmpty(updated.parent)&&(prior==null||prior.parent!=updated.parent)){
                        var group=c.At(updated.parent);
                        if(group!=null)EnsureUnlocked(d,c,group,"structure");
                    }
                }else if(edit.kind=="wire"){
                    var sample=JsonUtility.FromJson<Wire>(edit.before!=""?edit.before:edit.after);
                    foreach(var id in new[]{sample.source,sample.target}){
                        var place=c.At(id);
                        if(place!=null)EnsureUnlocked(d,c,place,(edit.before==""||edit.after=="")?"structure":"content");
                    }
                }else throw new InvalidOperationException("未知修改类型");
            }
            foreach(var edit in set.delta){
                if(edit.kind=="node")Replace(d.nodes,edit,undo);
                if(edit.kind=="place")Replace(c.places,edit,undo);
                if(edit.kind=="wire")Replace(c.wires,edit,undo);
            }
            d.Validate();
            set.state=undo?"undone":"accepted";
        }
        public static void Rollback(Document d,string jobId){
            var j=d.ai.jobs.Single(x=>x.id==jobId);
            Must(j.sets.Any(x=>x.state=="accepted"),"没有可回退的修改");
            foreach(var p in j.sets.AsEnumerable().Reverse()){
                if(p.state=="accepted")Apply(d,j,p,true);
                else if(p.state=="pending")p.state="rejected";
            }
            j.state="undone"; j.last=Now();
        }
        public static Document Branch(Document source,string jobId,string setId){
            var fork=Item.Clone(source);
            var j=fork.ai.jobs.Single(x=>x.id==jobId);var proposal=j.sets.Single(x=>x.id==setId);
            Must(proposal.state=="pending","该提案已处理");
            Apply(fork,j,proposal);
            fork.id=Item.Key();fork.revision=0;fork.title=source.title+" · "+proposal.title;
            fork.ai=new Collaboration();
            fork.migration="方案副本 · "+source.title+" / r"+source.revision+" / "+j.actor+" / "+proposal.title;
            fork.Validate();return fork;
        }
        public static void Answer(Inquiry q,string answer){
            Must(!string.IsNullOrWhiteSpace(answer),"请填写或选择回答");
            q.answer=answer;q.answerVersion++;q.state="answered";q.response="";
        }
        public static string Signature(Call r){
            string session=r.session,client=r.client;r.session="";r.client="";
            string json=JsonUtility.ToJson(r);r.session=session;r.client=client;
            using(var hasher=System.Security.Cryptography.SHA256.Create()){
                return Convert.ToBase64String(hasher.ComputeHash(System.Text.Encoding.UTF8.GetBytes(json)));
            }
        }
        public static void Upgrade(Document d){if(d.ai==null)d.ai=new Collaboration();}
        public static string ToLabel(string state){
            switch(state){
                case "open":return "待回答"; case "answered":return "已答 · 待 AI 处理";
                case "later":return "稍后处理";case "processed":return "已处理 · 待确认";case "closed":return "已解决";
                case "active":return "进行中";case "finished":return "已完成";case "paused":return "已暂停";
                case "accepted":return "已采纳"; case "rejected":return "已拒绝";case "undone":return "已回退";
                case "branched":return "已另存方案";case "pending":return "待审批";
                default:return state;
            }
        }
    }
}
