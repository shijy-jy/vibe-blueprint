using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine.UIElements;
using UnityEngine;

namespace VibeBlueprint
{
    public partial class VibeWindow
    {
        void TryFile(Action a){try{a();}catch(Exception ex){Say("未完成："+ex.Message,true);}}
        static string Short(string name){return (name??"").Replace("/","／").Replace("\n"," ").Trim();}
        void FileMenu(GenericMenu m){
            RescueMenu(m);
            Opt(m,"共享结构与受管写回…",Managed.ManagedDesk.Open);
            Opt(m,"工程源码索引…",Source.SourceDesk.Open);
            Opt(m,"只读同步中心…",()=>Source.SourceDesk.OpenSync());
            Opt(m,"定位所选源码",N!=null&&N.anchors.Count>0?(Action)(()=>Source.SourceDesk.FromNode(N)):null);
            m.AddSeparator("");
            Opt(m,"新建独立蓝图",()=>{var d=new Document{title="未命名蓝图"};d.Page("整体逻辑");Switch(d);});
            Opt(m,"打开时序云示例 · V0.3",()=>Switch(LogicExample.Create()));
            Opt(m,"打开新的体积云示例",()=>Switch(Examples.Clouds()));
            foreach(var id in shelf.All()){
                string name;
                try{name=Short(shelf.Open(id,out _).title);}catch{name="读取失败";}
                Opt(m,"打开/"+name+"   "+id.Substring(0,6),()=>TryFile(()=>Switch(shelf.Open(id,out var msg),msg)),id==doc.id);
            }
            Opt(m,"编辑蓝图与画布名称",()=>{aiView=false;SelectOnly(null);hideRight=false;Responsive();Refresh();});
            Opt(m,"另存为新蓝图",()=>{EndText();var d=Item.Clone(doc);d.revision=0;d.id=Item.Key();d.title+=" · 副本";Switch(d);});
            m.AddSeparator("");
            TransferMenu(m);
            Opt(m,"打开本地数据目录",()=>EditorUtility.RevealInFinder(shelf.FileFor(doc.id)));
            var files=shelf.Versions(doc.id).ToList();
            if(File.Exists(shelf.FileFor(doc.id)+".prev"))files.Insert(0,shelf.FileFor(doc.id)+".prev");
            foreach(var f in files){
                var label=f.EndsWith(".prev")?"上一次保存":File.GetLastWriteTime(f).ToString("MM-dd HH:mm:ss")+"  #"+Path.GetFileNameWithoutExtension(f).TrimStart('0');
                Opt(m,"从历史恢复为副本/"+label,()=>TryFile(()=>{
                    var d=Document.Parse(File.ReadAllText(f));d.id=Item.Key();d.revision=0;d.title+=" · 恢复";Switch(d);
                }));
            }
            Opt(m,"回收站",Recycle);
            Opt(m,"帮助与快捷键",()=>EditorUtility.DisplayDialog("Vibe Blueprint  ·  1.0",
              "空白处拖动平移，Shift 拖动框选。Ctrl 点击可多选。滚轮缩放，F 适应。双击节点打开子画布或详情。\n\n输出拖到输入，或先点输出再点输入。右键可自由连线。Delete 仅移除摆放。Ctrl+C/V 复制，Ctrl+D 创建副本，Ctrl+G 分组，Ctrl+Z/Y 撤销重做。Ctrl+S 保存快照。\n\n数据保存在当前工程的 VibeBlueprint 目录。示例与代码块是独立笔记，不修改源码。","关闭"));
        }
        void CanvasMenu(GenericMenu m){
            Opt(m,"新建画布",()=>Change("已新建画布",()=>{doc.Page("画布 "+(doc.sheets.Count+1));SelectDefault();}));
            Opt(m,"从已有定义引用…",Reference);
            foreach(var c in doc.sheets)Opt(m,"切换/"+Short(c.name)+"   "+c.id.Substring(0,4),()=>Navigate(c),C==c);
        }
        void Reference(){
            var m=new GenericMenu();
            if(doc.nodes.Count==0)Opt(m,"暂无节点",null);
            int number=0;
            foreach(var n in doc.nodes){
                if(n.child==C.id)continue;
                Opt(m,(doc.nodes.Count>100?((number++)/100+1)+" 组/":"")+Short(n.name)+"    "+n.id.Substring(0,5),()=>Change("已引用，内容与原节点共享",()=>{
                    var p=Mid();SelectOnly(C.Put(n,p.x-100,p.y-68));
                }));
            }
            m.DropDown(new Rect(55,90,210,0));
        }
        void Recycle(){
            var m=new GenericMenu();
            if(doc.trash.Count==0)Opt(m,"回收站为空",null);
            foreach(var a in doc.trash){
                Opt(m,"恢复 "+Short(a.node.name)+"   "+a.node.id.Substring(0,5),()=>{
                    int omitted=0;Change("已恢复，可通过引用菜单重新摆放",()=>{omitted=doc.Restore(a);});
                    if(omitted>0)Say(omitted+" 条连接缺少端点，未自动恢复",true);
                });
            }
            m.DropDown(new Rect(50,80,190,0));
        }
        void AddMenu(GenericMenu m,Vector2 pos){
            foreach(var k in Node.Kinds)Opt(m,k,()=>Add(Node.Create(k),pos));
            foreach(var n in doc.templates)Opt(m,"模板/"+Short(n.name)+"    "+n.id.Substring(0,4),()=>Add(n.Duplicate(),pos));
            m.AddSeparator("");Opt(m,"引用现有节点…",Reference);
        }
        void Add(Node n,Vector2 pos){
            Change("已添加 "+n.kind,()=>{
                float x=pos.x-105,y=pos.y-64;
                while(C.places.Any(a=>Math.Abs(a.x-x)<16&&Math.Abs(a.y-y)<16)){x+=22;y+=22;}
                var p=doc.Add(n,x,y);SelectOnly(p);
                if(n.kind=="分组"){p.w=380;p.h=240;}
            });
        }
        void SelectOnly(Place p){
            selected.Clear();picked=p?.id;link=null;pending=null;freeSource=null;
            if(p!=null)selected.Add(p.id);
        }
        void PickWire(Wire w){SelectOnly(null);link=w?.id;}
        void Enter(Place p){
            var n=doc.Of(p);
            if(n.child!=""){
                var v=doc.sheets.Find(a=>a.id==n.child);
                if(v!=null){returnTo.Push(new[]{C.id,p.id});Navigate(v);return;}
            }
            aiView=false;SelectOnly(p);hideRight=false;Responsive();Refresh();
        }
        void Subcanvas(){
            if(!string.IsNullOrEmpty(N.child)){Enter(P);return;}
            var node=N;Change("已建立内部画布",()=>{node.child=doc.Page(node.name+" · 内部").id;SelectOnly(null);});
        }
        HashSet<string> WithChildren(IEnumerable<string> initial){
            var s=new HashSet<string>(initial);int len;
            do{len=s.Count;foreach(var p in C.places)if(s.Contains(p.parent))s.Add(p.id);}while(len!=s.Count);
            return s;
        }
        void Copy(){
            if(selected.Count==0)return;clipboard=new CopySet(doc,WithChildren(selected));Say("已复制 "+clipboard.places.Count+" 个节点，子画布单独保留");
        }
        void Paste(Vector2 at){
            if(clipboard==null)return;
            Change("已粘贴为独立定义",()=>{
                var ids=clipboard.Paste(doc,at.x,at.y);SelectOnly(null);
                selected.UnionWith(ids);picked=ids.First();
            });
        }
        void DeleteSelection(){
            if(W!=null){Change("已删除连线，可撤销",()=>{C.wires.Remove(W);PickWire(null);});return;}
            if(selected.Count==0)return;
            Change("仅移除本画布摆放，可从引用菜单找回",()=>{C.Remove(selected);SelectOnly(null);});
        }
        void Discard(){
            var n=N;int count=doc.sheets.Sum(c=>c.places.Count(p=>p.node==n.id));
            if(EditorUtility.DisplayDialog("移入回收站？",n.name+" 在所有画布共 "+count+" 处摆放，相关连线会一同移除。不删除工程代码。","移入回收站","取消"))
                Change("已移入回收站",()=>{doc.Discard(n);SelectOnly(null);});
        }
        void Group(){
            if(selected.Count<1){Say("先选择要放进分组的节点");return;}
            var chosen=C.places.Where(p=>selected.Contains(p.id)&&!selected.Contains(p.parent)).ToList();
            var bounds=chosen.Select(R).ToArray();
            Change("分组已建立，移动标题栏可带动子节点",()=>{
                var n=Node.Create("分组","新分组");
                var p=doc.Add(n,bounds.Min(t=>t.x)-24,bounds.Min(t=>t.y)-66);
                p.w=bounds.Max(t=>t.xMax)-p.x+24;p.h=bounds.Max(t=>t.yMax)-p.y+24;
                foreach(var a in chosen)a.parent=p.id;
                SelectOnly(p);
            });
        }
        void MenuAt(Place p,Wire wire,Vector2 local){
            var m=new GenericMenu();var pt=ToGraph(local);
            if(p!=null){
                if(!selected.Contains(p.id))SelectOnly(p);
                picked=p.id;Refresh();
                Opt(m,"从这里追踪到…",()=>BeginRoute(p));
                Opt(m,"从这里自由连线",()=>{pending=null;freeSource=p;Say("点击目标节点建立自由关系，Esc 取消");});
                Opt(m,"打开或创建子画布",Subcanvas);
                Opt(m,"另存为节点模板",()=>Change("已保存为本蓝图模板",()=>doc.templates.Add(N.Duplicate())));
                Opt(m,"复制",Copy);Opt(m,"框入分组",Group);
                if(!string.IsNullOrEmpty(p.parent))Opt(m,"移出分组",()=>Change("已移出分组",()=>p.parent=""));
                Opt(m,p.folded?"展开":"折叠",()=>Change("已切换折叠",()=>p.folded=!p.folded));
                Opt(m,"锁定位置",()=>Change("位置锁已切换",()=>p.locked=!p.locked),p.locked);
                m.AddSeparator("");Opt(m,"从画布移除",DeleteSelection);Opt(m,"将共享定义移入回收站…",Discard);
            }else if(wire!=null){
                PickWire(wire);Refresh();Opt(m,"定位连线详情",()=>{Panel(-1);});
                Opt(m,"删除连线",DeleteSelection);
            }else{
                AddMenu(m,pt);if(clipboard!=null)Opt(m,"粘贴",()=>Paste(pt));
                Opt(m,"适应画布",Fit);
            }
            m.DropDown(new Rect(board.LocalToWorld(local),Vector2.zero));
        }
    }
}
