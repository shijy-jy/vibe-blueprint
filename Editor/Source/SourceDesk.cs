using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace VibeBlueprint.Source {
    public partial class SourceDesk:EditorWindow {
        static readonly string[] tabs={"工程源码","同步与失联","诊断"};
        static readonly string[] categories={"全部类型","文件","函数","类型","结构体","变量","资源","Kernel","入口","Pass","程序块","Include","宏","关键字","未知"};
        static readonly Color mint=new Color(.38f,.87f,.78f), amber=new Color(1f,.76f,.4f);
        [SerializeField] string query="",keywords="",folder="Assets",filePath="",partKey="",pass="",guard="",node="",anchor="",filter="",fileFilter="";
        [SerializeField] int kind,tab,depth=3,limit=90,sourceTab,atLine;
        [SerializeField] bool withPackages,fulltext;
        [SerializeField] Vector2 listScroll,panelScroll;
        string findKey="",notice="",reconnect="",currentBoard="",oldTicket="";
        int slice,codePage,relPage;
        bool warning;
        SourceMap map=>IndexSession.Map;
        VibeWindow host=>VibeWindow.Existing;
        Part chosen;
        List<Part> matches=new List<Part>();
        Stack<Part> back=new Stack<Part>();
        GUIStyle hint,normal,heading,code;
        static SourceDesk Desk(){
            var w=GetWindow<SourceDesk>("源码与同步");
            w.minSize=new Vector2(744,450);
            if(!w.docked&&w.position.width<800){
                var screen=EditorGUIUtility.GetMainWindowPosition();
                float width=Mathf.Clamp(screen.width-100,744,1020),height=Mathf.Clamp(screen.height-150,450,710);
                w.position=new Rect(screen.center.x-width/2,screen.center.y-height/2,width,height);
            }
            w.Show();w.Focus();return w;
        }
        [MenuItem("Window/Vibe Blueprint/Source Explorer")]
        public static void Open(){var w=Desk();w.tab=0;w.reconnect="";if(w.map!=null){w.folder=w.map.db.folder;w.keywords=w.map.db.keywords;}}
        [MenuItem("Assets/Vibe Blueprint/在源码索引中定位",false,2010)]
        public static void FromAsset(){
            var path=AssetDatabase.GetAssetPath(Selection.activeObject);
            var w=Desk();w.tab=0;w.fileFilter=path;w.query="";w.kind=0;w.atLine=0;w.findKey="";
            if(AssetDatabase.IsValidFolder(path)) {w.folder=path;w.fileFilter="";w.Start();}
            else if(Scan.Supported(path)&&path.StartsWith("Assets/")){
                if(w.map?.File(path)==null){w.folder=Path.GetDirectoryName(path).Replace('\\','/');w.Start();}
                else w.Pick(w.map.At(path,1).LastOrDefault());
            }else w.Tell("请选择文件夹或受支持的代码文件",true);
        }
        public static void OpenSync(string id=""){
            var w=Desk();w.tab=1;w.which=id!=""?1:0;w.node=id;w.anchor="";w.filter="";w.reconnect="";w.panelScroll=w.listScroll=Vector2.zero;
            w.currentBoard=w.host?.Board?.id??"";
        }
        public static void FromNode(Node n){
            var w=Desk();
            if(n.anchors.Count!=1||w.map==null){OpenSync(n.id);return;}
            var d=w.map.Compare(n,n.anchors.First());
            if(!d.Available){OpenSync(n.id);return;}
            w.Pick(d.current);w.tab=0;w.node=n.id;w.anchor=n.anchors[0].id;
            w.currentBoard=w.host?.Board?.id??"";
        }
        void OnEnable(){IndexSession.Changed+=Refresh;}
        void OnDisable(){IndexSession.Changed-=Refresh;}
        void OnFocus(){if(map!=null&&!IndexSession.Busy)IndexSession.Check();}
        void Refresh(){
            if(map!=null&&oldTicket!=map.db.ticket){
                oldTicket=map.db.ticket;folder=map.db.folder;keywords=map.db.keywords;back.Clear();findKey="";chosen=null;
                var p=map.db.parts.Where(x=>map.File(x).path==filePath&&x.key==partKey&&x.pass==pass&&x.condition==guard).Take(2).ToList();
                if(p.Count==1)chosen=p[0];
                EditorApplication.delayCall+=()=>VibeWindow.Existing?.SourceUpdated();
            }
            Repaint();
        }
        void Tell(string value,bool error=false){notice=value;warning=error;Repaint();}
        void Start(){notice="";IndexSession.Start(folder,keywords);}
        static bool Button(string t,float w=0)=>w>0?GUILayout.Button(t,GUILayout.Height(22),GUILayout.Width(w)):GUILayout.Button(t,GUILayout.Height(22));
        static void Row()=>GUILayout.BeginHorizontal();
        static void End()=>GUILayout.EndHorizontal();
        static void Gap(float n=6)=>GUILayout.Space(n);
        static void Bar(string t)=>GUILayout.Label(t,EditorStyles.boldLabel);
        void Caption(string value,bool alert=false){
            var old=GUI.contentColor;GUI.contentColor=alert?amber:mint;
            GUILayout.Label(value,hint);GUI.contentColor=old;
        }
        void Text(string text)=>GUILayout.Label(text??"",normal);
        void Pick(Part p,bool remember=true){
            if(p==null)return;
            if(remember&&chosen!=null&&p!=chosen)back.Push(chosen);
            chosen=p;filePath=map.File(p).path;partKey=p.key;pass=p.pass;guard=p.condition;
            codePage=relPage=sourceTab=0;panelScroll=Vector2.zero;tab=0;notice="";
            GUI.FocusControl(null);Repaint();
        }
        void StartBoard(Action<VibeWindow> action){
            if(host!=null){action(host);return;}
            VibeWindow.Open();
            EditorApplication.delayCall+=()=>{try{action(VibeWindow.Existing);}catch(Exception e){Tell(e.Message,true);}};
        }
        void Go(Action act){
            try{act();}catch(ExitGUIException){throw;}catch(Exception e){Tell(e.Message,true);}
            GUIUtility.ExitGUI();
        }
        void OnGUI(){
            if(hint==null){
                hint=new GUIStyle(EditorStyles.miniLabel){wordWrap=true,richText=false};
                normal=new GUIStyle(EditorStyles.wordWrappedLabel){richText=false,wordWrap=true};
                heading=new GUIStyle(EditorStyles.boldLabel){fontSize=15,wordWrap=true,richText=false};
                code=new GUIStyle(EditorStyles.textArea){fontSize=12,richText=false,wordWrap=true,padding=new RectOffset(8,8,7,7)};
            }
            if(map!=null&&oldTicket!=map.db.ticket)Refresh();
            if(host!=null&&host.Board.id!=currentBoard){currentBoard=host.Board.id;node=anchor=reconnect="";}
            Gap(5);Row();Gap(7);
            if(Button("扫描 Assets",100)){folder="Assets";Start();}
            if(Button("扫描选中目录",114)){
                string path=AssetDatabase.GetAssetPath(Selection.activeObject);
                if(path.StartsWith("Assets/")&&AssetDatabase.IsValidFolder(path)){folder=path;Start();}
                else Tell("请先在 Project 面板选择 Assets 下的目录。",true);
            }
            if(Button("重扫",50))Start();
            if(IndexSession.Busy){if(Button("停止",55))IndexSession.Cancel();}
            else if(Button("检查",55))IndexSession.Check();
            Gap(8);GUILayout.Label(new GUIContent("宏配置","例如 DETAIL=1 -LOW。留空保留未知。配置仅用于分析。"),GUILayout.Width(53));
            keywords=EditorGUILayout.TextField(keywords, GUILayout.MinWidth(70));Gap(4);
            if(Button("应用配置",80))Start();Gap(7);End();
            Row();Gap(9);Caption("只读   /   "+IndexSession.Status,IndexSession.Stale);Gap(8);End();
            if(notice!=""){Row();EditorGUILayout.HelpBox(notice,warning?MessageType.Warning:MessageType.Info);if(Button("关闭",44))notice="";End();}
            Gap(4);int next=GUILayout.Toolbar(tab,tabs,GUILayout.Height(25));
            if(next!=tab){
                if(next==1&&host!=null){
                    var selected=host.Chosen;
                    var linked=chosen==null||map==null?null:map.Reverse(host.Board,chosen).OrderByDescending(pair=>pair.node==selected).Select(pair=>new{pair.node,pair.anchor}).FirstOrDefault();
                    node=linked?.node.id??selected?.id??"";anchor=linked?.anchor.id??"";
                    filter="";which=0;syncPage=section=codePage=0;
                }
                tab=next;panelScroll=listScroll=Vector2.zero;GUI.FocusControl(null);reconnect="";
            }
            Gap(4);
            if(tab==1)Sync();
            else if(map==null){
                Gap(38);Row();GUILayout.FlexibleSpace();GUILayout.BeginVertical(GUILayout.Width(530));
                GUILayout.Label("从视觉效果追到实现",heading);Gap();
                Text("扫描 Assets，或在 Project 中选择目录。电脑本地分析 C#、ShaderLab、HLSL 和 Compute，保留原始片段、条件与行列。");
                Gap();Text("宏配置示例  DETAIL=1 -LOW   ·   启用 DETAIL，明确未定义 LOW。未指定的外部条件保留为候选。");
                Gap();Text("首次扫描可能需要一些时间。等待时可以继续编辑白板；再次扫描不会改写批注或真实代码。");
                GUILayout.EndVertical();GUILayout.FlexibleSpace();End();
            }else if(tab==0)Browse();else Diagnostics();
        }
        void Browse(){
            Row();Gap(5);
            GUILayout.BeginVertical(EditorStyles.helpBox,GUILayout.Width(Math.Min(354,position.width*.35f)),GUILayout.ExpandHeight(true));
            Row();query=EditorGUILayout.TextField(query,EditorStyles.toolbarSearchField);
            if(Button("清空",48)) {query=fileFilter="";atLine=kind=0;fulltext=false;withPackages=false;}
            End();
            Row();kind=EditorGUILayout.Popup(kind,categories,GUILayout.MinWidth(80));
            withPackages=GUILayout.Toggle(withPackages,"依赖",GUILayout.Width(56));
            fulltext=GUILayout.Toggle(fulltext,"正文",GUILayout.Width(55));End();
            Row();fileFilter=EditorGUILayout.TextField(fileFilter,GUILayout.MinWidth(75));
            GUILayout.Label("行",GUILayout.Width(18));atLine=Math.Max(0,EditorGUILayout.IntField(atLine,GUILayout.Width(45)));End();
            Caption("名称或签名  /  路径与行号（0 表示全部）");
            string key=string.Join("|",query,kind,withPackages,fulltext,fileFilter,atLine,map.db.ticket);
            if(findKey!=key){
                findKey=key;slice=0;listScroll=Vector2.zero;
                bool Has(string text,string search)=>search==""||text.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0;
                matches=map.db.parts.Where(p=>(withPackages||!map.File(p).outside)&&(kind==0||categories[kind]==p.kind)
                    &&Has(map.File(p).path,fileFilter)&&(atLine<1||p.line<=atLine&&p.last>=atLine)
                    &&(Has(p.name,query)||Has(p.signature,query)||Has(map.File(p).path,query)||fulltext&&Has(map.Raw(p),query)))
                    .OrderBy(p=>p.name.Equals(query,StringComparison.OrdinalIgnoreCase)?0:p.kind=="函数"?1:2).ThenBy(p=>p.name).ToList();
            }
            Pager(ref slice,matches.Count,60);
            listScroll=GUILayout.BeginScrollView(listScroll);
            foreach(var p in matches.Skip(slice*60).Take(60)){
                if(Entry(p,p.kind,Path.GetFileName(map.File(p).path)+"   ·   L"+p.line,chosen==p))Go(()=>Pick(p));
            }
            GUILayout.EndScrollView();GUILayout.EndVertical();
            panelScroll=GUILayout.BeginScrollView(panelScroll);
            if(chosen==null){
                Bar("选择一个符号");Text("点击左侧结果，查看提取依据。可从右侧调用点展开上游和下游，或在 Project 右键文件反查白板。");
                if(host?.Chosen!=null)Caption("白板选择   "+host.Chosen.name+"   ·   关联后可保留笔记与独立基线");
            }else Details(chosen);
            GUILayout.EndScrollView();Gap(5);End();
        }
        void Pager(ref int page,int count,int size){
            int max=Math.Max(0,(count-1)/size);
            page=Mathf.Clamp(page,0,max);
            Row();GUILayout.Label(count+" 项   "+(page+1)+" / "+(max+1),EditorStyles.miniLabel);
            if(Button("‹",28))page=Math.Max(0,page-1);
            if(Button("›",28))page=Math.Min(max,page+1);
            End();
        }
        bool Entry(Part p,string prefix,string detail,bool selected=false){
            return Tile(prefix+"   "+p.name,detail,map.Label(p)+"\n"+p.signature,selected);
        }
        bool Tile(string label,string detail,string tip,bool selected){
            var rect=GUILayoutUtility.GetRect(10,43,GUILayout.ExpandWidth(true));
            var inside=rect.Contains(Event.current.mousePosition);
            if(Event.current.type==EventType.Repaint){
                if(selected||inside)EditorGUI.DrawRect(rect,new Color(.21f,.61f,.61f,selected?.25f:.10f));
                if(selected)EditorGUI.DrawRect(new Rect(rect.x,rect.y,3,rect.height),mint);
            }
            GUI.Label(new Rect(rect.x+8,rect.y+2,rect.width-13,20),label,selected?EditorStyles.boldLabel:EditorStyles.label);
            GUI.Label(new Rect(rect.x+8,rect.y+21,rect.width-13,19),detail,EditorStyles.miniLabel);
            return GUI.Button(rect,new GUIContent("",tip),GUIStyle.none);
        }
        void ReadOnly(string text,int start=1){
            var lines=(text??"").Split('\n');
            int page=Math.Max(0,Math.Min((lines.Length-1)/70,codePage));
            if(lines.Length>70){Pager(ref page,lines.Length,70);codePage=page;}
            string display=string.Join("\n",lines.Skip(70*page).Take(70).Select((s,i)=>(i+start+page*70).ToString().PadLeft(4)+"    "+s.TrimEnd('\r')));
            var height=code.CalcHeight(new GUIContent(display),Math.Max(250,position.width*.58f-45));
            EditorGUILayout.SelectableLabel(display,code,GUILayout.Height(Math.Max(44,height+12)));
        }
        void Diagnostics(){
            panelScroll=GUILayout.BeginScrollView(panelScroll);
            Bar("当前环境   /   "+map.db.platform);
            Text(map.db.date+"   ·   宏："+(map.db.keywords==""?"未指定":map.db.keywords));
            foreach(var g in map.db.files.GroupBy(x=>Path.GetExtension(x.path)).OrderBy(x=>x.Key))Text(g.Key+"     范围内 "+g.Count(x=>!x.outside)+"     外部依赖 "+g.Count(x=>x.outside));
            foreach(var x in map.db.warnings)Caption(x,true);
            var issues=map.db.parts.Where(p=>p.issue!=""||p.links.Any(x=>!x.certain)).ToList();
            Pager(ref diagPage,issues.Count,40);
            foreach(var p in issues.Skip(40*diagPage).Take(40))if(Entry(p,p.kind,p.issue!=""?p.issue:"待核对 "+p.links.Count(x=>!x.certain)+" 项 · "+map.Label(p)))Go(()=>Pick(p));
            GUILayout.EndScrollView();
        }
        int diagPage;
    }
}
