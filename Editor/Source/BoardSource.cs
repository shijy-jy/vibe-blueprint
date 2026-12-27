using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VibeBlueprint.Source;

namespace VibeBlueprint {
    public partial class VibeWindow {
        public static VibeWindow Existing=>HasOpenInstances<VibeWindow>()?Resources.FindObjectsOfTypeAll<VibeWindow>().FirstOrDefault(x=>x.readied):null;
        public Document Board=>doc;
        public Node Chosen=>N;
        public int SourceRevision {get;private set;}
        public void ShowBoard(Document next){
            if(!readied)throw new InvalidOperationException("请等待白板初始化");
            Switch(next);
            if(doc!=next)throw new InvalidOperationException("未切换，当前蓝图需要先保存");
            Fit();Focus();
        }
        public void ShowOverview(Place place){
            if(C.At(place.id)!=place)return;
            SelectOnly(place);Refresh();Fit();Focus();
        }
        public void ShowPlacement(string tab,string place){
            aiView=false;hideRight=false;Responsive();Jump(tab,place);Focus();
        }
        public void SetSource(Node target,string title,Action<Node> edit){
            if(target==null||doc.Get(target.id)!=target)throw new InvalidOperationException("选择已变化，请重新选择");
            foreach(var page in doc.sheets)foreach(var p in page.places.Where(x=>x.node==target.id))CollabOps.EnsureUnlocked(doc,page,p,"content",true);
            if(target.lockContent)throw new InvalidOperationException("内容已锁定");
            Change(title,()=>edit(target));
            if(!Save())throw new InvalidOperationException("尚未保存。白板保留当前内容，请先解决保存问题。");
            SourceRevision++;
        }
        public void SourceBlock(Node node,Part part,Anchor replace=null){
            var m=IndexSession.Map;
            SourceAccess.Fresh(m,part);
            if(node.anchors.Any(x=>x!=replace&&!x.detached&&m.Compare(node,x).current==part))throw new InvalidOperationException("已关联同一处源码");
            SetSource(node,"已记录来源 · 不修改源码",n=>{
                if(replace==null)m.Attach(n,part,"手动关联");
                else replace.Confirm(m.Capture(part,n,"人工复核"));
                if(n.file=="")n.file=m.File(part).path;
            });
        }
        void SourceSummary(Node n){
            if(n.anchors==null||n.anchors.Count==0)return;
            var map=IndexSession.Map;
            var line=Row(props);
            line.Add(B("对照源码  ·  "+n.anchors.Count,()=>SourceDesk.OpenSync(n.id),"action","对照基线、蓝图和当前文件"));
            line.Add(B("原文",()=>SourceDesk.FromNode(n),"flat"));
            foreach(var a in n.anchors.Take(3)){
                var check=map?.Compare(n,a);
                var state=IndexSession.Stale?"等待重扫":check?.state??"保存的摘录";
                bool old=a.notes.Any()&&(check?.current==null||a.notes.Any(note=>note.evidence!=map.Evidence(check,n)));
                props.Add(L(state+"   "+a.basis.name+" · L"+(check?.current?.line??a.basis.line)+(old?" · 解释待复核":""),"subtle",true));
            }
        }
        public void SourceUpdated(){if(readied&&N!=null&&N.anchors.Count>0&&mode==""&&editStart==""&&!TypingInPanel())Inspect();}
        static string RescuePath=>System.IO.Path.GetFullPath("Library/VibeBlueprint/Unsaved");
        void RescueSourceView(){
            try{
                Shelf.WriteFile(System.IO.Path.Combine(RescuePath,doc.id+"."+DateTime.UtcNow.Ticks+".json"),JsonUtility.ToJson(doc,true));
                Debug.LogWarning("蓝图未保存，已保留本机暂存副本。请在蓝图菜单找回。");
            }catch(Exception e){Debug.LogError("蓝图与暂存副本均未保存，请检查磁盘。"+e.GetType().Name);}
        }
        void RescueMenu(GenericMenu m){
            if(!System.IO.Directory.Exists(RescuePath))return;
            foreach(var path in System.IO.Directory.EnumerateFiles(RescuePath,"*.json").OrderByDescending(x=>x)){
                Opt(m,"找回未保存草稿/"+System.IO.File.GetLastWriteTime(path).ToString("yyyy-MM-dd HH-mm-ss")+" "+System.IO.Path.GetFileName(path).Substring(0,6),()=>TryFile(()=>{
                    var copy=Document.Parse(System.IO.File.ReadAllText(path));copy.id=Item.Key();copy.revision=0;copy.title+=" · 暂存副本";Switch(copy);
                }));
            }
        }
        void RememberSourceView(){
            if(doc!=null&&P!=null)SessionState.SetString("VBP.04.selected."+doc.id,C.id+"|"+P.id);
        }
        void RestoreSourceView(){
            var v=SessionState.GetString("VBP.04.selected."+doc.id,"").Split('|');
            if(v.Length==2&&v[0]==C.id&&C.At(v[1])!=null){selected.Clear();selected.Add(v[1]);picked=v[1];}
        }
    }
}
