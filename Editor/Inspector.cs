using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace VibeBlueprint
{
    public partial class VibeWindow
    {
        string blockEdit="",lastSubject="";
        readonly Dictionary<string,Texture2D> textures=new Dictionary<string,Texture2D>();
        VisualElement Row(VisualElement parent){
            var v=Box("row");parent.Add(v);return v;
        }
        TextField Field(VisualElement into,string label,string value,Action<string> set,int lines=1,Action onPreview=null){
            if(label!="")into.Add(L(label,"fieldName"));
            var f=new TextField{multiline=lines>1};f.SetValueWithoutNotify(value??"");
            f.AddToClassList("edit");f.style.minHeight=lines*19+10;
            f.RegisterValueChangedCallback(e=>{Type(()=>set(e.newValue));onPreview?.Invoke();});
            f.RegisterCallback<FocusOutEvent>(e=>EndText());
            into.Add(f);return f;
        }
        void Inspect(){
            var key=aiView?"collab"+aiTab:link??picked??C.id;
            bool keep=key==lastSubject;float scroll=keep&&props!=null?props.scrollOffset.y:0;
            if(!keep)blockEdit="";
            lastSubject=key;
            inspector.Clear();
            props=new ScrollView(ScrollViewMode.Vertical);props.AddToClassList("properties");inspector.Add(props);
            TrailInspector();
            if(aiView)CollabPanel();
            else if(W!=null)WireInspector(W);
            else if(P!=null)NodeInspector(N,P);
            else PageInspector();
            var current=props;
            if(scroll>0)current.schedule.Execute(()=>current.scrollOffset=new Vector2(0,scroll));
        }
        void PageInspector(){
            props.Add(L("蓝图与画布","sectionTitle"));
            props.Add(L("本地独立文档   /   不写入 Shader 源码","subtle",true));
            Field(props,"蓝图名称",doc.title,v=>doc.title=v);
            var c=C;Field(props,"画布名称",C.name,v=>c.name=v);
            props.Add(Box("rule"));
            props.Add(L("操作提示","sectionTitle"));
            props.Add(L("拖动空白处平移，按 Shift 拖动框选。\n滚轮缩放，F 显示全部。\n右侧端口连到左侧输入。\n右键节点可建立自由关系。\n选中连线可以保存解释与问题。\nDelete 只移除当前摆放。","body",true));
            props.Add(B("引用已有节点",Reference,"action"));
            if(!string.IsNullOrEmpty(doc.migration))props.Add(L(doc.migration,"body",true));
        }
        void WireInspector(Wire w){
            var a=doc.Of(C.At(w.source));var b=doc.Of(C.At(w.target));
            props.Add(L("连线详情","sectionTitle"));
            if(PromptAt(w.id))QuestionLink(w.id);
            SourceNote(w.id);
            props.Add(L(a.name+"  →  "+b.name,"accent",true));
            if(w.type!="自由"){
                props.Add(L(a.ports.Find(p=>p.id==w.from)?.name+"  →  "+b.ports.Find(p=>p.id==w.to)?.name,"subtle",true));
                Drop(props,"关系类型    "+w.type+"  ▾",m=>{
                    foreach(string kind in Wire.Types.Where(x=>x!="自由"))Opt(m,kind,()=>Change("已修改关系",()=>w.type=kind),w.type==kind);
                },"action");
                props.Add(B("重新连接目标",()=>{outlet=C.At(w.source);pending=a.ports.Find(p=>p.id==w.from);redirect=w;DrawGraph();Say("请选择新的输入端口，Esc 取消");},"flat"));
            }else props.Add(L("自由关系  /  不参与计算","subtle"));
            WireLogic(w);
            Field(props,"画布短标签",w.label,v=>w.label=v);
            Field(props,"传递的数据与原因",w.text,v=>w.text=v,4);
            Field(props,"批注与待解问题",w.note,v=>w.note=v,4);
            props.Add(B("复制问题与上下文",()=>{EditorGUIUtility.systemCopyBuffer=a.name+" → "+b.name+"\n"+w.text+"\n"+w.note;Say("已复制，可粘贴给外部 AI");},"action"));
            props.Add(Box("rule"));props.Add(B("删除这条连线",DeleteSelection,"danger"));
        }
        void NodeInspector(Node n,Place p){
            var head=Row(props);var h=L(n.name,"sectionTitle",true);h.style.flexGrow=1;h.style.flexBasis=0;h.style.minHeight=25;head.Add(h);
            head.Add(L(n.kind,"typeTag"));
            var sub=L(n.symbol,"accent",true);props.Add(sub);
            if(PromptFor(p))QuestionLink(p.id);
            SourceNote(p.id,n.id);SourceSummary(n);
            props.Add(B("严格度与受管修改…",()=>Managed.ManagedDesk.ShowTab(1),"action"));
            var locks=Row(props);
            locks.Add(B(n.lockContent?"内容已锁":"锁定内容",()=>Change("已更新 AI 内容锁",()=>n.lockContent=!n.lockContent),n.lockContent?"activeSmall":"tiny","保护共享内容，分组下继承"));
            locks.Add(B(n.lockStructure?"结构已锁":"锁定结构",()=>Change("已更新 AI 结构锁",()=>n.lockStructure=!n.lockStructure),n.lockStructure?"activeSmall":"tiny","保护端口、连线和分组"));
            locks.Add(B(p.locked?"位置已锁":"锁定位置",()=>Change("已更新位置锁",()=>p.locked=!p.locked),p.locked?"activeSmall":"tiny"));
            NodeLogic(n,p);
            if(selected.Count>1){
                props.Add(L("已选 "+selected.Count+" 项，下方编辑当前主选项。","subtle",true));
                props.Add(B("创建分组",Group,"action"));
            }
            var lessonPhoto=n.art=="cloud"?LessonArt(n):null;
            if(lessonPhoto){
                var photo=Box("photo");photo.style.backgroundImage=lessonPhoto;props.Add(photo);
                props.Add(L("体积云示意图  ·  非实时渲染","subtle"));
            }
            int refs=doc.sheets.Sum(c=>c.places.Count(v=>v.node==n.id));
            if(refs>1)props.Add(L("共享定义  ·  修改内容会影响 "+refs+" 处摆放","subtle",true));
            if(n.child!="")props.Add(B("进入内部画布    →",Subcanvas,"action"));
            Field(props,"功能解释",n.summary,v=>n.summary=v,3);
            var list=n.blocks.ToArray();
            foreach(var b in list)BlockEditor(n,b);
            Drop(props,"＋  添加内容块",m=>{
                foreach(var type in Content.Types)Opt(m,type,()=>NewBlock(n,type));
            },"action");
            props.Add(Box("rule"));
            var more=new Foldout{text="名称、端口与模板",value=n.blocks.Count==0||n.name.StartsWith("新")};props.Add(more);
            Field(more,"中文名称",n.name,v=>{n.name=v;h.text=v;});
            Field(more,"代码原名 / 副标题",n.symbol,v=>{n.symbol=v;sub.text=v;});
            if(n.kind!="分组"){
                foreach(var port in n.ports){
                    more.Add(L(port.output?"输出端口":"输入端口","fieldName"));var row=Row(more);
                    Field(row,"",port.name,v=>port.name=v).tooltip="端口名称";
                    Field(row,"",port.data,v=>port.data=v).tooltip="类型或单位";
                    row.Add(B("×",()=>RemovePort(n,port),"flat"));
                }
                var buttons=Row(more);
                buttons.Add(B("＋ 输入",()=>Change("新增输入",()=>n.AddPort(false,"输入")),"action"));
                buttons.Add(B("＋ 输出",()=>Change("新增输出",()=>n.AddPort(true,"输出")),"action"));
            }
            more.Add(B("另存为本蓝图模板",()=>Change("模板已加入新建菜单",()=>doc.templates.Add(n.Duplicate())),"action"));
            if(n.child=="")more.Add(B("新建内部画布",Subcanvas,"flat"));
            Field(props,"本画布局部笔记",p.note,v=>p.note=v,2);
            var keys=Row(props);
            keys.Add(B(p.folded?"展开":"折叠",()=>Change("已切换节点",()=>p.folded=!p.folded),"action"));

            props.Add(B("从画布移除所选摆放",DeleteSelection,"flat"));
            props.Add(B("将当前定义移至回收站…",Discard,"danger"));
        }
        void RemovePort(Node n,Port p){
            int count=doc.sheets.Sum(c=>c.wires.Count(w=>w.from==p.id||w.to==p.id));
            if(count>0&&!EditorUtility.DisplayDialog("端口有关联",count+" 条连线及其批注将被移除，仍可撤销。","移除","取消"))return;
            Change("已移除端口",()=>{
                foreach(var c in doc.sheets)c.wires.RemoveAll(w=>w.from==p.id||w.to==p.id);
                n.ports.Remove(p);
            });
        }
        void NewBlock(Node n,string type){
            string text="";
            if(type=="图片"){text=ImportImage();if(text=="")return;}
            if(type=="表格")text="字段 | 类型\n密度 | float";
            if(type=="公式")text=@"\frac{a}{b} + c^{2}";
            Change("已添加"+type,()=>{var c=n.Add(type,type,text);blockEdit=c.id;});
        }
        string ImportImage(){
            var path=EditorUtility.OpenFilePanelWithFilters("选择图片","",new[]{"图片","png,jpg,jpeg"});
            if(path=="")return "";
            if(new FileInfo(path).Length>3*1024*1024){Say("请选择 3 MB 以内的图片",true);return "";}
            return Convert.ToBase64String(File.ReadAllBytes(path));
        }
        void BlockEditor(Node n,Content b){
            var v=Box("block");props.Add(v);var title=Row(v);
            title.Add(B((b.folded?"▸  ":"▾  ")+b.title,()=>Change("已切换内容",()=>b.folded=!b.folded),"blockTitle"));
            title.Add(B(b.visible?"已显示":"上图",()=>Change("画布显示已更新",()=>b.visible=!b.visible),b.visible?"activeSmall":"tiny","在画布上显示或隐藏内容"));
            title.Add(B(blockEdit==b.id?"完成":"编辑",()=>{EndText();blockEdit=blockEdit==b.id?"":b.id;Inspect();},"tiny"));
            if(blockEdit==b.id){
                Field(v,"标题",b.title,s=>b.title=s);
                VisualElement pre=Box();Action refresh=()=>{pre.Clear();pre.Add(Preview(b,false));};
                if(b.type=="图片")v.Add(B("更换图片",()=>{var img=ImportImage();if(img!="")Change("已更换图片",()=>b.text=img);},"action"));
                else Field(v,b.type=="公式"?"公式源码（支持上下标、分式）":b.type,b.text,s=>b.text=s,b.type=="代码"?7:3,refresh);
                if(b.type!="图片")v.Add(B("对比或恢复这段内容…",()=>VersionPicker(n,b),"action"));
                var r=Row(v);
                Action<int> move=offset=>{int i=n.blocks.IndexOf(b),j=i+offset;if(j>=0&&j<n.blocks.Count)Change("已调整顺序",()=>{n.blocks.RemoveAt(i);n.blocks.Insert(j,b);});};
                r.Add(B("上移",()=>move(-1),"flat"));r.Add(B("下移",()=>move(1),"flat"));
                r.Add(B("删除",()=>Change("已删除内容块",()=>n.blocks.Remove(b)),"danger"));
                v.Add(pre);refresh();
            }else if(!b.folded)v.Add(Preview(b,false));
        }
    }
}
