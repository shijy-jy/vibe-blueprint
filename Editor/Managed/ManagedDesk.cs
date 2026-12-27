using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using VibeBlueprint.Source;
using static VibeBlueprint.Item;
namespace VibeBlueprint.Source {
    public partial class SourceDesk {
        public static void Visit(Part p,int line=0,bool external=false){
            if(p==null)return;
            var w=Desk();w.tab=0;w.Pick(p);if(external)w.OpenText(p,line);
        }
    }
}
namespace VibeBlueprint {
    public partial class VibeWindow {
        public void FlushForPlan(){
            EndText();Item.Require(mode==""&&(!dirty||Save(true)),"请先结束编辑并保存蓝图");
        }
        public void LoadReceipt(string boardId){
            if(doc.id!=boardId)return;
            CloseGrant();
            var next=shelf.Open(doc.id,out var note);
            Item.Require(next.id==doc.id&&note=="","请先检查蓝图备份");
            dirty=false;Switch(next,"受管版本已更新，跨文件撤销请使用恢复页");SourceRevision++;
        }
    }
}
namespace VibeBlueprint.Managed {
    public sealed class SliderRelease {
        bool dragging;
        public void Reset()=>dragging=false;
        public bool Tick(EventType ev,bool fieldChanged,bool armed,bool different){
            if(ev==EventType.MouseDown)dragging=false;
            if(fieldChanged&&(ev==EventType.MouseDown||ev==EventType.MouseDrag))dragging=true;
            if(ev!=EventType.MouseUp)return false;
            bool emit=dragging&&armed&&different;
            dragging=false;return emit;
        }
    }
    public sealed partial class ManagedDesk:EditorWindow {
        [SerializeField] int tab;
        [SerializeField] string scopePath="Assets/",filter="",chosenKey="",receiptId="";
        static readonly string[] tabs={"共享结构与绑定","严格度与调值","受管修改计划","核验与恢复"};
        Vector2 scroll,left,codeScroll;
        Action pending;
        string notice="",subject="",baseline="",autoKey="",impact="",review="",file="",planTitle="",summary="",newPath="";
        
        bool warn;
        readonly SliderRelease gesture=new SliderRelease();
        int page,choice,activeFile,level,config,operation;
        double number;
        WriteScope grant;
        Rules rules;
        ResourceIndex index;
        Plan plan;
        Receipt receipt;
        readonly HashSet<string> selected=new HashSet<string>();
        readonly HashSet<string> expanded=new HashSet<string>();
        static SourceMap Map=>IndexSession.Map;
        static VibeWindow Win=>VibeWindow.Existing;
        static Document Board=>Win?.Board;
        static Node Current=>Win?.Chosen;
        static string PathHere=>Path.GetFullPath(".").TrimEnd('\\','/');
        [MenuItem("Window/Vibe Blueprint/Managed Sources")]
        public static void Open()=>ShowTab(0);
        public static void ShowTab(int tab){
            var w=GetWindow<ManagedDesk>("共享结构与写回");
            w.minSize=new Vector2(810,510);
            if(!w.docked&&w.position.width<830){
                var screen=EditorGUIUtility.GetMainWindowPosition();
                float width=Mathf.Clamp(screen.width-120,810,1100),height=Mathf.Clamp(screen.height-180,510,780);
                w.position=new Rect(screen.center.x-width/2,screen.center.y-height/2,width,height);
            }
            w.SetTab(tab);w.Focus();
        }
        void SetTab(int next){tab=next;scroll=left=Vector2.zero;notice="";Repaint();}
        void OnEnable(){IndexSession.Changed+=Repaint;}
        void OnDisable(){Revoke();IndexSession.Changed-=Repaint;}
        void Revoke(){grant?.Close();grant=null;autoKey="";gesture.Reset();}
        void OnInspectorUpdate(){Repaint();}
        void Say(string text,bool warning=false){notice=text;warn=warning;}
        static bool Dialog(string title,string text,string ok)=>EditorUtility.DisplayDialog(title,text,ok,"取消");
        static void H(string s){GUILayout.Space(6);GUILayout.Label(s,EditorStyles.boldLabel);}
        static void Text(string s){if(!string.IsNullOrEmpty(s))GUILayout.Label(s,EditorStyles.wordWrappedLabel);}
        static void Info(string s,bool error=false){EditorGUILayout.HelpBox(s,error?MessageType.Warning:MessageType.Info);}
        static void Begin()=>EditorGUILayout.BeginHorizontal();
        static void End()=>EditorGUILayout.EndHorizontal();
        void Button(string label,Action action,bool enabled=true,int width=0,bool primary=false){
            var color=GUI.backgroundColor;if(primary)GUI.backgroundColor=new Color(.39f,.91f,.82f);
            using(new EditorGUI.DisabledScope(!enabled)){
                if(GUILayout.Button(label,GUILayout.Height(24),width==0?GUILayout.ExpandWidth(true):GUILayout.Width(width)))pending=action;
            }
            GUI.backgroundColor=color;
        }
        void Visit(string name,Part p,int line=0){
            if(p==null)return;
            Begin();Button(name+"     "+Map.File(p).path+"  ·  L"+(line>0?line:p.line),()=>SourceDesk.Visit(p,line));
            Button("原文",()=>SourceDesk.Visit(p,line,true),true,58);End();
        }
        void OnGUI(){
            pending=null;
            Begin();GUILayout.Label("VIBE  /  1.0",EditorStyles.boldLabel,GUILayout.Width(92));
            int next=GUILayout.Toolbar(tab,tabs,GUILayout.Height(26));End();
            if(next!=tab)pending=()=>SetTab(next);
            Begin();
            GUILayout.Label(IndexSession.Status,EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();
            Button(IndexSession.Busy?"停止扫描":"扫描 Assets",()=>{if(IndexSession.Busy)IndexSession.Cancel();else IndexSession.Start("Assets",Map?.db.keywords??"");},true,110);
            Button("同步中心",()=>SourceDesk.OpenSync(Current?.id??""),true,86);
            Button("白板",VibeWindow.Open,true,62);End();
            if(notice!="")Info(notice,warn);
            if(tab!=0){
                Begin();using(new EditorGUI.DisabledScope(grant!=null))scopePath=EditorGUILayout.TextField("允许写入的副本子目录",scopePath);
                Button(grant==null?"本次启用…":"撤销授权",Authorize,true,105,grant!=null);End();
                Text((grant==null?"写入关闭   ":"本次已授权   ")+PathHere+"   ·   域重载或关闭窗口后自动撤销");
            }
            if(tab==0)ResourcesView();
            else{
                scroll=EditorGUILayout.BeginScrollView(scroll);
                try{
                    if(tab==3)RecoveryView();
                    else if(Board==null||Current==null)Info("先在白板选择一个节点。可从同步中心绑定源码。");
                    else if(tab==1)ControlView();
                    else PlanView();
                }catch(ExitGUIException){throw;}catch(Exception ex){Info(ex.Message,true);}
                EditorGUILayout.EndScrollView();
            }
            if(pending!=null){
                try{notice="";pending();}
                catch(ExitGUIException){throw;}catch(Exception ex){Say(ex.Message,true);}
                Repaint();
            }
        }
        void Authorize(){
            if(grant!=null){Revoke();return;}
            if(Dialog("确认已在独立工程副本内",PathHere+"\n\n仅限 "+scopePath+" 的六类文本源码、对应元数据、当前蓝图和列入计划的严格度配置。应用会触发 Unity 导入和编译。请保留独立备份。AI 没有写盘权限。","这是副本，本次允许"))grant=new WriteScope(scopePath,PathHere);
        }
        void ResourcesView(){
            if(Map==null){Info("扫描 Assets 后，可按资源、Kernel 和文件名查看绑定及读写证据。");return;}
            if(index==null||index.map!=Map){index=new ResourceIndex(Map);page=0;}
            Begin();filter=EditorGUILayout.TextField("搜索绑定或调用文件",filter);
            Button("清空",()=>{filter="";page=0;},true,64);End();
            var paths=index.all.Where(x=>(x.Description+" "+Map.Label(x.host)+" "+x.fact.shader+" "+x.fact.cpu).IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0).ToList();
            if(paths.Count==0){Info("当前索引中未找到匹配绑定。可查看诊断和待核对项。");return;}
            Begin();
            EditorGUILayout.BeginVertical(EditorStyles.helpBox,GUILayout.Width(Mathf.Clamp(position.width*.31f,255,350)));
            var view=paths.FirstOrDefault(x=>x.key==chosenKey)??paths[0];
            H(paths.Count+" 路绑定  /  "+paths.Count(x=>!x.Confirmed)+" 待查");
            left=EditorGUILayout.BeginScrollView(left);
            page=Mathf.Clamp(page,0,(paths.Count-1)/45);
            foreach(var x in paths.Skip(page*45).Take(45)){
                var color=GUI.backgroundColor;
                if(x==view)GUI.backgroundColor=new Color(.35f,.92f,.8f);
                var style=new GUIStyle(EditorStyles.miniButton){alignment=TextAnchor.MiddleLeft,wordWrap=true,padding=new RectOffset(8,6,5,5)};
                string key=x.fact.property!=""?x.fact.property:x.fact.argument;
                if(GUILayout.Button(new GUIContent(key+"  ·  "+(x.fact.kernel!=""?x.fact.kernel:x.fact.scope)+"\n"+Path.GetFileName(Map.File(x.host).path)+"  L"+x.fact.line+"   "+(!x.Confirmed?"待查":x.Mismatch?"错位":x.fact.op),x.Description),style,GUILayout.MinHeight(47))){
                    chosenKey=x.key;scroll=Vector2.zero;
                }
                GUI.backgroundColor=color;
            }
            EditorGUILayout.EndScrollView();
            if(paths.Count>45){Begin();Button("上一页",()=>page--,page>0);Button("下一页",()=>page++,(page+1)*45<paths.Count);End();}
            EditorGUILayout.EndVertical();
            scroll=EditorGUILayout.BeginScrollView(scroll);
            var f=view.fact;H(view.Description);Info(view.Status+"   ·   "+Map.db.platform,!view.Confirmed||view.Mismatch);
            Text((f.cpu!=""?f.cpu:f.resource)+"   →   "+(f.shader==""?"Shader 待查":f.shader)+"   "+f.variant);
            if(Fold("证据","资源身份、宏与来源版本")){
                Text(view.key+"\n"+f.source+"\n静态索引   "+Map.db.date+"   /   宏   "+(Map.db.keywords==""?"未指定":Map.db.keywords));
                foreach(var source in view.Related().Select(p=>Map.File(p)).Distinct())
                    Text(source.path+"   "+source.stamp.Substring(0,Math.Min(16,source.stamp.Length)));
                Text("静态调用只说明已定位的文本。GPU 是否实际执行需要运行证据。");
            }
            if(view.left!=null||view.right!=null){
                H("字段对应   /   创建步长 "+(f.stride<0?"待查":f.stride+" B"));
                Begin();
                foreach(var x in new[]{view.left,view.right}){
                    EditorGUILayout.BeginVertical(EditorStyles.helpBox,GUILayout.Width((position.width-Mathf.Clamp(position.width*.31f,255,350)-56)/2));
                    if(x==null)Text("未定位");
                    else{
                        H(x.kind+"  "+(x.stride<0?"未知":x.stride+" B"));
                        Text(x.note);var other=x==view.left?view.right:view.left;
                        foreach(var slot in x.fields){
                            var ok=other?.fields.Any(y=>slot.offset>=0&&y.offset==slot.offset&&y.type==slot.type&&y.field.name==slot.field.name)==true;
                            var old=GUI.contentColor;if(!ok)GUI.contentColor=new Color(1,.68f,.34f);
                            Button("@"+slot.Offset+"   "+slot.type+"   "+slot.field.name+"   "+(ok?"✓":"待核"),()=>SourceDesk.Visit(x.part,slot.field.line,true));
                            GUI.contentColor=old;
                        }
                        Button("结构声明",()=>SourceDesk.Visit(x.part));
                    }
                    EditorGUILayout.EndVertical();
                }
                End();
            }
            var read=Readback.Open(view);
            if(read!=null){
                H("GPU 读回   /   "+read.description);
                Info(read.platform+"  "+read.time+"  "+(read.stamp==Readback.Version(view,Map)&&!IndexSession.Stale?"当前条件":"历史证据，需重新实测"),read.stamp!=Readback.Version(view,Map)||IndexSession.Stale);
                Text(string.Join("\n",read.records));
            }
            H("调用与数据路径");
            foreach(var step in new[]{("创建",f.created),("上传",f.upload),("属性 ID",f.propertyLine),("入口查找",f.kernelLine),("绑定",f.line),("派发",f.dispatch),("读回",f.readback)})
                if(step.Item2>0)Visit(step.Item1,view.host,step.Item2);
            Visit("资源声明",view.resource);Visit("Kernel",view.kernel);
            foreach(var x in view.uses)Visit(x.use.kind+" · "+x.body.name,x.body,x.use.line);
            if(view.Confirmed&&view.uses.Count==0)Text("未证实本入口的 GPU 读写行为");
            H("影响分析   /   共享定义与调用方");
            var peers=index.all.Where(x=>x!=view&&x.Confirmed&&view.Confirmed&&(x.resource==view.resource||x.left!=null&&view.left?.part==x.left.part||x.right!=null&&view.right?.part==x.right.part));
            foreach(var x in peers)Button(x.Description,()=>{chosenKey=x.key;filter="";scroll=Vector2.zero;});
            var nodes=Board==null?new List<Node>():view.Related().SelectMany(p=>Map.Reverse(Board,p)).Select(x=>x.node).Distinct().ToList();
            foreach(var n in nodes)foreach(var c in Board.sheets)foreach(var q in c.places.Where(x=>x.node==n.id))
                Button("定位  "+c.name+" / "+n.name,()=>Win.ShowPlacement(c.id,q.id));
            if(Current!=null)Button("为 "+Current.name+" 制定修改计划",()=>{file=Map.File(view.host).path;SetTab(2);});
            EditorGUILayout.EndScrollView();End();
        }
        Literal literal;
        string previous="";
        void ControlView(){
            var n=Current;var d=Board;
            string key=d.id+n.id+d.revision;
            if(subject!=key){
                subject=key;rules=Clone(n.rules);choice=0;baseline=autoKey="";gesture.Reset();
            }
            H(n.name+"   /   当前为"+Policy.Names[Policy.Level(d,n)]+"   ·   "+Policy.Uses(d,n)+" 处摆放");
            int proj=Policy.Default;
            Begin();int desired=EditorGUILayout.Popup("项目默认",proj-1,Policy.Names.Skip(1).ToArray())+1;
            if(desired!=proj)pending=()=>{
                if(Dialog("修改当前工程的蓝图规则",Policy.Names[proj]+"  →  "+Policy.Names[desired]+"\n对未覆盖的子级生效。仅改变项目配置。","保存默认值")){Policy.Default=desired;autoKey=baseline="";}
            };
            rules.level=EditorGUILayout.Popup("局部覆盖",rules.level,Policy.Names);End();
            Text("继承沿分组和父画布查找。多处摆放取最严级别。布局、知识只保存在白板。");
            rules.unit=EditorGUILayout.TextField("单位",rules.unit);
            rules.space=EditorGUILayout.TextField("坐标空间",rules.space);
            rules.definition=EditorGUILayout.TextField("数据定义",rules.definition);
            string formula=Policy.Equations(n);
            if(n.rules.approvedFormula!="")Text("上次确认  ·  "+n.rules.date+"\n"+n.rules.approvedFormula);
            Text("当前公式  ·  "+(formula==""?"请在白板添加公式块":formula));
            if(n.rules.approvedFormula!=""&&formula!=n.rules.approvedFormula)Info(SourceMap.Difference(n.rules.approvedFormula,formula)+"\n已停止同步，需人工核实推导及精度。",true);
            string missing=Policy.Missing(n);
            if(Policy.Level(d,n)==3&&missing!="")Info("严格模块缺少 "+missing+"。AI 需先提问。",true);
            Begin();Button("保存规则",()=>Win.SetSource(n,"修改严格度与数据定义",target=>target.rules=Clone(rules)));
            Button("确认当前公式和定义…",()=>{
                if(Dialog("确认严格基线","上次\n"+n.rules.approvedFormula+"\n当前\n"+formula+"\n"+rules.unit+"  ·  "+rules.space+"  ·  "+rules.definition,"已逐项核对")){
                    var copy=Clone(n);copy.rules=Clone(rules);Policy.Confirm(copy);
                    Win.SetSource(n,"人工确认设计",target=>{target.rules=Clone(rules);Policy.Confirm(target);});
                }
            },formula!="");End();
            H("L2   /   源码默认值");
            if(n.anchors.Count==0||Map==null||IndexSession.Stale||IndexSession.Busy){Info("需要已绑定的节点和最新工程索引。");return;}
            choice=EditorGUILayout.Popup("源码基线",Math.Min(choice,n.anchors.Count-1),n.anchors.Select(x=>x.Description).ToArray());
            var anchor=n.anchors[choice];
            string current=key+Map.db.ticket+anchor.id+Policy.Default;
            if(current!=baseline){
                literal=Literal.Evaluate(Map,d,n,anchor);number=literal.value;
                baseline=current;autoKey="";gesture.Reset();
            }
            var v=literal;
            Text(v.path+"   ·   "+v.title+"   ·   "+v.uses+" 处静态使用\n"+v.scope);
            if(!v.Auto){Info(v.reason,true);Button("转为高影响修改方案",()=>{file=v.path;SetTab(2);});return;}
            var f=Map.File(v.part);
            Text(v.number.type+"   /   "+v.min+" … "+v.max+"   /   "+f.encoding+"  "+Files.Eol(f.raw)+"   /   仅替换 "+v.number.token);
            bool auto=autoKey==current&&grant!=null;
            bool arm=EditorGUILayout.ToggleLeft("仅此声明，本次拖动结束后自动应用一次",auto);
            if(arm!=auto)pending=()=>{
                if(!arm){autoKey="";return;}
                Require(grant!=null,"先授权副本子目录");
                grant.Check(v.path);
                if(Dialog("开启一次调值",v.path+"\n"+v.title+"   "+v.min+" … "+v.max+"\n"+v.scope+"\n仅在本次拖动松手时同步源码默认值，并记录蓝图版本。","本次启用"))autoKey=current;
            };
            var ev=Event.current.rawType;
            EditorGUI.BeginChangeCheck();
            bool integer=v.number.type=="int"||v.number.type=="uint";
            float t=EditorGUILayout.Slider("候选值",(float)number,(float)v.min,(float)v.max);
            bool moved=EditorGUI.EndChangeCheck();
            if(moved){
                number=integer?Math.Round((double)t):t;

            }
            number=EditorGUILayout.DoubleField("精确输入",number);
            bool changed=number!=v.value;
            if(changed&&number>=v.min&&number<=v.max)Text(SourceMap.Difference(f.raw,v.Substitute(Map,number)));
            Text("预览仅展示文本差异，不修改材质、场景实例或磁盘。手动应用须确认。");
            Plan build(){Win.FlushForPlan();return Plan.Adjust(Map,Board,Current,anchor,number);}
            Begin();
            Button("预览影响",()=>{plan=build();Preview();SetTab(2);},changed);
            Button("手动应用一次…",()=>{plan=build();Preview();Commit(false);},changed&&grant!=null,0,true);
            End();
            if(gesture.Tick(ev,moved,auto,changed)){
                pending=()=>{autoKey="";plan=build();Preview();Commit(true);};
            }
        }
        void Preview(){
            impact=plan.Impact(Board);
            review=plan.Seal();previous=string.Join("\n\n",plan.changes.Select(c=>c.Diff()));
            expanded.Add("影响");expanded.Add("预览");
        }
        void Commit(bool auto){
            Require(plan!=null&&review==plan.Seal()&&plan.board==Board.id&&plan.node==Current.id,"目标或候选已变，请重新预览");
            Require(!Monitor05.Active,"正在核验上一任务");
            Win.FlushForPlan();
            if(!auto&&!Dialog("确认对工程副本应用 L"+plan.level,PathHere+"\n"+plan.purpose+"\n"+string.Join("\n",plan.changes.Select(x=>x.kind+"   "+x.path))+"\n蓝图 "+Board.title+(plan.projectLevel!=0?"  和项目规则":"")+"\n\n请确认已审阅所有差异，包括其他画布的影响。","应用已审阅的版本"))return;
            try{
                var saved=Receipt.Apply(plan,grant,review);
                receiptId=saved.id;plan=null;review=impact="";receipt=null;SetTab(3);
            }finally{autoKey="";Win.LoadReceipt(Board.id);}
        }
        bool Fold(string key,string label){
            bool open=EditorGUILayout.Foldout(expanded.Contains(key),label,true);
            if(open)expanded.Add(key);else expanded.Remove(key);
            return open;
        }
        Plan NewPlan(){
            Require(plan==null||Dialog("重新制定","当前未应用的计划将被替换。","替换"),"保留当前草案");
            Win.FlushForPlan();activeFile=0;review=impact=previous="";
            return new Plan(Map,Board,Current){level=level+3,purpose=planTitle,summary=summary,projectLevel=config};
        }
        void PlanView(){
            H(Current.name+"   /   蓝图版本 "+Board.revision);
            if(Current.anchors.Count==0)Info("独立节点只能编辑蓝图。先用工程源码索引关联当前工程资产。",true);
            if(Map==null||Map.db.folder!="Assets"||IndexSession.Stale||IndexSession.Busy)Info("需要最新 Assets 全量索引。旧方案保留供比较，不能直接提交。",true);
            foreach(var draft in Current.suggestions){
                Button("从已接受草案建立方案   ·   "+draft.actor+"   "+draft.intent,()=>{
                    var p=NewPlan();p.Suggest(Current,draft);plan=p;Preview();
                });
            }
            if(plan==null){
                level=EditorGUILayout.Popup("方案级别",level,new[]{"L3  结构","L4  算法"});
                planTitle=EditorGUILayout.TextField("修改目的",planTitle);
                summary=EditorGUILayout.TextField("影响与验证",summary);
                Button("建立方案",()=>plan=NewPlan(),Map!=null&&Current.anchors.Count!=0,0,true);
                Info("源码使用已索引的原文。结构和算法必须先制定方案。接受 AI 草案后还需审阅差异并单独应用。");return;
            }
            var p=plan;
            if(p.node!=Current.id||p.board!=Board.id||p.revision!=Board.revision||p.map!=Map)Info("选择、蓝图或索引已改变。请检查并重建方案。",true);
            Begin();GUILayout.Label("L"+p.level+"  /  "+p.actor,EditorStyles.boldLabel);
            Button("放弃方案",()=>{if(Dialog("放弃当前草案","尚未提交的编辑将被移除。","放弃"))plan=null;},true,100);End();
            if(p.level>2){
                p.purpose=EditorGUILayout.TextField("修改目的",p.purpose);
                p.summary=EditorGUILayout.TextField("影响与验证",p.summary);
                p.projectLevel=EditorGUILayout.Popup("同时更新项目默认",p.projectLevel,new[]{"不改配置","自由","标准","严格"});
                Begin();operation=EditorGUILayout.Popup(operation,new[]{"替换","新增","删除"},GUILayout.Width(76));
                if(operation==1)newPath=EditorGUILayout.TextField(newPath);
                else{
                    var choices=p.map.db.files.Where(x=>!x.outside&&x.path.StartsWith("Assets/")&&Scan.Supported(x.path)).Select(x=>x.path).OrderBy(x=>x).ToArray();
                    if(choices.Length>0){
                        if(!choices.Contains(file))file=Current.anchors.Select(x=>x.basis.path).FirstOrDefault(choices.Contains)??choices[0];
                        file=choices[EditorGUILayout.Popup(Array.IndexOf(choices,file),choices)];
                    }
                }
                Button("加入清单",()=>{
                    string path=operation==1?newPath:file;
                    p.Stage(path,operation==0?p.map.File(path).raw:"",new[]{"替换","新增","删除"}[operation]);
                    activeFile=p.changes.Count-1;codeScroll=Vector2.zero;
                },true,100);
                End();
            }else Text(p.purpose);
            if(p.changes.Count==0){Info("选择源文件并加入清单。现有文件保留原始编码和换行。");return;}
            activeFile=Mathf.Clamp(activeFile,0,p.changes.Count-1);Begin();
            activeFile=EditorGUILayout.Popup(activeFile,p.changes.Select(x=>x.kind+"   "+x.path+"   ·   "+x.format).ToArray());
            var e=p.changes[activeFile];
            if(p.level>2)Button("移出",()=>p.changes.Remove(e),true,65);End();
            if(e.kind=="删除"){
                Info("将连同 .meta 移除。请单独输入完整路径，确认没有需要保留的引用。",true);
                e.deletion=EditorGUILayout.TextField("确认删除",e.deletion);
            }else if(p.level>2){
                H("候选源码   /   只编辑内存中的草案");
                codeScroll=EditorGUILayout.BeginScrollView(codeScroll,GUILayout.Height(216));
                EditorGUI.BeginChangeCheck();
                var value=EditorGUILayout.TextArea(e.value,GUILayout.ExpandHeight(true));
                if(EditorGUI.EndChangeCheck()){
                    var style=Files.Eol(e.original);
                    string lf=value.Replace("\r\n","\n").Replace("\r","\n");
                    e.value=style=="CRLF"?lf.Replace("\n","\r\n"):style=="CR"?lf.Replace("\n","\r"):style=="混合"?value:lf;
                }
                EditorGUILayout.EndScrollView();
                if(Fold("原文","显示原文"))Text(e.original);
            }
            Begin();Button("生成影响与差异",Preview);
            bool ready=review!=""&&review==p.Seal()&&p.node==Current.id&&p.board==Board.id&&p.revision==Board.revision&&p.map==Map;
            Button("应用已审阅方案…",()=>Commit(false),grant!=null&&ready&&!Monitor05.Active,0,true);End();
            if(ready){
                Info("蓝图将追加待核验记录，保留既有设计及绑定基线。"+(p.projectLevel>0?"项目默认改为"+Policy.Names[p.projectLevel]:""));
                if(Fold("预览","逐文件差异  ·  "+p.changes.Count))Text(previous);
                if(Fold("影响","受影响的画布、绑定与调用方  ·  按文件保守展开"))Text(impact);
            }else Text("候选有变化，需重新生成差异。");
        }

        bool redo;
        void RecoveryView(){
            var ids=Receipt.List().ToList();
            H("恢复清单   /   "+ids.Count+" 次受管任务");
            if(ids.Count==0){Info("此工程还没有受管写回。所有恢复操作均需单独授权。");return;}
            if(!ids.Contains(receiptId))receiptId=ids[0];
            Begin();int ix=ids.IndexOf(receiptId);
            int next=EditorGUILayout.Popup(ix,ids.Select(k=>Directory.GetCreationTime(Receipt.Root+"/"+k).ToString("yyyy-MM-dd HH:mm:ss")+"   ·   "+k).ToArray());End();
            if(next!=ix){receiptId=ids[next];receipt=null;selected.Clear();redo=false;}
            Button("打开独立恢复文件夹  ·  RESTORE.md",()=>EditorUtility.RevealInFinder(Path.GetFullPath(Receipt.Root+"/"+receiptId+"/RESTORE.md")));
            if(receipt==null||receipt.id!=receiptId){receipt=Receipt.Open(receiptId);selected.Clear();redo=false;}
            var r=Receipt.Open(receiptId);var s=r.progress;
            if(grant==null&&scopePath=="Assets/")scopePath=r.folder;
            H(r.purpose+"   ·   "+r.actor+"   /   "+r.folder);
            Text(r.summary);
            Info(s.stage+"   ·   记录 "+s.written+" / "+s.selection.Count+"\n导入  "+s.imported+"     编译  "+s.compiled+"     索引  "+s.indexed+"\n"+s.error,!s.finished);
            Text("以当前磁盘哈希为准。外部修改和缺失项保留。恢复不会撤销其他任务的变动。");
            int action=GUILayout.Toolbar(redo?1:0,new[]{"恢复到操作前","重新应用任务版本"});
            if((action==1)!=redo){redo=!redo;selected.Clear();}
            string desired=redo?"原版":"任务版";
            bool Eligible(Target t){
                if(t.kind=="元数据")return false;
                var meta=r.files.FirstOrDefault(x=>x.path==t.path+".meta");
                return !t.Protected&&meta?.Protected!=true&&(t.State()==desired||meta?.State()==desired);
            }
            Begin();
            Button("选中全部可处理项",()=>{selected.Clear();foreach(var t in r.files.Where(Eligible))selected.Add(t.path);});
            Button("取消选择",()=>selected.Clear());
            Button("用当前索引复核",()=>Monitor05.Inspect(r,Map),Map!=null&&!IndexSession.Busy&&!Monitor05.Active);End();
            for(int i=0;i<r.files.Count;i++){
                var t=r.files[i];var state=t.State();var eligible=Eligible(t);
                if(!eligible)selected.Remove(t.path);
                Begin();
                using(new EditorGUI.DisabledScope(!eligible)){
                    if(EditorGUILayout.Toggle(selected.Contains(t.path),GUILayout.Width(22)))selected.Add(t.path);else selected.Remove(t.path);
                }
                var color=GUI.contentColor;
                if(t.Protected)GUI.contentColor=new Color(1,.68f,.35f);
                bool show=Fold(t.path,state+"   /   "+t.kind+"    "+t.path);
                GUI.contentColor=color;End();
                if(show){
                    Text(t.format+"\n旧  "+t.before+"\n新  "+t.after+"\n现  "+Files.State(t.path));
                    Text(r.Diff(i,!redo));
                }
            }
            var remain=string.Join("\n",r.files.Where(t=>t.kind!="元数据"&&!selected.Contains(t.path)).Select(t=>t.path+"  ·  "+t.State()));
            Text("将保留现状\n"+(remain==""?"无遗漏项":remain));
            Button((redo?"重新应用":"恢复")+"所选 "+selected.Count+" 项…",()=>{
                Win?.FlushForPlan();
                var paths=selected.ToArray();
                if(!Dialog("确认"+(redo?"重新应用":"恢复"),PathHere+"\n\n"+string.Join("\n",paths)+"\n同步处理关联元数据。其余保留\n"+remain,"已核对差异"))return;
                try{r.Restore(grant,paths,!redo);selected.Clear();}
                finally{Win?.LoadReceipt(r.board);}
            },grant!=null&&selected.Count>0&&!Monitor05.Active,0,true);
        }
    }
}
