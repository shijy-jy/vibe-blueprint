using System;
using System.Linq;
using UnityEditor;
using UnityEngine.UIElements;

namespace VibeBlueprint
{
    public partial class VibeWindow
    {
        void HistorySwitch(string title){
            props.Add(B(showOld?"只看待处理":title,()=>{showOld=!showOld;Inspect();},"tiny"));
        }
        void Proposals(){
            HistorySwitch("显示已处理提案");
            int count=0;
            foreach(var j in doc.ai.jobs.AsEnumerable().Reverse())foreach(var p in j.sets.AsEnumerable().Reverse()){
                bool pendingSet=p.state=="pending";if(!pendingSet&&!showOld)continue;
                count++;var card=Box("review");props.Add(card);
                card.Add(L(CollabOps.ToLabel(p.state)+"   /   "+(p.strategy=="branch"?"建议另存":p.strategy=="live"?"实时新增":"修改草案"),"accent"));
                card.Add(L(p.title,"sectionTitle",true));
                card.Add(L((string.IsNullOrEmpty(p.author)?j.actor:p.author)+"  ·  "+j.title+"  /  "+(doc.sheets.Find(x=>x.id==j.sheet)?.name??"原画布"),"subtle",true));
                bool big=p.descriptions.Sum(x=>x.Length)>650||p.descriptions.Count>4;
                bool full=expandedSet==p.id||!big;
                foreach(var text in p.descriptions.Take(full?p.descriptions.Count:3)){
                    card.Add(L(full?text:Gateway.Cut(text,190),"body",true));
                    card.Add(Box("spacer"));
                }
                if(big)card.Add(B(full?"收起":"查看全部 "+p.descriptions.Count+" 条",()=>{expandedSet=full?"":p.id;Inspect();},"action"));
                var first=p.delta.FirstOrDefault(x=>!string.IsNullOrEmpty(x.before))??p.delta.FirstOrDefault();
                if(first!=null&&(pendingSet?first.before!="":p.state=="accepted"))card.Add(B("定位相关对象",()=>Jump(j.sheet,first.id),"tiny"));
                if(pendingSet){
                    card.Add(B("复制修改详情",()=>{EditorGUIUtility.systemCopyBuffer=string.Join("\n\n",p.descriptions);Say("已复制修改详情");},"tiny"));
                    var row=Row(card);
                    row.Add(B("采纳",()=>Accept(j.id,p.id),"primary"));
                    row.Add(B("另存方案",()=>Fork(j.id,p.id),"action"));
                    row.Add(B("拒绝",()=>Human("已拒绝，本图未改动",d=>SetOf(d,j.id,p.id).state="rejected"),"tiny"));
                }
                if(p.state=="branched")card.Add(B("打开方案副本",()=>TryFile(()=>Switch(shelf.Open(p.branch,out _))),"action"));
            }
            if(count==0)props.Add(L("暂无待处理提案。发给 AI 的修改请求会出现在这里。","subtle",true));
        }
        static Job JobOf(Document d,string id)=>d.ai.jobs.Single(x=>x.id==id);
        static Proposal SetOf(Document d,string job,string id)=>JobOf(d,job).sets.Single(x=>x.id==id);
        void Accept(string job,string set){
            Human("已采纳，可在任务中整批回退",d=>{
                var s=SetOf(d,job,set);CollabOps.Must(s.state=="pending","这条提案已处理");
                CollabOps.Apply(d,JobOf(d,job),s);
            });
        }
        void Fork(string job,string set){
            TryFile(()=>{
                EndText();if(dirty&&!Save())return;
                var fork=CollabOps.Branch(doc,job,set);
                shelf.Save(fork,true);
                if(Human("已保存独立方案",d=>{var p=SetOf(d,job,set);p.branch=fork.id;p.state="branched";}))
                    Switch(fork,"已打开独立方案，原图保留在蓝图菜单");
            });
        }
        void Inquiries(){
            if(questionFocus!="")props.Add(B("查看全部位置",()=>{questionFocus="";Inspect();},"action"));
            HistorySwitch("显示已解决的问题");
            int count=0;
            foreach(var q in doc.ai.questions.AsEnumerable().Reverse().OrderBy(v=>v.state=="closed"?2:v.state=="later"?1:0)){
                if(!showOld&&q.state=="closed")continue;
                if(questionFocus!=""&&(q.sheet!=C.id||q.target!=questionFocus&&CollabOps.Owner(doc,C,q.target)?.id!=questionFocus))continue;
                count++;var card=Box("review");props.Add(card);
                var line=Row(card);line.Add(L(CollabOps.ToLabel(q.state),"accent"));line.Add(Box("grow"));
                line.Add(B("定位",()=>Jump(q.sheet,q.target),"tiny"));
                card.Add(L(q.location+"  ·  "+q.author,"subtle",true));
                card.Add(L(q.title,"body",true));
                if(q.answer!="")card.Add(L("你的回答   "+q.answer,"accent",true));
                if(q.response!="")card.Add(L("处理意见   "+q.response,"body",true));
                Action<string> state=s=>Human("问题状态已更新",d=>{
                    var a=d.ai.questions.Single(x=>x.id==q.id);
                    a.state=s=="open"&&a.answer!=""?"answered":s;
                    if(s=="open")a.response="";
                });
                if(q.state=="closed"){card.Add(B("重新打开",()=>state("open"),"action"));continue;}
                if(q.author=="本地演练")card.Add(L("预设演练不会自动回复。回答后可切换到「提案」。","subtle",true));
                var f=Compose(card,q.id,q.answer);
                foreach(var choice in q.choices){
                    var b=B(choice,()=>{f.value=choice;f.Focus();},"option");b.style.whiteSpace=WhiteSpace.Normal;
                    card.Insert(card.childCount-1,b);
                }
                card.Add(L("选择一项或自由填写，再提交。","subtle",true));
                var controls=Row(card);
                controls.Add(B(q.answer==""?"提交回答":"更新回答",()=>AnswerNow(q.id,f.value),"primary"));
                if(q.state=="open")controls.Add(B("稍后",()=>state("later"),"tiny"));
                if(q.state=="later")controls.Add(B("恢复",()=>state("open"),"tiny"));
                controls.Add(B("已解决",()=>state("closed"),"tiny"));
            }
            if(count==0)props.Add(L("没有待回答的问题。AI 可把问题挂到节点、端口、内容块或连线上。","subtle",true));
        }
        void AnswerNow(string id,string value){
            if(Human("已提交，外部 AI 下次查询时可读",d=>CollabOps.Answer(d.ai.questions.Single(q=>q.id==id),value)))drafts.Remove(id);
        }
        void Jobs(){
            if(doc.ai.jobs.Count==0)props.Add(L("暂无任务。外部 AI 开始工作后，你可在这里查看进度、暂停并编辑交接内容。","subtle",true));
            foreach(var j in doc.ai.jobs.AsEnumerable().Reverse().OrderBy(t=>t.state=="active"?0:1)){
                var card=Box("review");props.Add(card);
                card.Add(L(CollabOps.ToLabel(j.state)+"   /   "+CollabOps.LocalMode(j.mode)+(j.total>0?"    "+j.step+" / "+j.total:""),"accent"));
                card.Add(L(j.title,"sectionTitle",true));
                card.Add(L((j.actor==""?"等待接手":j.actor)+"  ·  "+doc.sheets.Find(s=>s.id==j.sheet)?.name+(j.limited?"  /  固定选区":""),"subtle",true));
                if(j.sheet!=C.id)card.Add(B("切换到任务画布",()=>{var s=doc.sheets.Find(c=>c.id==j.sheet);if(s!=null)Navigate(s);},"action"));
                bool active=j.state=="active",paused=j.state=="paused";
                Action<string> phase=s=>Human("已更新任务",d=>{
                    var task=JobOf(d,j.id);
                    if(s=="active")CollabOps.Must(d.ai.Active==null&&task.origin==d.id,"有其他活动任务，或此记录来自副本");
                    task.state=s;task.last=CollabOps.Now();
                });
                if(active||paused){
                    var row=Row(card);
                    if(active)row.Add(B("暂停",()=>phase("paused"),"action"));
                    if(paused&&j.actor!=""&&doc.ai.Active==null&&j.origin==doc.id)row.Add(B("继续",()=>phase("active"),"action"));
                    row.Add(B("结束",()=>phase("finished"),"tiny"));
                    if(j.actor!=""&&j.origin==doc.id)row.Add(B("转交",()=>{
                        if(!EditorUtility.DisplayDialog("交接给其他客户端","任务将暂停，并关闭当前连接。重新授权后，下一位客户端可用 vb_resume 接手。","转交","取消"))return;
                        CloseGrant();Human("已暂停，请重新授权",d=>{var task=JobOf(d,j.id);task.actor="";task.state="paused";});
                    },"tiny"));
                }
                card.Add(L("交接内容","fieldName"));
                if(!string.IsNullOrEmpty(j.evidence)&&j.evidence!=Source.SourceAccess.Handoff(doc,j))
                    card.Add(L("交接待复核 · 源码或回答可能变化，请重新定位。","subtle",true));
                var f=Compose(card,j.id,j.handoff);
                Action<string> update=value=>{
                    drafts.Remove(j.id);
                    Human("已更新交接",d=>JobOf(d,j.id).handoff=value);
                };
                var edit=Row(card);edit.Add(B("保存交接",()=>update(f.value),"action"));edit.Add(B("清空",()=>update(""),"tiny"));
                int applied=j.sets.Count(p=>p.state=="accepted");
                card.Add(L("待审批 "+j.sets.Count(p=>p.state=="pending")+"    已采纳 "+applied+"    问题 "+doc.ai.questions.Count(q=>q.task==j.id),"subtle"));
                if(applied>0)card.Add(B("回退此任务的全部修改",()=>{
                    if(EditorUtility.DisplayDialog("回退整个任务","撤回此任务已采纳的修改并拒绝剩余草案。保留问答和交接。有冲突时整批停止。","确认回退","取消"))
                        Human("已回退任务",d=>CollabOps.Rollback(d,j.id));
                },"danger"));
            }
        }
    }
}
