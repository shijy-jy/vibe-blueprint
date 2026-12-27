using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using UnityEngine;

namespace VibeBlueprint
{
    [Serializable] public class Item
    {
        public string id = Key();
        public static string Key() { return Guid.NewGuid().ToString("N"); }
        public static T Clone<T>(T v) { return JsonUtility.FromJson<T>(JsonUtility.ToJson(v)); }
        public static void Require(bool ok,string message)
        { if(!ok) throw new InvalidDataException(message); }
    }
    [Serializable] public class Content : Item
    {
        public string type="文字", title="", text="";
        public bool visible, folded;
        public static readonly string[] Types={"文字","Markdown","公式","代码","表格","图片","链接","问题"};
    }
    [Serializable] public class Port : Item
    {
        public bool output;
        public string name="", data="";
    }
    [Serializable] public class Node : Item
    {
        public Managed.Rules rules=new Managed.Rules();
        public List<Managed.CodeSuggestion> suggestions=new List<Managed.CodeSuggestion>();
        public List<Source.Anchor> anchors=new List<Source.Anchor>();
        public bool lockContent, lockStructure;
        public string file="",stage="",passName="",threads="",macro="",signature="";
        public string name="新节点", symbol="", kind="功能", summary="", art="", child="";
        public List<Port> ports=new List<Port>();
        public List<Content> blocks=new List<Content>();
        public static readonly string[] Kinds={"功能","函数","变量","数学运算","结构体","知识","自由","分组","分支","循环","跳转","资源","Pass","宏","调用"};
        public Port AddPort(bool output,string title,string type="")
        {
            var p=new Port{output=output,name=title,data=type};ports.Add(p);return p;
        }
        public Content Add(string type,string label,string value,bool show=false)
        {
            var c=new Content{type=type,title=label,text=value,visible=show}; blocks.Add(c);return c;
        }
        public Node Duplicate(Dictionary<string,string> map=null)
        {
            var n=Clone(this);
            n.id=Key(); n.child="";n.suggestions.Clear();n.rules.confirmed="";
            foreach(var p in n.ports){var k=p.id;p.id=Key();if(map!=null)map[k]=p.id;}
            var blocks=new Dictionary<string,string>();
            foreach(var b in n.blocks){var prior=b.id;b.id=Key();blocks[prior]=b.id;}
            foreach(var anchor in n.anchors){
                anchor.id=Key();foreach(var exp in anchor.notes){exp.id=Key();if(blocks.TryGetValue(exp.block,out var next))exp.block=next;}
            }
            return n;
        }
        public static Node Create(string kind,string title=null,string symbol="")
        {
            var n=new Node{kind=kind,name=title??"新"+kind,symbol=symbol};
            if(kind!="自由"&&kind!="知识"&&kind!="分组")
            {
                n.AddPort(false,"输入");n.AddPort(true,"输出");
            }
            if(title==null) {
                if(kind=="结构体")n.Add("表格","字段","字段 | 类型 | 偏移\nposition | float3 | 0",true);
                if(kind=="数学运算")n.Add("公式","运算","a + b",true);
                if(kind=="函数")n.Add("代码","函数片段","");
                if(kind=="知识")n.Add("Markdown","笔记","# 学习记录",true);
            }
            return n;
        }
    }
    [Serializable] public class Place : Item
    {
        public string node, parent="", note="";
        public string role="",args="",condition="",before="",after="",step="",origin="";
        public bool expanded;
        public float x, y, w=222,h=0;
        public bool folded, locked;
    }
    [Serializable] public class Wire : Item
    {
        public static readonly string[] Types={"数据","执行","控制","引用","绑定","自由","调用","返回","读","写","资源","分支","迭代","跳转","跨帧","宏","知识"};
        public string source, target, from, to, type="数据", label="", text="", note="",condition="";
        public bool unresolved;
    }
    [Serializable] public class Sheet : Item
    {
        public string name="新画布";
        public float zoom=0, panX, panY;
        public bool fitView;
        public List<Place> places=new List<Place>();
        public List<Wire> wires=new List<Wire>();
        public int lens;
        public List<Arrangement> layouts=new List<Arrangement>();
        [NonSerialized] Dictionary<string,Place> placed;
        public void Reindex(){placed=null;}
        public Place At(string id){
            if(string.IsNullOrEmpty(id))return null;
            if(placed==null||placed.Count!=places.Count)placed=places.ToDictionary(v=>v.id);
            placed.TryGetValue(id,out var p);return p;
        }
        public Place Put(Node n,float x,float y)
        {
            var p=new Place{node=n.id,x=x,y=y};places.Add(p);return p;
        }
        public Wire Connect(Place a,Port o,Place b,Port i,string type,string text="")
        {
            bool free=type=="自由";
            Require(a!=null&&b!=null&&a!=b,"请选择两个不同的节点。");
            Require(free||(o!=null&&i!=null&&o.output&&!i.output),"请从右侧输出连到左侧输入。");
            string f=free?"":o.id,t=free?"":i.id;
            Require(!wires.Any(w=>w.source==a.id&&w.target==b.id&&w.from==f&&w.to==t&&w.type==type),"已有此连接。");
            var edge=new Wire{source=a.id,target=b.id,from=f,to=t,type=type,text=text};
            wires.Add(edge);return edge;
        }
        public void Remove(HashSet<string> ids)
        {
            places.RemoveAll(p=>ids.Contains(p.id));
            wires.RemoveAll(w=>ids.Contains(w.source)||ids.Contains(w.target));
            foreach(var p in places) if(ids.Contains(p.parent))p.parent="";
        }
        public bool Hidden(Place p)
        {
            for(var a=At(p.parent);a!=null;a=At(a.parent))if(a.folded)return true;
            return false;
        }
    }
    [Serializable] public class Document : Item
    {
        public const string Format="vibe-blueprint/1.0";
        public Collaboration ai=new Collaboration();
        public string extensionData="";
        // Only the built-in lesson opts in. Legacy art IDs alone never select a texture.
        public const string CloudLesson="vibe-sample/clouds";
        public string sampleArt="";
        public static bool KnownArt(string key)=>key=="0"||key=="1"||key=="2"||key=="cloud";
        public bool HasSampleArt(Node n)=>sampleArt==CloudLesson&&n!=null&&KnownArt(n.art);
        public string format=Format, title="独立蓝图", current, migration="";
        public int revision;
        public List<Node> nodes=new List<Node>(), templates=new List<Node>();
        public List<Sheet> sheets=new List<Sheet>();
        public List<Trash> trash=new List<Trash>();
        public Sheet Active {get{return sheets.Find(c=>c.id==current)??sheets[0];}}
        [NonSerialized] Dictionary<string,Node> byId;
        public void Reindex(){byId=null;foreach(var s in sheets)s.Reindex();}
        public Node Get(string id){
            if(string.IsNullOrEmpty(id))return null;
            if(byId==null||byId.Count!=nodes.Count)byId=nodes.ToDictionary(v=>v.id);
            byId.TryGetValue(id,out var n);return n;
        }
        public Node Of(Place p){return p==null?null:Get(p.node);}
        public Sheet Page(string name)
        {var v=new Sheet{name=name};sheets.Add(v);current=v.id;return v;}
        public Place Add(Node n,float x,float y)
        {nodes.Add(n);return Active.Put(n,x,y);}
        public void Discard(Node n)
        {
            var t=new Trash{node=n};
            foreach(var c in sheets)
            {
                var a=c.places.Where(p=>p.node==n.id).ToList();
                if(a.Count==0)continue;
                var ids=new HashSet<string>(a.Select(p=>p.id));
                t.views.Add(new Sheet{id=c.id,places=a,wires=c.wires.Where(w=>ids.Contains(w.source)||ids.Contains(w.target)).ToList()});
                foreach(var child in c.places.Where(k=>ids.Contains(k.parent)))t.members.Add(new Membership{child=child.id,parent=child.parent});
                c.Remove(ids);
            }
            nodes.Remove(n);trash.Add(t);
        }
        public int Restore(Trash t)
        {
            nodes.Add(t.node);trash.Remove(t);int lost=0;
            foreach(var a in t.views)
            {
                var c=sheets.Find(v=>v.id==a.id);
                if(c==null){lost+=a.wires.Count;continue;}
                foreach(var p in a.places){if(c.At(p.parent)==null)p.parent="";c.places.Add(p);}
                foreach(var w in a.wires) if(ValidEndpoints(c,w))c.wires.Add(w);else lost++;
            }
            foreach(var c in sheets)foreach(var member in t.members??new List<Membership>()){
                var p=c.At(member.child);if(p!=null&&string.IsNullOrEmpty(p.parent)&&c.At(member.parent)!=null)p.parent=member.parent;
            }
            return lost;
        }
        bool ValidEndpoints(Sheet c,Wire w)
        {
            var a=Of(c.At(w.source));var b=Of(c.At(w.target));
            return a!=null&&b!=null&&(w.type=="自由"||
                (a.ports.Any(o=>o.id==w.from&&o.output)&&b.ports.Any(i=>i.id==w.to&&!i.output)));
        }
        public void Validate()
        {
            Reindex();Require(format==Format&&sheets!=null&&sheets.Count>0,"无法识别的蓝图版本或画布为空。");
            var ids=new HashSet<string>();
            Action<Item> check=v=>Require(v!=null&&!string.IsNullOrWhiteSpace(v.id)&&ids.Add(v.id),"对象标识缺失或重复。");
            check(this); Require(Guid.TryParseExact(id,"N",out _),"蓝图编号无效。");
            foreach(var n in nodes.Concat(templates).Concat(trash.Select(t=>t.node))){
                check(n);
                if(n.rules==null)n.rules=new Managed.Rules();
                if(n.suggestions==null)n.suggestions=new List<Managed.CodeSuggestion>();
                if(n.anchors==null)n.anchors=new List<Source.Anchor>();
                foreach(var a in n.anchors){
                    check(a);
                    Require(a.basis!=null&&a.history!=null&&a.notes!=null&&a.basis.line>0&&!string.IsNullOrEmpty(a.basis.path),"无效的源码证据");
                    foreach(var e in a.notes)check(e);
                }
                foreach(var p in n.ports)check(p);foreach(var b in n.blocks)check(b);
                Require(string.IsNullOrEmpty(n.child)||sheets.Any(c=>c.id==n.child),"找不到子画布。");
            }
            foreach(var c in sheets){
                check(c);
                if(c.layouts==null)c.layouts=new List<Arrangement>();
                Require(c.lens>=0&&c.lens<3&&c.layouts.Select(a=>a.lens).Distinct().Count()==c.layouts.Count,"视图编号无效");
                foreach(var a in c.layouts)a.Validate();
                Require(c.zoom>=0&&c.zoom<=5&&Math.Abs(c.panX)<1e9&&Math.Abs(c.panY)<1e9,"画布坐标无效。");
                foreach(var p in c.places){
                    check(p);Require(Get(p.node)!=null&&p.w>=100&&p.w<=4000&&p.h>=0&&p.h<=6000&&Math.Abs(p.x)<1e8&&Math.Abs(p.y)<1e8,"节点缺失或尺寸异常。");
                    var seen=new HashSet<string>{p.id};
                    CheckParents(p,c,seen);
                }
                foreach(var w in c.wires){check(w);Require(ValidEndpoints(c,w),"连线端点不存在，请保留原文件。");}
            }
        }
        void CheckParents(Place p,Sheet c,HashSet<string> seen){
            while(!string.IsNullOrEmpty(p.parent)){
                p=c.At(p.parent);
                Require(p!=null&&seen.Add(p.id)&&Of(p).kind=="分组","分组引用无效或成环。");
            }
        }
        public static Document Parse(string json){
            var d=JsonUtility.FromJson<Document>(json);
            Require(d!=null,"文件为空");
            if(d.format=="vibe-blueprint/0.1"){d.format=Format;d.ai=new Collaboration();}
            if(d.format=="vibe-blueprint/0.2"||d.format=="vibe-blueprint/0.3"||d.format=="vibe-blueprint/0.4"||d.format=="vibe-blueprint/0.5")d.format=Format;
            foreach(var n in d.nodes.Concat(d.templates).Concat(d.trash.Select(t=>t.node)))if(n!=null&&n.anchors==null)n.anchors=new List<Source.Anchor>();
            if(d.ai==null)d.ai=new Collaboration();
            d.Validate();return d;
        }
    }
    [Serializable] public class Membership { public string parent,child; }
    [Serializable] public class Trash {public List<Membership> members=new List<Membership>();public Node node;public List<Sheet> views=new List<Sheet>();}
    public class CopySet {
        public List<Place> places;
        public List<Node> nodes;
        public List<Wire> wires;
        public CopySet(Document d,HashSet<string> sel){
            var c=d.Active;places=c.places.Where(p=>sel.Contains(p.id)).Select(p=>Item.Clone(p)).ToList();
            nodes=d.nodes.Where(n=>places.Any(p=>p.node==n.id)).Select(n=>Item.Clone(n)).ToList();
            wires=c.wires.Where(w=>sel.Contains(w.source)&&sel.Contains(w.target)).Select(w=>Item.Clone(w)).ToList();
        }
        public HashSet<string> Paste(Document d,float x,float y){
            var map=new Dictionary<string,string>();
            foreach(var n in nodes){var q=n.Duplicate(map);d.nodes.Add(q);map[n.id]=q.id;}
            foreach(var p in places)map[p.id]=Item.Key();
            float dx=x-places.Min(p=>p.x),dy=y-places.Min(p=>p.y);
            foreach(var a in places){
                var b=Item.Clone(a);b.id=map[a.id];b.node=map[a.node];b.origin="";b.x+=dx;b.y+=dy;
                b.parent=map.TryGetValue(a.parent??"",out string parent)?parent:"";
                d.Active.places.Add(b);
            }
            foreach(var w in wires){
                var v=Item.Clone(w);v.id=Item.Key();v.source=map[w.source];v.target=map[w.target];
                if(w.type!="自由"){v.from=map[w.from];v.to=map[w.to];}d.Active.wires.Add(v);
            }
            return new HashSet<string>(places.Select(p=>map[p.id]));
        }
    }
}
