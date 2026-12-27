using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace VibeBlueprint
{
    public partial class VibeWindow
    {
        Place Hit(Vector2 at,out Port socket){
            socket=null;
            var v=ToGraph(at);
            foreach(var p in drawn.AsEnumerable().Reverse().OrderBy(a=>doc.Of(a).kind=="分组"?1:0)){
                if(C.Hidden(p))continue;
                var r=R(p);
                if(!Compact&&!p.folded&&doc.Of(p).kind!="分组"){
                    foreach(var port in doc.Of(p).ports){
                        if(Vector2.Distance(at,Jack(p,port,port.output))<=Mathf.Max(8,7*Z)){
                            socket=port;return p;
                        }
                    }
                }
                if(r.Contains(v)&&(doc.Of(p).kind!="分组"||v.y<p.y+55||(v-r.max).magnitude<24))return p;
            }
            return null;
        }
        Wire HitEdge(Vector2 at){
            foreach(var w in drawnWires.AsEnumerable().Reverse()){
                Ends(w,out var start,out var finish);
                var path=Detour(w,start,finish);
                var middle=path!=null?(path[2]+path[3])*.5f:(start+finish)*.5f;
                if((Logic.Tag(w)!=""||w.note!=""||PromptAt(w.id))&&new Rect(middle-new Vector2(30,22),new Vector2(62,22)).Contains(at))return w;
                if(path!=null){
                    for(int j=1;j<path.Length;j++){
                        var dir=path[j]-path[j-1];
                        if((path[j-1]+dir*Mathf.Clamp01(Vector2.Dot(at-path[j-1],dir)/Mathf.Max(.001f,dir.sqrMagnitude))-at).sqrMagnitude<64)return w;
                    }
                    continue;
                }
                Vector2 delta=Bend(start,finish),prev=start;
                for(int i=1;i<=32;i++){
                    float t=i/32f,u=1-t;
                    Vector2 v=u*u*u*start+3*u*u*t*(start+delta)+3*u*t*t*(finish-delta)+t*t*t*finish;
                    var seg=v-prev;
                    if((prev+seg*Mathf.Clamp01(Vector2.Dot(at-prev,seg)/Mathf.Max(.001f,seg.sqrMagnitude))-at).sqrMagnitude<49)return w;
                    prev=v;
                }
            }
            return null;
        }
        Wire redirect;
        void Connect(Place p,Port input){
            var a=outlet;var o=pending;pending=null;var old=redirect;redirect=null;
            if(old!=null&&C.wires.Contains(old)){Change("连接已更新，批注已保留",()=>{Item.Require(a!=p,"请选择其他节点。");old.target=p.id;old.to=input.id;PickWire(old);});return;}
            Change("已连接，右侧可修改类型、解释和批注",()=>PickWire(C.Connect(a,o,p,input,"数据")));
        }
        void Down(MouseDownEvent e){
            if(e.target!=board||mode!="")return;
            board.Focus();EndText();TakeControl();
            mouse=down=e.localMousePosition;
            if(Clustered&&e.button==0&&PickCluster(mouse)){e.StopPropagation();return;}
            var p=Hit(mouse,out var port);
            if(e.button==0&&p!=null&&routeStart!=""){SelectOnly(p);TraceFrom(routeStart,"between",p.id);e.StopPropagation();return;}
            if(previewLayout!=null&&p!=null&&e.button==0){SelectOnly(p);Refresh();return;}
            if(e.button==1){redirect=null;pending=null;freeSource=null;MenuAt(p,p==null?HitEdge(mouse):null,mouse);e.StopPropagation();return;}
            if(e.button==2||e.altKey){mode="pan";panStart=Pan;}
            else if(freeSource!=null&&p!=null){
                var a=freeSource;freeSource=null;Change("已建立自由连线",()=>PickWire(C.Connect(a,null,p,null,"自由")));return;
            }
            else if(port!=null&&port.output){
                outlet=p;pending=port;redirect=null;freeSource=null;mode="wire";DrawGraph();
            }
            else if(port!=null&&pending!=null){Connect(p,port);return;}
            else if(p!=null){
                if(e.clickCount>1){Enter(p);return;}
                pending=null;freeSource=null;link=null;
                if((e.ctrlKey||e.shiftKey)&&selected.Contains(p.id)){
                    selected.Remove(p.id);picked=selected.FirstOrDefault();Refresh();return;
                }
                if(!e.ctrlKey&&!e.shiftKey&&!selected.Contains(p.id))selected.Clear();
                picked=p.id;selected.Add(p.id);Refresh();
                if(port!=null){Say("请先点击源节点的右侧输出端口");return;}
                dragBefore=JsonUtility.ToJson(doc);
                if(!p.folded&&!p.locked&&(ToGraph(mouse)-R(p).max).magnitude<22){
                    mode="size";dragTarget=p;initialSize=R(p).size;
                }else{
                    mode="drag";starts.Clear();
                    var ids=WithChildren(selected);
                    if(ids.Any(i=>C.At(i)?.locked==true)){Say("所选范围含位置锁，本次整组保持原位");mode="";return;}
                    foreach(var v in C.places.Where(v=>ids.Contains(v.id)&&!v.locked))starts[v]=R(v).position;
                }
            }else{
                var w=HitEdge(mouse);
                if(w!=null){PickWire(w);Refresh();return;}
                if(!e.ctrlKey)SelectOnly(null);
                mode=e.shiftKey?"box":"pan";panStart=Pan;paintedScale=0;Refresh();
            }
            board.CaptureMouse();e.StopPropagation();
        }
        static Rect BoxRect(Vector2 a,Vector2 b){return Rect.MinMaxRect(Math.Min(a.x,b.x),Math.Min(a.y,b.y),Math.Max(a.x,b.x),Math.Max(a.y,b.y));}
        void Move(MouseMoveEvent e){
            mouse=e.localMousePosition;
            var off=mouse-down;
            switch(mode){
                case "pan":if(off.sqrMagnitude>0)ViewFit=false;ViewX=panStart.x+off.x;ViewY=panStart.y+off.y;DrawGraph();break;
                case "box":
                    var a=BoxRect(mouse,down);selectionBox.style.display=DisplayStyle.Flex;
                    selectionBox.style.left=a.x;selectionBox.style.top=a.y;selectionBox.style.width=a.width;selectionBox.style.height=a.height;break;
                case "size":
                    mapDirty=true;dragTarget.w=Mathf.Clamp(initialSize.x+off.x/Z,160,1800);dragTarget.h=Mathf.Clamp(initialSize.y+off.y/Z,56,2600);
                    DrawGraph();break;
                case "drag":
                    foreach(var kv in starts)MoveTo(kv.Key,kv.Value+off/Z);mapDirty=true;
                    if(drawnWires.Any(w=>w.label!=""||w.note!=""||w.type!="数据"))DrawGraph();else PositionCards();break;
                default:
                    var hit=Hit(mouse,out var port);
                    string hh=hit==null?HitEdge(mouse)?.id:null;
                    if(hh!=hoverEdge||hoverPort!=port?.id||pending!=null||freeSource!=null){
                        hoverEdge=hh;hoverPort=port?.id;stage.MarkDirtyRepaint();
                        board.tooltip=port!=null?port.name+"  "+port.data:hit!=null?doc.Of(hit).name:"";
                    }
                    break;
            }
        }
        void Up(MouseUpEvent e){
            if(mode=="")return;
            var op=mode;mode="";mouse=e.localMousePosition;
            if(board.HasMouseCapture())board.ReleaseMouse();
            if(op=="drag"||op=="size"){
                if((mouse-down).sqrMagnitude>.1f||JsonUtility.ToJson(doc)!=dragBefore)Commit(dragBefore,op=="size"?"已调整尺寸":"已移动节点");
            }else if(op=="box"){
                var box=BoxRect(ToGraph(mouse),ToGraph(down));
                selectionBox.style.display=DisplayStyle.None;
                foreach(var p in C.places.Where(q=>IsIncluded(q)&&!C.Hidden(q)&&R(q).Overlaps(box)))selected.Add(p.id);
                picked=selected.FirstOrDefault();Refresh();
            }else if(op=="wire"){
                var p=Hit(mouse,out var port);if(port!=null&&!port.output)Connect(p,port);
            }else if(op=="pan"&&Pan!=panStart)ViewTouch();
            e.StopPropagation();
        }
        void CancelDrag(){
            if(mode=="drag"||mode=="size")doc=Document.Parse(dragBefore);
            mode="";freeSource=null;pending=null;redirect=null;selectionBox.style.display=DisplayStyle.None;
            if(board.HasMouseCapture())board.ReleaseMouse();Refresh();
        }
        void KeyPress(KeyDownEvent e){
            if(e.target!=board)return;
            if(e.keyCode==KeyCode.Escape){
                if(grant.follow||rememberView)TakeControl(true);
                else if(mode==""&&(routeStart!=""||trail!=null||previewLayout!=null))LeaveRoute();
                else CancelDrag();return;
            }
            if(mode!="")return;
            bool control=e.ctrlKey||e.commandKey;
            if(control){
                switch(e.keyCode){
                    case KeyCode.F:StartSearch();break;
                    case KeyCode.S:Save(true);break;
                    case KeyCode.A:selected.Clear();selected.UnionWith(C.places.Select(a=>a.id));Refresh();break;
                    case KeyCode.C:Copy();break;
                    case KeyCode.V:Paste(ToGraph(mouse));break;
                    case KeyCode.D:if(P!=null){Copy();Paste(R(P).position+new Vector2(32,32));}break;
                    case KeyCode.G:Group();break;
                    case KeyCode.Z:Step(e.shiftKey);break;
                    case KeyCode.Y:Step(true);break;
                    default:return;
                }
            }else if(e.keyCode==KeyCode.Delete||e.keyCode==KeyCode.Backspace)DeleteSelection();
            else if(e.keyCode==KeyCode.F)Fit();else return;
            e.StopPropagation();e.PreventDefault();
        }
    }
}

