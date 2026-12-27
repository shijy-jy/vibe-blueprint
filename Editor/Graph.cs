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
        bool grid=true;
        string hoverPort,hoverEdge,mode="";
        Port pending;
        Place outlet,freeSource,dragTarget;
        Vector2 mouse,down,panStart,initialSize;
        string dragBefore;
        readonly Dictionary<Place,Vector2> starts=new Dictionary<Place,Vector2>();
        readonly Dictionary<Place,VisualElement> cards=new Dictionary<Place,VisualElement>();
        VisualElement selectionBox;
        static readonly Color Mint=new Color(.39f,.87f,.76f);
        static readonly Color Blue=new Color(.53f,.7f,.94f);
        static readonly Color Gold=new Color(1,.76f,.41f);
        static readonly Color Violet=new Color(.75f,.63f,1);
        Vector2 Pan=>rememberView?focusPan:new Vector2(ViewX,ViewY);
        float Z=>rememberView?1:ViewZoom>0?ViewZoom:1;
        Vector2 ScreenPos(Vector2 v)=>Pan+v*Z;
        Vector2 ToGraph(Vector2 v)=>(v-Pan)/Z;
        Vector2 Mid()=>ToGraph(board.contentRect.center);
        void SetupBoard(VisualElement center){
            board=Box("board");board.focusable=true;center.Add(board);
            stage=Box("stage");stage.pickingMode=PickingMode.Ignore;board.Add(stage);
            stage.generateVisualContent+=Paint;
            selectionBox=Box("lasso");board.Add(selectionBox);selectionBox.style.display=DisplayStyle.None;selectionBox.pickingMode=PickingMode.Ignore;
            crumb=L("","crumb");crumb.pickingMode=PickingMode.Ignore;board.Add(crumb);
            mini=Box("mini");board.Add(mini);
            mini.Add(B("−",()=>Zoom(.83f,board.contentRect.center),"flat"));
            scaleRead=L("","scaleRead");mini.Add(scaleRead);
            mini.Add(B("+",()=>Zoom(1.2f,board.contentRect.center),"flat"));
            mini.Add(B("1:1",()=>Zoom(1/Z,board.contentRect.center),"flat"));
            mini.Add(B("居中",Fit,"flat"));
            notice=L("","notice");notice.pickingMode=PickingMode.Ignore;board.Add(notice);
            board.RegisterCallback<MouseDownEvent>(Down);
            board.RegisterCallback<MouseMoveEvent>(Move);
            board.RegisterCallback<MouseUpEvent>(Up);
            board.RegisterCallback<MouseLeaveEvent>(e=>{hoverPort=hoverEdge=null;stage.MarkDirtyRepaint();});
            board.RegisterCallback<MouseCaptureOutEvent>(e=>{if(mode!="")CancelDrag();});
            board.RegisterCallback<WheelEvent>(e=>{if(mode!="")return;Zoom(Mathf.Pow(1.065f,-e.delta.y),e.localMousePosition);e.StopPropagation();});
            board.RegisterCallback<KeyDownEvent>(KeyPress);
            board.RegisterCallback<GeometryChangedEvent>(e=>{
                if(e.newRect.width<10)return;
                if(!rememberView&&(ViewZoom<=0||ViewFit))Reframe();else DrawGraph();
            });
        }
        void Fit(){
            TakeControl();Reframe();
        }
        void Reframe(){
            if(board==null||!(board.contentRect.width>10&&board.contentRect.height>10))return;
            var old=Pan;var oldZoom=ViewZoom;bool wasFit=ViewFit;ViewFit=true;
            var array=C.places.Where(p=>IsIncluded(p)&&!C.Hidden(p)).Select(R).ToArray();
            if(array.Length==0){ViewZoom=1;ViewX=ViewY=0;}
            else{
                float x=array.Min(a=>a.x),y=array.Min(a=>a.y);
                float w=array.Max(a=>a.xMax)-x,h=array.Max(a=>a.yMax)-y;
                var size=board.contentRect.size;
                ViewZoom=Mathf.Clamp(Mathf.Min((size.x-64)/w,(size.y-116)/h),.05f,1.25f);
                ViewX=(size.x-w*Z)*.5f-x*Z;ViewY=(size.y-h*Z)*.5f-y*Z-6;
            }
            if(!wasFit||old!=Pan||oldZoom!=ViewZoom)ViewTouch();
            DrawGraph();
        }
        void Zoom(float mul,Vector2 center){
            TakeControl();
            ViewFit=false;var pt=ToGraph(center);ViewZoom=Mathf.Clamp(Z*mul,.05f,3f);
            ViewX=center.x-pt.x*Z;ViewY=center.y-pt.y*Z;
            ViewTouch();DrawGraph();
        }
        void Locate(Place p){
            TakeControl();
            EndText();for(var a=C.At(p.parent);a!=null;a=C.At(a.parent))a.folded=false;
            mapDirty=true;SelectOnly(p);if(!(board.contentRect.width>1&&board.contentRect.height>1)){Refresh();return;}
            ViewFit=false;ViewZoom=1;var v=board.contentRect.center-R(p).center;
            ViewX=v.x;ViewY=v.y;ViewTouch();Refresh();board.Focus();
        }
        readonly Dictionary<string,Texture2D> lessonTextures=new Dictionary<string,Texture2D>();
        Texture2D LessonArt(Node n){
            if(!showImages||!doc.HasSampleArt(n))return null;
            if(!lessonTextures.TryGetValue(n.art,out var tex)||!tex)
                lessonTextures[n.art]=tex=AssetDatabase.LoadAssetAtPath<Texture2D>(PathRoot+"Art/"+n.art+".png");
            return tex;
        }
        static int Rows(Node n)=>Math.Max(n.ports.Count(a=>a.output),n.ports.Count(a=>!a.output));
        static float PreviewHeight(Content b){
            if(b.type=="表格")return Mathf.Min(8,b.text.Split('\n').Length)*22+8;
            if(b.type=="图片")return 94;return b.type=="代码"?72:48;
        }
        Rect R(Place p){
            Node n=doc.Of(p);
            float h=56;
            if(!p.folded&&n.kind!="分组"){
                h+=Rows(n)*22+8;
                if(HasMeta(p,n))h+=26;
                if(LessonArt(n))h+=78;
                if(showHints&&!string.IsNullOrEmpty(n.summary))h+=52;
                h+=Blocks(p,n).Sum(PreviewHeight);
            }
            var pos=Pos(p);return new Rect(pos.x,pos.y,p.w,p.folded?56:Mathf.Max(h,p.h));
        }
        Vector2 Jack(Place p,Port port,bool right){
            var r=R(p);
            float y=port==null||p.folded?r.center.y:r.y+67+doc.Of(p).ports.Where(k=>k.output==right).ToList().IndexOf(port)*22;
            return ScreenPos(new Vector2(right?r.xMax:r.x,y));
        }
        void Ends(Wire w,out Vector2 a,out Vector2 b){
            var v=C.At(w.source);var u=C.At(w.target);
            a=Jack(v,doc.Of(v).ports.Find(p=>p.id==w.from),true);
            b=Jack(u,doc.Of(u).ports.Find(p=>p.id==w.to),false);
        }
        static Vector2 Bend(Vector2 a,Vector2 b)=>new Vector2(Mathf.Max(42,Mathf.Abs(a.x-b.x)*.48f),0);
        Vector2[] Detour(Wire w,Vector2 a,Vector2 b){
            if(b.x>a.x+2)return null;
            var ra=R(C.At(w.source));var rb=R(C.At(w.target));
            bool below=ra.yMax+20<rb.y,above=rb.yMax+20<ra.y;
            float offset=below?(ra.yMax+rb.y)*.5f:above?(rb.yMax+ra.y)*.5f:Mathf.Min(ra.y,rb.y)-32;
            if(below&&w.type=="读")offset=ra.yMax+(rb.y-ra.yMax)*.43f;
            if(above&&w.type=="跨帧")offset=rb.yMax+(ra.y-rb.yMax)*.90f;
            float y=Pan.y+offset*Z;
            float gap=Mathf.Clamp(28*Z,14,32)+(w.type=="跨帧"?6:w.type=="读"?-5:0);
            return new[]{a,new Vector2(a.x+gap,a.y),new Vector2(a.x+gap,y),new Vector2(b.x-gap,y),new Vector2(b.x-gap,b.y),b};
        }
        static void Route(Painter2D p,Vector2[] points,Color color,float width){
            p.strokeColor=color;p.lineWidth=width;p.BeginPath();p.MoveTo(points[0]);
            for(int i=1;i<points.Length-1;i++){
                var q=points[i];var before=points[i-1]-q;var after=points[i+1]-q;
                float radius=Mathf.Min(10f,before.magnitude*.45f,after.magnitude*.45f);
                p.LineTo(q+before.normalized*radius);
                p.BezierCurveTo(q,q,q+after.normalized*radius);
            }
            var end=points[points.Length-1];p.LineTo(end);p.Stroke();
            p.fillColor=color;p.BeginPath();p.MoveTo(end);p.LineTo(end+new Vector2(-10,-4));p.LineTo(end+new Vector2(-10,4));p.ClosePath();p.Fill();
        }
        static void Curve(Painter2D brush,Vector2 a,Vector2 b,Color color,float width){
            var t=Bend(a,b);
            brush.strokeColor=color;brush.lineWidth=width;brush.BeginPath();brush.MoveTo(a);
            brush.BezierCurveTo(a+t,b-t,b);brush.Stroke();
            brush.fillColor=color;brush.BeginPath();brush.MoveTo(b);brush.LineTo(b+new Vector2(-10,-4));brush.LineTo(b+new Vector2(-10,4));brush.ClosePath();brush.Fill();
        }
        bool Shown(Wire w)=>(!strong||trail.edges.Contains(w.id))&&!C.Hidden(C.At(w.source))&&!C.Hidden(C.At(w.target));
        void Paint(MeshGenerationContext ctx){
            if(doc==null||stage==null)return;
            var b=ctx.painter2D;
            var size=stage.contentRect.size;
            if(grid){
                float step=26*Z;while(step<16)step*=2;while(step>37)step*=.5f;
                b.lineWidth=1.7f;b.strokeColor=new Color(.23f,.27f,.32f,.64f);b.BeginPath();
                for(float x=Pan.x%step;x<size.x;x+=step){
                    for(float y=Pan.y%step;y<size.y;y+=step){
                        b.MoveTo(new Vector2(x,y));b.LineTo(new Vector2(x+.45f,y));
                    }
                    b.Stroke();b.BeginPath();
                }
            }
            if(Clustered){
                var delta=Pan-paintedOrigin;
                b.strokeColor=new Color(.32f,.52f,.62f,.46f);b.lineWidth=1.3f;b.BeginPath();
                foreach(var pair in bundles){b.MoveTo(pair[0]+delta);b.LineTo(pair[1]+delta);}
                b.Stroke();return;
            }
            foreach(var w in drawnWires){
                Ends(w,out var a,out var z);
                bool hot=w.id==presentId||w.id==hoverEdge||w.id==link||(!string.IsNullOrEmpty(hoverPort)&&(hoverPort==w.from||hoverPort==w.to));
                var color=hot?Gold:(selected.Contains(w.source)||selected.Contains(w.target))?Mint:
                    w.type=="控制"?Gold:w.type=="绑定"?Violet:w.type=="执行"?Color.white:w.type=="自由"?new Color(.52f,.56f,.6f):Blue;
                if(trail!=null&&!hot){if(trail.edges.Contains(w.id))color=Mint;else color.a=.14f;}
                if(!hot&&w.type=="跨帧")color=Violet;
                if(!hot&&w.unresolved)color=Gold;
                var path=Detour(w,a,z);
                if((w.unresolved||!Logic.Dependency(w))&&path==null){DrawDotted(b,a,z,color);continue;}
                if(path==null)Curve(b,a,z,color,hot?3f:1.85f);else Route(b,path,color,hot?3f:1.85f);
            }
            if(pending!=null&&outlet!=null&&C.places.Contains(outlet))Curve(b,Jack(outlet,pending,true),mouse,Mint,2.4f);
            if(freeSource!=null&&C.places.Contains(freeSource))Curve(b,Jack(freeSource,null,true),mouse,Violet,2.4f);
        }
        void DrawGraph(){
            if(stage==null||doc==null)return;
            if(SlideWithinMargin())return;
            bool reuse=mode=="pan"&&C.places.Count>=130&&!mapDirty&&paintedScale==Z;
            paintedOrigin=Pan;paintedScale=Z;
            scaleRead.text=Mathf.RoundToInt(Z*100)+"%";
            if(!reuse){stage.Clear();cards.Clear();tilesOnScreen.Clear();}
            else foreach(var label in overlayLabels)label.RemoveFromHierarchy();
            overlayLabels.Clear();VisibleItems();
            if(reuse&&!Clustered){
                var visibleNow=new HashSet<Place>(drawn);
                foreach(var k in cards.Keys.Where(p=>!visibleNow.Contains(p)).ToArray()){
                    cards[k].RemoveFromHierarchy();cards.Remove(k);
                }
            }
            if(Clustered){ShowClusters();return;}
            notice.text=C.places.Count==0?"右键画布添加第一个节点":pending!=null?"选择左侧输入端口   ·   Esc 取消":freeSource!=null?"点击目标节点建立自由连线":"";
            foreach(var p in drawn.OrderBy(p=>doc.Of(p).kind=="分组"?0:1)){
                if(reuse&&cards.ContainsKey(p))continue;
                var n=doc.Of(p);var r=R(p);
                var card=Box("card");cards[p]=card;if(n.kind=="分组"&&reuse)stage.Insert(0,card);else stage.Add(card);
                card.EnableInClassList("sel",selected.Contains(p.id));card.EnableInClassList("showAI",p.id==presentId);
                card.EnableInClassList("frame",n.kind=="分组");
                card.style.width=r.width;card.style.height=r.height;
                card.style.transformOrigin=new TransformOrigin(0,0);
                card.transform.scale=new Vector3(Z,Z,1);
                var head=Box("cardhead");
                var title=(PromptFor(p)?"？  ":"")+(p.locked?"◆  ":p.folded?"▸  ":n.child!=""?"▾  ":"")+((naming==2&&n.symbol!="")?n.symbol:n.name);
                if(C.lens==1&&naming==0&&n.symbol!=""){title=n.symbol;head.Add(L(title,"nodeTitle"));head.Add(L(n.name,"symbol"));}
                else{head.Add(L(title,"nodeTitle"));head.Add(L((naming==0&&n.symbol!="")?n.symbol:n.kind,"symbol"));}
                Decorate(card,p,n);
                if(Compact){card.EnableInClassList("compact",true);if(!p.folded)card.Add(L(Logic.Change(p)!=""?Logic.Change(p):p.args,"logicLine"));}
                card.Add(head);
                if(!p.folded&&n.kind!="分组"&&!Compact){
                    int rowCount=Rows(n);
                    for(int i=0;i<rowCount;i++){
                        var a=n.ports.Where(o=>!o.output).ElementAtOrDefault(i);
                        var o2=n.ports.Where(o=>o.output).ElementAtOrDefault(i);
                        var row=Box("sockets");
                        row.Add(L(a?.name,"inName"));row.Add(L(o2?.name,"outName"));card.Add(row);
                    }
                    foreach(var k in n.ports){
                        var port=Box("port");port.EnableInClassList("output",k.output);port.EnableInClassList("chosen",pending==k);
                        port.style.top=60+22*n.ports.Where(u=>u.output==k.output).ToList().IndexOf(k);
                        card.Add(port);
                    }
                    if(HasMeta(p,n)){var data=L(CardMeta(p,n),"logicLine");data.tooltip=data.text;card.Add(data);}
                    var texture=LessonArt(n);
                    if(texture){var img=Box("art");img.style.backgroundImage=texture;card.Add(img);}
                    if(showHints&&n.summary!="")card.Add(L(n.summary,"hint",true));
                    foreach(var c in Blocks(p,n)){
                        var view=Preview(c,true);view.style.height=PreviewHeight(c);view.style.overflow=Overflow.Hidden;card.Add(view);
                    }
                }
                if(!p.folded)card.Add(L("◢","resizeGrip"));
                Ignore(card);
            }
            foreach(var w in drawnWires.Where(w=>!Compact&&(PromptAt(w.id)||w.type!="数据"&&w.type!="自由"||!string.IsNullOrWhiteSpace(w.label)||!string.IsNullOrWhiteSpace(w.note)||!string.IsNullOrEmpty(w.condition)||w.unresolved))){
                Ends(w,out var a,out var b);var path=Detour(w,a,b);var v=path!=null?(path[2]+path[3])*.5f:(a+b)*.5f;
                var caption=L((PromptAt(w.id)?"？ ":"")+(w.note!=""?"● ":"")+Logic.Tag(w),"edgeText");caption.style.left=v.x-29;caption.style.top=v.y-22;
                if(trail!=null&&!trail.edges.Contains(w.id))caption.style.opacity=.22f;
                caption.pickingMode=PickingMode.Ignore;stage.Add(caption);overlayLabels.Add(caption);
            }
            PositionCards();
        }
        static void Ignore(VisualElement v){v.pickingMode=PickingMode.Ignore;foreach(var e in v.Children())Ignore(e);}
        void PositionCards(){
            foreach(var kv in cards){
                var p=kv.Key;var v=ScreenPos(Pos(p));
                kv.Value.transform.position=new Vector3(v.x,v.y,0);
            }
            stage.MarkDirtyRepaint();
        }
    }
}
