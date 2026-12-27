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
        [NonSerialized] Dictionary<string,Vector2> previewLayout;
        [NonSerialized] Trail trail;
        [NonSerialized] Arrangement tempView;
        [NonSerialized] Sheet viewing;
        [NonSerialized] VisualElement lensTabs,routeBar;
        [NonSerialized] readonly Stack<string[]> returnTo=new Stack<string[]>();
        string routeStart="";
        bool strong,logicOpen;
        int density;
        float ViewX{get=>tempView?.x??C.panX;set{if(tempView==null)C.panX=value;else tempView.x=value;}}
        float ViewY{get=>tempView?.y??C.panY;set{if(tempView==null)C.panY=value;else tempView.y=value;}}
        float ViewZoom{get=>tempView?.zoom??C.zoom;set{if(tempView==null)C.zoom=value;else tempView.zoom=value;}}
        bool ViewFit{get=>tempView?.fit??C.fitView;set{if(tempView==null)C.fitView=value;else tempView.fit=value;}}
        void ViewTouch(){if(tempView==null)Touch();}
        public void OpenLogic(){if(readied){aiView=false;hideRight=false;Responsive();Refresh();}}
        Arrangement Plan(int lens){
            var a=C.layouts.Find(v=>v.lens==lens);
            if(a==null){a=new Arrangement{lens=lens,fit=true};C.layouts.Add(a);}
            return a;
        }
        Vector2 Pos(Place p){
            if(previewLayout!=null&&previewLayout.TryGetValue(p.id,out var pos))return pos;
            var s=C.lens==0?null:C.layouts.Find(v=>v.lens==C.lens)?.Find(p.id);
            return s==null?new Vector2(p.x,p.y):new Vector2(s.x,s.y);
        }
        void MoveTo(Place p,Vector2 pos){
            if(C.lens==0){p.x=pos.x;p.y=pos.y;}
            else Plan(C.lens).Set(p.id,pos);
        }
        void ResetTrail(){
            previewLayout=null;tempView=null;strong=false;trail=null;routeStart="";logicOpen=false;mapDirty=true;
        }
        void EnsureLens(){
            if(viewing!=C)tiles=null;
            if(viewing!=C){
                if(viewing==null||viewing.id!=C.id)ResetTrail();
                else{previewLayout=null;tempView=null;strong=false;RecheckTrail();}
                viewing=C;mapDirty=true;
            }
            if(lensTabs!=null)for(int i=0;i<lensTabs.childCount;i++)lensTabs[i].EnableInClassList("currentLens",i==C.lens);
        }
        void SwitchLens(int lens){
            if(lens==C.lens||mode!="")return;
            EndText();TakeControl(true);StopPreview();pending=null;freeSource=null;redirect=null;
            var was=Plan(C.lens);was.zoom=C.zoom;was.x=C.panX;was.y=C.panY;was.fit=C.fitView;
            var next=Plan(lens);
            if(lens!=0&&next.slots.Count==0){
                var result=Logic.Arrange(doc,C,lens,R);foreach(var v in result)next.Set(v.Key,v.Value);
            }
            C.lens=lens;C.zoom=next.zoom;C.panX=next.x;C.panY=next.y;C.fitView=next.fit;
            mapDirty=true;Touch();if(C.fitView||C.zoom<=0)Reframe();
            else if(P!=null&&!InFrame(P)&&board.contentRect.width>10){
                var center=board.contentRect.center-R(P).center*Z;C.panX=center.x;C.panY=center.y;
            }
            Refresh();Say(lens==1?"按手工记录的文件与符号组织 · 未读取项目源码":lens==2?"按依赖排列 · 连线表示设计，未采集 GPU 数据":"已回到功能逻辑");
        }
        bool InFrame(Place p)=>new Rect(Vector2.zero,board.contentRect.size).Contains(ScreenPos(R(p).center));
        void SetupLenses(){
            lensTabs=Box("lenses");top.Add(lensTabs);
            string[] tips={"功能逻辑 · 保留手工排列","代码结构 · 依文件与符号排列","数据与执行 · 按已知依赖排列"};
            for(int i=0;i<3;i++){int a=i;lensTabs.Add(B(Logic.Views[i],()=>SwitchLens(a),"lens",tips[i]));}
        }
        void StopPreview(){
            previewLayout=null;tempView=null;strong=false;mapDirty=true;
        }
        void PreviewLayout(bool focus){
            EndText();TakeControl(true);StopPreview();
            if(focus&&(trail==null||!trail.reached))return;
            strong=focus;var keep=focus?trail.nodes:null;
            previewLayout=Logic.Arrange(doc,C,focus?2:C.lens,R,keep);
            tempView=new Arrangement{fit=true};mapDirty=true;Reframe();Refresh();
        }
        void ConfirmLayout(){
            if(previewLayout==null||strong)return;
            var data=previewLayout;StopPreview();
            Change("已应用当前视图布局，可撤销",()=>{
                foreach(var p in C.places)if(!p.locked&&data.TryGetValue(p.id,out var pos))MoveTo(p,pos);
                C.zoom=0;C.fitView=true;
            });
        }
        void LeaveRoute(){ResetTrail();Refresh();Say("已退出追踪和临时布局");}
        void BeginRoute(Place p){ResetTrail();routeStart=p.id;Refresh();Say("点击另一个节点，追踪从这里到那里的路径");}
        void TraceFrom(string id,string dir,string end=""){
            StopPreview();routeStart="";trail=Logic.Trace(C,id,dir,end);Refresh();
            Say(trail.Summary+(trail.skipped>0?" · 跳过 "+trail.skipped+" 条非计算关系":""));
        }
        void RecheckTrail(){
            if(trail!=null){
                if(C.At(trail.start)==null||trail.direction=="between"&&C.At(trail.goal)==null)ResetTrail();
                else trail=Logic.Trace(C,trail.start,trail.direction,trail.goal);
            }
        }
        void SaveRoute(){
            if(trail==null||!trail.reached)return;
            var from=C;var result=trail;
            var positions=from.places.Where(p=>result.nodes.Contains(p.id)).ToDictionary(p=>p.id,p=>Pos(p));
            Change("已另存追踪画布 · 共享原节点定义，独立保存摆放和连线",()=>{
                Logic.SaveTrail(doc,from,result,p=>positions[p.id]);SelectDefault();ResetTrail();
            });
        }
        void RouteMenu(GenericMenu m){
            Opt(m,"追踪上游",P==null?(Action)null:()=>TraceFrom(picked,"up"));
            Opt(m,"追踪下游",P==null?(Action)null:()=>TraceFrom(picked,"down"));
            Opt(m,"从这里到另一节点…",P==null?(Action)null:()=>BeginRoute(P));
            if(selected.Count==2)Opt(m,"由另一个选中节点到此处",()=>TraceFrom(selected.First(i=>i!=picked),"between",picked));
            Opt(m,"自动排列预览",()=>PreviewLayout(false));
            if(trail!=null||previewLayout!=null||routeStart!="")Opt(m,"返回原图",LeaveRoute);
            if(returnTo.Count>0)Opt(m,"返回调用点",ReturnCall);
            Opt(m,"打开时序云示例",()=>Switch(LogicExample.Create()));
        }
        void RouteControls(){
            if(routeBar==null)return;
            routeBar.Clear();routeBar.style.display=DisplayStyle.Flex;
            if(routeStart!="")routeBar.Add(L("点选终点 · Esc 取消","routeText"));
            else if(previewLayout!=null&&!strong){
                routeBar.Add(L("排列预览 · 保留组与锁","routeText"));
                routeBar.Add(B("应用",ConfirmLayout,"activeSmall"));
            }else if(trail!=null){
                var line=L(trail.Summary,"routeText");line.tooltip=string.Join("\n",trail.notes);routeBar.Add(line);
                if(trail.reached){
                    routeBar.Add(B(strong?"还原排列":"只看路径",()=>{if(strong){StopPreview();Refresh();}else PreviewLayout(true);},"activeSmall"));
                    routeBar.Add(B("另存画布",SaveRoute,"tiny"));
                }
                routeBar.Add(B("查看步骤",()=>{aiView=false;hideRight=false;logicOpen=true;Responsive();Inspect();},"tiny"));
            }else if(returnTo.Count>0){
                routeBar.Add(B("‹ 返回调用点",ReturnCall,"activeSmall"));
                routeBar.Add(L("当前为共享定义内部的推演","routeText"));return;
            }else{routeBar.style.display=DisplayStyle.None;return;}
            routeBar.Add(B("退出",LeaveRoute,"tiny"));
        }
        void ReturnCall(){
            if(returnTo.Count==0)return;var back=returnTo.Pop();
            var c=doc.sheets.Find(v=>v.id==back[0]);if(c==null)return;
            Navigate(c);var p=c.At(back[1]);if(p!=null){SelectOnly(p);if(!InFrame(p))Locate(p);else Refresh();}
        }
        void TrailInspector(){
            if(trail==null||!logicOpen||aiView)return;
            props.Add(L(trail.reason,"sectionTitle",true));
            props.Add(L("按结构追踪，条件尚未求值。重复到达的对象只展开一次。","subtle",true));
            if(trail.skipped>0||trail.unknown>0)props.Add(L("跳过非计算关系 "+trail.skipped+" 条，待确认 "+trail.unknown+" 条。","subtle",true));
            var edges=C.wires.ToDictionary(v=>v.id);
            int i=0;
            foreach(var id in trail.order.Take(60)){
                if(!edges.TryGetValue(id,out var w))continue;
                var title=(++i)+"   "+Logic.Caption(doc,C.At(w.source))+" → "+Logic.Caption(doc,C.At(w.target));
                var b=B(title,()=>Jump(C.id,id),"option");b.style.whiteSpace=WhiteSpace.Normal;props.Add(b);
                props.Add(L(w.type+"   "+w.condition+"  "+w.text,"subtle",true));
            }
            if(trail.order.Count>60)props.Add(L("显示前 60 条，缩小范围可查看局部。","subtle",true));
            props.Add(B("收起步骤",()=>{logicOpen=false;Inspect();},"flat"));props.Add(Box("rule"));
        }
    }
}
