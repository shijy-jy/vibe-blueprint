using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace VibeBlueprint
{
    public partial class VibeWindow : EditorWindow
    {
        const string PathRoot="Packages/com.vibeblueprint.editor/Editor/";
        [NonSerialized] Document doc;
        Sheet C => doc.Active;
        Shelf shelf;
        Timeline history=new Timeline();
        readonly HashSet<string> selected=new HashSet<string>();
        string picked,link;
        Place P => C.At(picked);
        Node N => doc.Of(P);
        Wire W => C.wires.Find(q=>q.id==link);
        CopySet clipboard;
        string editStart="", statusText="";
        string lastFileTitle;
        void UpdateViewTitle(){
            if(lastFileTitle==doc.title)return;
            lastFileTitle=doc.title;
            caption.text=doc.title;caption.tooltip=doc.title;
        }
        double editAt,lastSnapshot;
        bool dirty,readied,hideLeft,hideRight,showImages=true,showHints=true;
        int naming;
        VisualElement root,side,bar,inspector,board,stage,rail,top,mini;
        Label status,scaleRead,countRead,crumb,caption,notice;
        Button undoButton,redoButton;
        ScrollView props;
        [MenuItem("Window/Vibe Blueprint/Open Whiteboard %#b")]
        public static void Open(){
            bool create=!HasOpenInstances<VibeWindow>();
            var w=GetWindow<VibeWindow>();
            if(create&&!w.docked){
                var area=EditorGUIUtility.GetMainWindowPosition();
                float width=Mathf.Clamp(area.width-90,780,1540),height=Mathf.Clamp(area.height-125,520,940);
                w.position=new Rect(area.center.x-width/2,area.center.y-height/2,width,height);
            }
            w.titleContent=new GUIContent("Vibe Blueprint");
            w.minSize=new Vector2(720,460);w.Show();w.Focus();
        }
        static VisualElement Box(string cls=""){
            var b=new VisualElement();if(cls!="")b.AddToClassList(cls);return b;
        }
        static Label L(string v,string cls="",bool wrap=false){
            var b=new Label(v??""){enableRichText=false};if(cls!="")b.AddToClassList(cls);
            if(wrap)b.style.whiteSpace=WhiteSpace.Normal;return b;
        }
        static Button B(string v,Action f,string cls="",string tip=""){
            var b=new Button(f){text=v,tooltip=tip};if(cls!="")b.AddToClassList(cls);return b;
        }
        void Drop(VisualElement into,string title,Action<GenericMenu> make,string cls=""){
            Button b=null;
            b=B(title,()=>{var m=new GenericMenu();make(m);m.DropDown(b.worldBound);},cls);
            into.Add(b);
        }
        static void Opt(GenericMenu m,string s,Action click,bool on=false){
            var text=new GUIContent(s.Replace('\n',' '));
            if(click==null)m.AddDisabledItem(text);else m.AddItem(text,on,()=>click());
        }
        public void CreateGUI(){
            minSize=new Vector2(720,460);titleContent=new GUIContent("Vibe Blueprint");
            shelf=new Shelf(Shelf.DefaultRoot);
            if(doc==null){
                try{
                    var id=shelf.LastID();
                    if(id!=null){
                        doc=shelf.Open(id,out var message);statusText=message;
                        dirty=message!="";
                        if(!dirty){shelf.Remember(doc);history=shelf.LoadTimeline(doc,out var notice);if(notice!="")statusText=notice;}
                    }
                }catch(Exception ex){statusText="打开失败，已保留原文件。"+ex.Message;}
                if(doc==null){doc=LogicExample.Create();dirty=true;}
                ResetPanel();SelectDefault();RestoreSourceView();
            }
            Build(rootVisualElement);
        }
        void Build(VisualElement host){
            host.Clear();root=Box("vb");host.Add(root);
            var sheet=AssetDatabase.LoadAssetAtPath<StyleSheet>(PathRoot+"Theme.uss");
            if(sheet!=null)root.styleSheets.Add(sheet);
            lastFileTitle=null;headerButtons();
            var main=Box("work");root.Add(main);
            rail=Box("rail");main.Add(rail);
            var center=Box("middle");main.Add(center);
            bar=Box("toolbar");center.Add(bar);
            Drop(bar,"＋ 节点",m=>AddMenu(m,Mid()),"primary");
            bar.Add(B("分组",Group,"flat","将选中对象装入分组"));
            Drop(bar,"路径  ▾",RouteMenu,"flat");
            bar.Add(B("源码",Source.SourceDesk.Open,"flat","索引与同步中心"));
            bar.Add(B("适应",Fit,"flat","显示全部节点  F"));
            Drop(bar,"显示  ▾",DisplayMenu,"flat");
            bar.Add(Box("grow"));
            bar.Add(B("详情",()=>{if(aiView){Panel(-1);return;}hideRight=!hideRight;Responsive();},"flat","显示或隐藏属性栏"));
            routeBar=Box("routeBar");center.Add(routeBar);
            SetupBoard(center);
            inspector=Box("inspector");main.Add(inspector);
            var foot=Box("foot");root.Add(foot);status=L(statusText,"status");foot.Add(status);
            foot.Add(Box("grow"));countRead=L("","muted");foot.Add(countRead);
            badge=L("AI 已关闭","muted");foot.Add(badge);
            root.RegisterCallback<GeometryChangedEvent>(g=>Responsive());
            readied=true;Refresh();
            root.schedule.Execute(()=>{if(!readied||root==null)return;if(!rememberView&&(ViewZoom<=0||ViewFit))Reframe();else DrawGraph();}).StartingIn(80);
            if(dirty){
                var previous=statusText;
                if(Save(true)&&!string.IsNullOrEmpty(previous))Say(previous,true);
            }else if(string.IsNullOrEmpty(statusText))Say("已打开本地蓝图");
        }
        void headerButtons(){
            top=Box("top");root.Add(top);
            top.Add(B("☰",()=>{if(root.resolvedStyle.width<1020){var m=new GenericMenu();Opt(m,"查找",StartSearch);CanvasMenu(m);m.DropDown(new Rect(10,42,165,0));}else{hideLeft=!hideLeft;Responsive();}},"flat","显示或隐藏导航"));
            top.Add(L("Vibe Blueprint","brand"));
            Drop(top,"蓝图  ▾",FileMenu,"flat");
            caption=L("","caption");top.Add(caption);top.Add(Box("grow"));SetupLenses();top.Add(Box("grow"));
            undoButton=B("撤销",()=>Step(false),"flat","Ctrl+Z");top.Add(undoButton);
            redoButton=B("重做",()=>Step(true),"flat","Ctrl+Y");top.Add(redoButton);
            top.Add(B("保存",()=>Save(true),"action","写入蓝图与快照  Ctrl+S"));
            Drop(top,"＋  画布",CanvasMenu,"action");
            collabButton=B("AI 协作",()=>Panel(aiView?-1:0),"action","连接外部 AI、审批提案和回答问题");top.Add(collabButton);
        }
        void Responsive(){
            if(root==null||rail==null)return;
            var w=root.resolvedStyle.width;
            rail.style.display=(searching||!hideLeft&&w>=1020)?DisplayStyle.Flex:DisplayStyle.None;
            inspector.style.display=hideRight||searching&&w<900?DisplayStyle.None:DisplayStyle.Flex;
            inspector.style.width=aiView?Mathf.Clamp(w*.285f,304,430):Mathf.Clamp(w*.235f,265,386);
            rail.style.width=searching?255:Mathf.Clamp(w*.154f,180,250);
            caption.style.display=w<1040?DisplayStyle.None:DisplayStyle.Flex;
            top.Q<Label>(className:"brand").style.display=w<886?DisplayStyle.None:DisplayStyle.Flex;
        }
        void SelectDefault(){
            selected.Clear();link=null;pending=null;freeSource=null;redirect=null;
            picked=(C.places.Find(a=>doc.Of(a).symbol=="ApplyErosion")??C.places.FirstOrDefault())?.id;
            if(picked!=null)selected.Add(picked);
        }
        void Say(string text,bool bad=false){
            statusText=text;
            if(status!=null){status.text=text;status.tooltip=text;status.EnableInClassList("warning",bad);}
        }
        void Refresh(bool right=true){
            if(!readied)return;
            EnsureLens();RouteControls();
            selected.RemoveWhere(i=>C.At(i)==null);
            if(!selected.Contains(picked))picked=selected.FirstOrDefault();
            if(W==null)link=null;
            if(!rememberView&&ViewZoom<=0&&board.contentRect.width>10)Fit();
            UpdateViewTitle();
            crumb.text=doc.title+"   /   "+C.name+"    ·    "+Logic.Views[C.lens];
            undoButton.SetEnabled(history.UndoCount>0||editStart!="");
            redoButton.SetEnabled(history.RedoCount>0);
            countRead.text=C.places.Count+" 节点     "+C.wires.Count+" 连线    ";
            if(grant.level>0&&authorizedSheet!=C.id)CloseGrant();
            Badges();Navigation();DrawGraph();if(right)Inspect();
        }
        void Update(){
            if(!readied||doc==null)return;
            Listen();SearchTick();
            if(editStart!=""&&EditorApplication.timeSinceStartup-editAt>.85)EndText();
            if(dirty&&editStart==""&&mode==""&&EditorApplication.timeSinceStartup-editAt>1.25)Save();
        }
        void OnDisable(){
            CloseGrant();
            if(!readied)return;
            RememberSourceView();if(mode!="")CancelDrag();EndText();if(dirty&&!Save(true))RescueSourceView();readied=false;
            foreach(var t in textures.Values)if(t!=null)DestroyImmediate(t);textures.Clear();
        }
        void Touch(){dirty=true;editAt=EditorApplication.timeSinceStartup;Say("有改动，等待保存");}
        void Type(Action edit){
            if(editStart=="")editStart=JsonUtility.ToJson(doc);
            edit();InvalidateMap();Touch();undoButton.SetEnabled(true);DrawGraph();UpdateViewTitle();crumb.text=doc.title+"   /   "+C.name+"    ·    "+Logic.Views[C.lens];
        }
        void EndText(){
            if(editStart=="")return;
            if(JsonUtility.ToJson(doc)!=editStart)history.Push(editStart);
            editStart="";
            if(readied){RecheckTrail();Navigation();undoButton.SetEnabled(history.UndoCount>0);redoButton.SetEnabled(history.RedoCount>0);}
        }
        void Commit(string old,string hint){
            try{
                doc.Validate();InvalidateMap();RecheckTrail();if(old!=JsonUtility.ToJson(doc)){history.Push(old);Touch();}
                Refresh();Say(hint);
            }catch(Exception ex){doc=Document.Parse(old);SelectDefault();Refresh();Say("未应用："+ex.Message,true);}
        }
        void Change(string title,Action act){
            EndText();string old=JsonUtility.ToJson(doc);
            try{act();Commit(old,title);}
            catch(Exception ex){doc=Document.Parse(old);SelectDefault();Refresh();Say(ex.Message,true);}
        }
        void Step(bool redo){
            EndText();
            if((redo?history.RedoCount:history.UndoCount)==0)return;
            try{doc=history.Step(doc,redo);}catch(Exception e){Say("未应用历史 "+e.Message,true);return;}pending=null;freeSource=null;redirect=null;Touch();Refresh();Say(redo?"已重做":"已撤销");
        }
        bool Save(bool manual=false){
            if(doc==null)return false;
            EndText();
            try{
                bool snap=manual||EditorApplication.timeSinceStartup-lastSnapshot>=300;
                shelf.Save(doc,snap,history);
                if(snap)lastSnapshot=EditorApplication.timeSinceStartup;
                dirty=false;Say((manual?"已保存快照":"已自动保存")+"  ·  "+DateTime.Now.ToString("HH:mm:ss"));return true;
            }catch(Exception ex){
                dirty=true;editAt=EditorApplication.timeSinceStartup+28;
                Say("尚未保存  ·  "+ex.Message+"  请从蓝图菜单另存或导出",true);return false;
            }
        }
        void Switch(Document next,string reason=""){
            if(dirty&&!Save())return;
            if(next.id==doc.id&&next.revision<doc.revision)next=shelf.Open(doc.id,out reason);
            next.Validate();returnTo.Clear();ResetTrail();CloseGrant();ResetPanel();doc=next;history=shelf.LoadTimeline(doc,out var notice);if(notice!="")reason=notice;SelectDefault();
            if(next.revision==0){dirty=true;Save(true);}
            else {shelf.Remember(doc);Shelf.WriteFile(shelf.Pointer,doc.id);}
            Refresh();Say(string.IsNullOrEmpty(reason)?"已打开本地蓝图 · "+doc.title:reason);
        }
        void Navigate(Sheet v){
            EndText();if(C.id!=v.id)CloseGrant();doc.current=v.id;SelectDefault();Touch();Refresh();
        }
        void Navigation(){
            if(rail==null)return;
            if(searching){FindPanel();return;}
            rail.Clear();rail.Add(B("查找         Ctrl F",StartSearch,"find"));
            var scroll=new ScrollView(ScrollViewMode.Vertical);rail.Add(scroll);
            scroll.Add(L("画布","eyebrow"));
            foreach(var c in doc.sheets){
                var b=B(c.name,()=>Navigate(c),"entry",c.name);
                b.EnableInClassList("on",C==c);scroll.Add(b);
            }
            scroll.Add(Box("rule"));scroll.Add(L("当前节点  ·  "+C.places.Count,"eyebrow"));
            foreach(var p in C.places.Take(100)){
                var n=doc.Of(p);
                var line=B((p.parent!=""?"    ":"")+(n.kind=="分组"?"▸  ":p.role=="调用"?p.step+"  ":"◇  ")+n.name,()=>Locate(p),"item",n.symbol+"  "+n.summary);
                line.EnableInClassList("selected",selected.Contains(p.id));scroll.Add(line);
            }
            if(C.places.Count>100)scroll.Add(B("只列前 100 个，查找全部",StartSearch,"tiny"));
            rail.Add(B("＋  引用已有节点",Reference,"action"));
            rail.Add(B("回收站   "+doc.trash.Count,Recycle,"flat"));
        }
        void DisplayMenu(GenericMenu m){
            string[] modes={"中文与代码名","仅中文","仅代码名"};
            for(int i=0;i<modes.Length;i++){int a=i;Opt(m,modes[a],()=>{naming=a;DrawGraph();},a==naming);}
            DensityMenu(m);
            Opt(m,"纹理示意",()=>{showImages=!showImages;DrawGraph();},showImages);
            Opt(m,"功能简述",()=>{showHints=!showHints;DrawGraph();},showHints);
            Opt(m,"显示网格",()=>{grid=!grid;stage.MarkDirtyRepaint();},grid);
            Opt(m,"蓝图与画布名称…",()=>{aiView=false;Responsive();SelectOnly(null);Refresh();});
        }
    }
}
