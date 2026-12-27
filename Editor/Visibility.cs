using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace VibeBlueprint
{
    // World-space bounds index. Long edges which cross many tiles are tested separately.
    public sealed class Tiles {
        const int Unit=780;
        sealed class Tile{public List<int> p=new List<int>(),w=new List<int>();}
        readonly Dictionary<long,Tile> grid=new Dictionary<long,Tile>();
        readonly List<int> longWires=new List<int>(),big=new List<int>();
        readonly Rect[] nodes,edges;readonly Sheet page;
        public readonly List<Place> visible=new List<Place>();
        public readonly List<Wire> links=new List<Wire>();
        readonly HashSet<int> v=new HashSet<int>(),l=new HashSet<int>();
        static int Cell(float p)=>Mathf.FloorToInt(p/Unit);
        static long Key(int x,int y)=>((long)x<<32)|(uint)y;
        static long Count(Rect r)=>(1L+Cell(r.xMax)-Cell(r.xMin))*(1L+Cell(r.yMax)-Cell(r.yMin));
        public Tiles(Sheet sheet,Func<Place,Rect> box,Func<Place,bool> include,Func<Wire,bool> allowed){
            page=sheet;nodes=new Rect[sheet.places.Count];edges=new Rect[sheet.wires.Count];
            var ix=new Dictionary<string,Rect>();
            for(int i=0;i<nodes.Length;i++){
                var p=page.places[i];if(!include(p)||page.Hidden(p))continue;
                var r=box(p);ix.Add(p.id,r);nodes[i]=r;Add(i,r,false);
            }
            for(int i=0;i<edges.Length;i++){
                var w=page.wires[i];
                if(!allowed(w)||!ix.TryGetValue(w.source,out var a)||!ix.TryGetValue(w.target,out var b))continue;
                var r=Rect.MinMaxRect(Math.Min(a.x,b.x)-76,Math.Min(a.y,b.y)-70,Math.Max(a.xMax,b.xMax)+76,Math.Max(a.yMax,b.yMax)+28);
                edges[i]=r;Add(i,r,true);
            }
        }
        void Add(int i,Rect r,bool wire){
            if(Count(r)>100){(wire?longWires:big).Add(i);return;}
            for(int x=Cell(r.x);x<=Cell(r.xMax);x++)for(int y=Cell(r.y);y<=Cell(r.yMax);y++){
                var k=Key(x,y);if(!grid.TryGetValue(k,out var tile))grid.Add(k,tile=new Tile());
                (wire?tile.w:tile.p).Add(i);
            }
        }
        public void Query(Rect area){
            v.Clear();l.Clear();visible.Clear();links.Clear();
            if(Count(area)>grid.Count*2L+64){
                for(int i=0;i<nodes.Length;i++)if(nodes[i].width>0&&area.Overlaps(nodes[i]))v.Add(i);
                for(int i=0;i<edges.Length;i++)if(edges[i].width>0&&area.Overlaps(edges[i]))l.Add(i);
            }else{
                for(int x=Cell(area.x);x<=Cell(area.xMax);x++)for(int y=Cell(area.y);y<=Cell(area.yMax);y++){
                    if(!grid.TryGetValue(Key(x,y),out var tile))continue;
                    foreach(int i in tile.p)if(area.Overlaps(nodes[i]))v.Add(i);
                    foreach(int i in tile.w)if(area.Overlaps(edges[i]))l.Add(i);
                }
                foreach(int i in big)if(area.Overlaps(nodes[i]))v.Add(i);
                foreach(int i in longWires)if(area.Overlaps(edges[i]))l.Add(i);
            }
            foreach(int i in v.OrderBy(x=>x))visible.Add(page.places[i]);
            foreach(int i in l.OrderBy(x=>x))links.Add(page.wires[i]);
        }
    }
    public partial class VibeWindow{
        [NonSerialized] Tiles tiles;
        [NonSerialized] bool mapDirty=true,wasDetail;
        [NonSerialized] bool wasArt,wasHints;
        [NonSerialized] readonly List<Place> drawn=new List<Place>();
        [NonSerialized] readonly List<Wire> drawnWires=new List<Wire>();
        [NonSerialized] readonly Dictionary<Vector2Int,List<Place>> clusters=new Dictionary<Vector2Int,List<Place>>();
        [NonSerialized] readonly List<Vector2[]> bundles=new List<Vector2[]>();
        [NonSerialized] readonly Dictionary<Vector2Int,VisualElement> tilesOnScreen=new Dictionary<Vector2Int,VisualElement>();
        void PositionTiles(){
            foreach(var kv in tilesOnScreen){
                var v=ClusterCenter(kv.Key);
                kv.Value.transform.position=new Vector3(v.x-62,v.y-24,0);
            }
        }
        bool Clustered=>C.places.Count>=200&&Z<.245f&&density!=2;
        Vector2 paintedOrigin;
        float paintedScale;
        [NonSerialized] readonly List<VisualElement> overlayLabels=new List<VisualElement>();
        // Keep the overscan window until the pointer leaves it, including edge labels and cluster glyphs.
        bool SlideWithinMargin(){
            if(mode!="pan"||C.places.Count<130||mapDirty||paintedScale!=Z)return false;
            Vector2 delta=Pan-paintedOrigin;
            if(Mathf.Abs(delta.x)>48||Mathf.Abs(delta.y)>48)return false;
            foreach(var label in overlayLabels)label.transform.position=new Vector3(delta.x,delta.y,0);
            PositionTiles();PositionCards();return true;
        }
        void InvalidateMap(){mapDirty=true;}
        void VisibleItems(){
            drawn.Clear();drawnWires.Clear();clusters.Clear();bundles.Clear();
            bool sized=board.contentRect.width>2&&board.contentRect.height>2;
            if(C.places.Count<130){
                drawn.AddRange(C.places.Where(p=>IsIncluded(p)&&!C.Hidden(p)));drawnWires.AddRange(C.wires.Where(Shown));
            }else{
                if(mapDirty||tiles==null||wasDetail!=AutoDetail||wasArt!=showImages||wasHints!=showHints){
                    tiles=new Tiles(C,R,IsIncluded,w=>!strong||trail.edges.Contains(w.id));
                    mapDirty=false;wasDetail=AutoDetail;wasArt=showImages;wasHints=showHints;
                }
                var extra=(Clustered?148:64)/Z;var corner=ToGraph(Vector2.zero)-new Vector2(extra,extra);
                var size=sized?board.contentRect.size:new Vector2(1100,680);
                tiles.Query(new Rect(corner,size/Z+new Vector2(2*extra,2*extra)));
                drawn.AddRange(tiles.visible);drawnWires.AddRange(tiles.links);
            }
            if(!Clustered)return;
            foreach(var p in drawn){
                var cell=Cluster(p);
                if(!clusters.TryGetValue(cell,out var list))clusters.Add(cell,list=new List<Place>());
                list.Add(p);
            }
            var seen=new HashSet<(Vector2Int,Vector2Int)>();
            foreach(var e in drawnWires){
                var a=Cluster(C.At(e.source));var b=Cluster(C.At(e.target));
                if(a==b||!seen.Add((a,b)))continue;
                bundles.Add(new[]{ClusterCenter(a),ClusterCenter(b)});
            }
        }
        Vector2Int Cluster(Place p){
            Vector2 v=Pos(p)*Z;return new Vector2Int(Mathf.FloorToInt(v.x/140f),Mathf.FloorToInt(v.y/72f));
        }
        Vector2 ClusterCenter(Vector2Int k)=>Pan+new Vector2((k.x+.5f)*140,(k.y+.5f)*72);
        void ShowClusters(){
            foreach(var key in tilesOnScreen.Keys.Where(k=>!clusters.ContainsKey(k)).ToArray()){
                tilesOnScreen[key].RemoveFromHierarchy();tilesOnScreen.Remove(key);
            }
            foreach(var entry in clusters){
                var list=entry.Value;
                var sample=list.Find(p=>selected.Contains(p.id))??list[0];
                if(!tilesOnScreen.TryGetValue(entry.Key,out var tile)){
                    tile=Box("cluster");tile.style.left=0;tile.style.top=0;
                    tile.Add(L("","tileHeading"));tile.Add(L("","tileSub"));
                    Ignore(tile);stage.Add(tile);tilesOnScreen.Add(entry.Key,tile);
                }
                tile.EnableInClassList("emphasis",selected.Contains(sample.id)||trail!=null&&list.Any(p=>trail.nodes.Contains(p.id)));
                ((Label)tile[0]).text=doc.Of(sample).name;
                ((Label)tile[1]).text=list.Count+" 个节点 · 点击深入";
            }
            PositionTiles();stage.MarkDirtyRepaint();
        }
        bool PickCluster(Vector2 point){
            foreach(var entry in clusters){
                Vector2 d=ClusterCenter(entry.Key)-point;
                if(Mathf.Abs(d.x)<62&&Mathf.Abs(d.y)<24){Locate(entry.Value[0]);return true;}
            }
            return false;
        }
        void DrawDotted(Painter2D pen,Vector2 a,Vector2 b,Color ink){
            pen.strokeColor=ink;pen.lineWidth=1.6f;pen.BeginPath();var delta=Bend(a,b);
            int count=Mathf.Clamp((int)(Vector2.Distance(a,b)/8),4,120);
            for(int i=0;i<=count;i++){
                float t=i/(float)count,u=1-t;
                var v=u*u*u*a+3*u*u*t*(a+delta)+3*u*t*t*(b-delta)+t*t*t*b;
                if(i%2==0)pen.MoveTo(v);else pen.LineTo(v);
            }
            pen.Stroke();
        }
    }
}
