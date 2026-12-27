using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor;

namespace VibeBlueprint
{
    public partial class VibeWindow
    {
        bool IsIncluded(Place p)=>!strong||trail.nodes.Contains(p.id);
        bool Compact=>density==1||density==0&&Z<.52f||density==3&&Z<.52f;
        bool AutoDetail=>density==3&&Z>1.17f;
        IEnumerable<Content> Blocks(Place p,Node n)=>n.blocks.Where(b=>b.visible||((p.expanded||AutoDetail)&&!b.folded));
        bool HasMeta(Place p,Node n)=>!string.IsNullOrEmpty(p.role)||!string.IsNullOrEmpty(p.args)||!string.IsNullOrEmpty(p.step)||!string.IsNullOrEmpty(n.file)||!string.IsNullOrEmpty(n.stage)||!string.IsNullOrEmpty(p.condition)||!string.IsNullOrEmpty(p.before)||!string.IsNullOrEmpty(p.after);
        string CardMeta(Place p,Node n){
            string text=Logic.Info(n,p,C.lens);
            return string.IsNullOrEmpty(text)?(C.lens==1?"未关联源码":n.stage+" "+n.passName+" "+Logic.Change(p)):text;
        }
        void Decorate(VisualElement card,Place p,Node n){
            if(!string.IsNullOrEmpty(n.stage))card.AddToClassList(n.stage=="CPU"?"processor":"graphics");
            if(p.role=="判断"||n.kind=="宏"||p.role=="循环入口")card.AddToClassList("decision");
            if(trail!=null){
                card.EnableInClassList("onTrail",trail.nodes.Contains(p.id));
                if(!trail.nodes.Contains(p.id))card.style.opacity=.24f;
            }
        }
        void DensityMenu(GenericMenu m){
            string[] names={"随缩放变化","固定概览","固定详细","放大时展开内容"};
            for(int i=0;i<names.Length;i++){
                int k=i;Opt(m,"阅读密度/"+names[k],()=>{density=k;mapDirty=true;DrawGraph();},density==i);
            }
            Opt(m,"查找节点和连线  Ctrl+F",StartSearch);m.AddSeparator("");
        }
        void PutEnum(VisualElement parent,string title,string value,string[] values,Action<string> set){
            Drop(parent,title+"    "+(string.IsNullOrEmpty(value)?"未记录":value)+"  ▾",m=>{
                foreach(var v in values)Opt(m,v==""?"清空":v,()=>Change("已更新"+title,()=>set(v)),value==v);
            },"action");
        }
        void WireLogic(Wire w){
            if(w.type=="自由"){props.Add(L("自由关系只供参考，不会加入追踪。","subtle",true));return;}
            if(!Logic.Dependency(w))props.Add(L("知识与引用关系不参与数据追踪。","subtle",true));
            Field(props,"条件、循环范围或帧差",w.condition,v=>w.condition=v);
            props.Add(B(w.unresolved?"待确认 · 点此纳入追踪":"标为待确认并跳过",()=>Change("已更新追踪边界",()=>w.unresolved=!w.unresolved),w.unresolved?"activeSmall":"tiny"));
            var row=Row(props);row.Add(B("去起点",()=>Locate(C.At(w.source)),"tiny"));row.Add(B("去终点",()=>Locate(C.At(w.target)),"tiny"));
        }
        void NodeLogic(Node n,Place p){
            var actions=Row(props);
            actions.Add(B("上游",()=>TraceFrom(p.id,"up"),"pathButton"));
            actions.Add(B("下游",()=>TraceFrom(p.id,"down"),"pathButton"));
            actions.Add(B("追踪到…",()=>BeginRoute(p),"pathButton"));
            if(trail!=null)actions.Add(B("退出",LeaveRoute,"tiny"));
            if(HasMeta(p,n)){
                string line=string.Join("   ·   ",new[]{p.step,p.role,p.args}.Where(s=>!string.IsNullOrWhiteSpace(s)));
                if(line!="")props.Add(L(line,"accent",true));
                if(!string.IsNullOrEmpty(p.condition))props.Add(L("条件    "+p.condition,"body",true));
                if(Logic.Change(p)!="")props.Add(L(Logic.Change(p),"valueDelta",true));
                if(C.lens!=0){
                    var line2=string.Join(" · ",new[]{n.stage,n.passName,n.threads,n.macro}.Where(x=>!string.IsNullOrEmpty(x)));
                    if(line2!="")props.Add(L(line2,"body",true));
                }
            }
            if(C.lens==1)props.Add(L(string.IsNullOrEmpty(n.file)?"尚未关联文件":"手工标注 · "+n.file+"\n"+n.signature,"subtle",true));
            if(n.blocks.Count>0)props.Add(B(p.expanded?"收起这一次的内容":"在图上展开这一次",()=>Change("仅更新当前摆放",()=>p.expanded=!p.expanded),"action"));
            var others=doc.sheets.SelectMany(s=>s.places.Where(a=>a.node==n.id&&a!=p).Select(a=>new{sheet=s,place=a})).ToList();
            if(others.Count>0)Drop(props,"定位其他用法    "+others.Count+"  ▾",m=>{
                foreach(var v in others.Take(100)){
                    var q=v.place;var s=v.sheet;
                    Opt(m,Short(s.name)+" /"+Short(q.role+"  "+q.args+"  "+q.step)+"  #"+q.id.Substring(0,Math.Min(q.id.Length,6)),()=>Jump(s.id,q.id));
                }
            },"action");
            var instance=new Foldout{text="本次调用与值变化",value=false};props.Add(instance);
            instance.Add(L("独立摆放 · "+p.id.Substring(0,Math.Min(8,p.id.Length)),"subtle"));
            PutEnum(instance,"作用",p.role,Logic.Roles,x=>p.role=x);
            Field(instance,"步骤编号",p.step,x=>p.step=x);
            Field(instance,"调用点、实参或变量",p.args,x=>p.args=x);
            Field(instance,"进入条件或跳转目标",p.condition,x=>p.condition=x);
            Field(instance,"之前的值或表达式",p.before,x=>p.before=x);
            Field(instance,"之后的值或表达式",p.after,x=>p.after=x);
            var common=new Foldout{text="定义与运行阶段",value=false};props.Add(common);
            common.Add(L("同一份定义的所有用法共享这些信息。文件名只作手工记录。","subtle",true));
            PutEnum(common,"阶段",n.stage,Logic.Stages,x=>n.stage=x);
            Field(common,"文件或模块",n.file,x=>n.file=x);Field(common,"签名",n.signature,x=>n.signature=x);
            Field(common,"Pass 或 Kernel",n.passName,x=>n.passName=x);
            Field(common,"线程组",n.threads,x=>n.threads=x);Field(common,"宏与关键字",n.macro,x=>n.macro=x);
        }
    }
}
