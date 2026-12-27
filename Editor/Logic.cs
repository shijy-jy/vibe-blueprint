using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VibeBlueprint
{
    [Serializable] public class Slot { public string id;public float x,y; }
    [Serializable] public class Arrangement {
        public int lens;
        public float x,y,zoom;
        public bool fit;
        public List<Slot> slots=new List<Slot>();
        [NonSerialized] Dictionary<string,Slot> cache;
        public Slot Find(string id){
            if(cache==null||cache.Count!=slots.Count)cache=slots.ToDictionary(r=>r.id);
            cache.TryGetValue(id,out var v);return v;
        }
        public void Set(string id,Vector2 at){
            var v=Find(id);
            if(v==null){v=new Slot{id=id};cache.Add(id,v);slots.Add(v);}
            v.x=at.x;v.y=at.y;
        }
        public void Validate(){
            Item.Require(lens>=0&&lens<=2&&zoom>=0&&zoom<=5&&Math.Abs(x)<1e9&&Math.Abs(y)<1e9,"视图无效");
            var seen=new HashSet<string>();
            foreach(var v in slots)Item.Require(v!=null&&!string.IsNullOrEmpty(v.id)&&seen.Add(v.id)&&Math.Abs(v.x)<1e8&&Math.Abs(v.y)<1e8,"摆放坐标无效");
        }
    }

    public sealed class Trail {
        public string start,goal,direction,reason="";
        public readonly HashSet<string> nodes=new HashSet<string>(),edges=new HashSet<string>();
        public readonly List<string> order=new List<string>();
        public readonly List<string> notes=new List<string>();
        public bool reached;
        public int repeats,frames,unknown,skipped,scanned;
        public string Summary=>reason+"  ·  "+nodes.Count+" 节点 / "+edges.Count+" 条边"+
            (frames>0?"  ·  跨帧 "+frames:"")+(repeats>0?"  ·  已访问 "+repeats:"")+(unknown>0?"  ·  未确认 "+unknown:"");
    }
    public static class Logic {
        public static string[] Views={"功能","代码","执行"};
        public static string[] Roles={"","定义","调用","读","写","更新","判断","循环入口","迭代","退出","跳转","跨帧","资源","条件编译","调度"};
        public static string[] Stages={"","CPU","GPU","Compute","Vertex","Fragment"};
        public static bool Dependency(Wire w)=>w.type!="自由"&&w.type!="知识"&&w.type!="引用";
        public static string Tag(Wire w){
            var t=w.type=="数据"||w.type=="自由"?"":w.type;
            return (w.unresolved?"待确认 ":"")+string.Join(" · ",new[]{t,w.condition,w.label}.Where(s=>!string.IsNullOrEmpty(s)));
        }
        public static string Change(Place p)=>string.IsNullOrEmpty(p.before)&&string.IsNullOrEmpty(p.after)?"":(string.IsNullOrEmpty(p.before)?"?":p.before)+" → "+(string.IsNullOrEmpty(p.after)?"?":p.after);
        public static string Caption(Document d,Place p){
            var n=d.Of(p);return n.name+(string.IsNullOrEmpty(p.args)?"":" · "+p.args);
        }
        public static string Info(Node n,Place p,int lens){
            var parts=lens==1?new[]{n.file,n.signature,n.macro,p.args}:lens==2?new[]{p.step,n.stage,n.passName,n.threads,p.role,p.condition,Change(p)}:new[]{p.role,p.args,p.condition};
            return string.Join(" · ",parts.Where(x=>!string.IsNullOrWhiteSpace(x)));
        }

        // Traversal identity is always a placement, never a display name or shared definition.
        public static Trail Trace(Sheet c,string start,string direction,string goal="",int maxDepth=64,int budget=5000,Func<string,bool> permit=null){
            var t=new Trail{start=start,goal=goal,direction=direction};
            bool back=direction=="up",pair=direction=="between";
            if(c.At(start)==null||(pair&&c.At(goal)==null)){t.reason="请先选择同一画布上的对象";return t;}
            var map=new Dictionary<string,List<Wire>>();
            foreach(var e in c.wires){
                if(permit!=null&&(!permit(e.id)||!permit(e.source)||!permit(e.target)))continue;
                var id=back?e.target:e.source;
                if(!map.TryGetValue(id,out var items))map.Add(id,items=new List<Wire>());
                items.Add(e);
            }
            var parent=new Dictionary<string,Wire>();var depth=new Dictionary<string,int>{{start,0}};
            var queue=new Queue<string>();queue.Enqueue(start);t.nodes.Add(start);
            bool cut=false,limit=false;
            while(queue.Count>0&&!limit){
                var p=queue.Dequeue();
                if(pair&&p==goal)break;
                if(!map.TryGetValue(p,out var next))continue;
                if(depth[p]>=maxDepth){cut=true;continue;}
                foreach(var edge in next){
                    if(++t.scanned>budget){limit=true;break;}
                    if(!Dependency(edge)){t.skipped++;continue;}
                    if(edge.unresolved){t.unknown++;if(t.notes.Count<16)t.notes.Add("中断于待确认关系 · "+Tag(edge));continue;}
                    var q=back?edge.source:edge.target;
                    if(!pair&&t.edges.Add(edge.id))t.order.Add(edge.id);
                    if(!t.nodes.Add(q)){t.repeats++;continue;}
                    parent.Add(q,edge);depth.Add(q,depth[p]+1);queue.Enqueue(q);
                    if(pair&&q==goal){queue.Clear();break;}
                }
            }
            t.reached=!pair||t.nodes.Contains(goal);
            if(pair){
                t.nodes.Clear();t.nodes.Add(start);t.nodes.Add(goal);
                if(t.reached){
                    for(string p=goal;p!=start;){var e=parent[p];t.edges.Add(e.id);t.order.Add(e.id);p=e.source;t.nodes.Add(p);}
                    t.order.Reverse();
                }
            }
            foreach(var e in c.wires.Where(w=>t.edges.Contains(w.id))){
                if(e.type=="跨帧")t.frames++;
                if(t.notes.Count<20&&(!string.IsNullOrEmpty(e.condition)||e.type=="跨帧"||e.type=="迭代"||e.type=="跳转"))t.notes.Add(Tag(e));
            }
            t.reason=limit?"达到访问上限，结果不完整":cut&&!pair?"达到深度上限":!t.reached?(cut?"超出深度，未确定":"未找到已连通路径"):pair?"最短结构路径":back?"上游依赖":"下游影响";
            return t;
        }

        public static Dictionary<string,Vector2> Arrange(Document d,Sheet c,int lens,Func<Place,Rect> bounds,HashSet<string> subset=null){
            var order=c.places.Where(p=>subset==null||subset.Contains(p.id)).ToList();
            var level=new Dictionary<string,int>();var indegree=order.ToDictionary(p=>p.id,_=>0);
            var to=new Dictionary<string,List<string>>();
            if(lens==1){
                var files=order.Select(p=>d.Of(p).file??"").Distinct().OrderBy(k=>k==""?1:0).ThenBy(k=>k).ToArray();
                var columns=files.Select((s,i)=>new{s,i}).ToDictionary(v=>v.s,v=>v.i);
                foreach(var p in order)level[p.id]=columns[d.Of(p).file??""];
                order=order.OrderBy(p=>d.Of(p).symbol).ThenBy(p=>p.node).ThenBy(p=>p.step).ToList();
            }else{
                foreach(var e in c.wires){
                    if(!Dependency(e)||e.unresolved||e.type=="跨帧"||e.type=="迭代"||!indegree.ContainsKey(e.source)||!indegree.ContainsKey(e.target))continue;
                    indegree[e.target]++;
                    if(!to.TryGetValue(e.source,out var list))to[e.source]=list=new List<string>();
                    list.Add(e.target);
                }
                foreach(var p in order)level[p.id]=0;
                var queue=new Queue<string>(order.Where(p=>indegree[p.id]==0).Select(p=>p.id));
                var seen=new HashSet<string>();
                foreach(var root in order){
                    if(queue.Count==0&&!seen.Contains(root.id))queue.Enqueue(root.id);
                    while(queue.Count>0){
                        string a=queue.Dequeue();if(!seen.Add(a)||!to.TryGetValue(a,out var next))continue;
                        foreach(string b in next){
                            if(seen.Contains(b))continue;
                            level[b]=Math.Max(level[b],level[a]+1);
                            if(--indegree[b]==0)queue.Enqueue(b);
                        }
                    }
                }
                order=order.OrderBy(p=>p.step).ThenBy(p=>p.y).ToList();
            }
            var result=new Dictionary<string,Vector2>();var obstacles=new List<Rect>();
            foreach(var p in order)if(p.locked||!string.IsNullOrEmpty(p.parent)||d.Of(p).kind=="分组"){
                var r=bounds(p);obstacles.Add(r);result[p.id]=r.position;
            }
            obstacles.Sort((a,b)=>a.y.CompareTo(b.y));
            float x=0;
            foreach(var column in order.GroupBy(p=>level[p.id]).OrderBy(g=>g.Key)){
                float y=0,w=210;
                foreach(var p in column){
                    if(result.ContainsKey(p.id))continue;
                    var r=bounds(p);r.position=new Vector2(x,y);
                    foreach(var item in obstacles)if(r.Overlaps(item))r.y=item.yMax+44;
                    result[p.id]=r.position;y=r.yMax+56;w=Math.Max(w,r.width);
                }
                x+=w+98;
            }
            return result;
        }
        public static Sheet SaveTrail(Document d,Sheet from,Trail trail,Func<Place,Vector2> position){
            Item.Require(trail!=null&&trail.reached&&trail.nodes.Count>0,"没有可保存的路径");
            var c=d.Page("追踪 · "+d.Of(from.At(trail.start)).name);
            var remap=new Dictionary<string,string>();
            foreach(var p in from.places.Where(a=>trail.nodes.Contains(a.id))){
                var copy=Item.Clone(p);copy.id=Item.Key();copy.origin=p.id;
                var pos=position(p);copy.x=pos.x;copy.y=pos.y;
                c.places.Add(copy);remap[p.id]=copy.id;
            }
            foreach(var p in c.places)p.parent=remap.TryGetValue(p.parent??"",out var parent)?parent:"";
            foreach(var w in from.wires.Where(v=>trail.edges.Contains(v.id))){
                var copy=Item.Clone(w);copy.id=Item.Key();copy.source=remap[w.source];copy.target=remap[w.target];c.wires.Add(copy);
            }
            return c;
        }
    }
}
