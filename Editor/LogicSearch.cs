using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace VibeBlueprint{
    public sealed class MatchRow {
        public string doc,sheet,id,label,detail,kind,file,text;
        public bool locked,open,uncertain;
    }
    public sealed class Finder {
        public readonly List<MatchRow> rows=new List<MatchRow>();
        public void Add(Document d,string only=""){
            var questions=d.ai.questions.GroupBy(q=>q.target).ToDictionary(g=>g.Key,g=>g.ToList());
            foreach(var s in d.sheets){
                if(only!=""&&s.id!=only)continue;
                string scope=d.title+" · "+s.name;
                foreach(var p in s.places){
                    var n=d.Of(p);var row=new MatchRow{doc=d.id,sheet=s.id,id=p.id,kind=n.kind,file=n.file??"",
                        label=Logic.Caption(d,p),detail=scope+" · "+n.symbol,
                        locked=CollabOps.Locked(d,s,p,"position")||CollabOps.Locked(d,s,p,"structure")||CollabOps.Locked(d,s,p,"content")};
                    var words=new List<string>{scope,n.name,n.kind,n.symbol,n.file,n.signature,n.summary,n.stage,n.passName,n.threads,n.macro,p.role,p.args,p.step,p.note,p.before,p.after,p.condition};
                    Action<string> addQ=key=>{
                        if(!questions.TryGetValue(key,out var list))return;
                        foreach(var q in list){words.Add(q.title);words.Add(q.answer);words.Add(q.response);if(q.state!="closed")row.open=true;}
                    };
                    addQ(n.id);addQ(p.id);
                    foreach(var b in n.blocks){words.Add(b.type);words.Add(b.title);if(b.type!="图片")words.Add(b.text);addQ(b.id);}
                    foreach(var a in n.ports){words.Add(a.name);words.Add(a.data);addQ(a.id);}
                    row.text=string.Join(" ",words);rows.Add(row);
                }
                foreach(var w in s.wires){
                    var a=d.Of(s.At(w.source));var b=d.Of(s.At(w.target));
                    var line=new MatchRow{doc=d.id,sheet=s.id,id=w.id,kind="连线",file=a.file+" "+b.file,
                        label=a.name+" → "+b.name,detail=scope+" · "+w.type,uncertain=w.unresolved};
                    line.text=string.Join(" ",line.label,a.symbol,b.symbol,scope,w.label,w.type,w.text,w.note,w.condition,line.file);
                    if(questions.TryGetValue(w.id,out var qs))foreach(var q in qs){line.open|=q.state!="closed";line.text+=" "+q.title+" "+q.answer+" "+q.response;}
                    rows.Add(line);
                }
            }
        }
        public IEnumerable<MatchRow> Search(string text,string kind="",string state="",string file=""){
            var terms=(text??"").Split(new[]{' ','\t','\n'},StringSplitOptions.RemoveEmptyEntries);
            foreach(var r in rows){
                if(kind!=""&&kind!=r.kind||state=="有问题"&&!r.open||state=="待确认"&&!r.uncertain||state=="已锁定"&&!r.locked)continue;
                if(file!=""&&r.file.IndexOf(file,StringComparison.OrdinalIgnoreCase)<0)continue;
                bool ok=true;foreach(var term in terms)if(r.text.IndexOf(term,StringComparison.OrdinalIgnoreCase)<0){ok=false;break;}
                if(ok)yield return r;
            }
        }
    }
    public partial class VibeWindow{
        [NonSerialized] Finder finder;
        [NonSerialized] Queue<string> books;
        [NonSerialized] ScrollView results;
        [NonSerialized] TextField queryBox;
        [NonSerialized] Label searchStatus;
        [NonSerialized] bool searching;
        string words="",filterKind="",filterState="",fileText="";
        int searchScope=1,searchPage,unreadable;
        double searchAt;
        void StartSearch(){
            EndText();hideLeft=false;searching=true;Responsive();FindPanel();
            queryBox.schedule.Execute(()=>queryBox?.Focus());
        }
        void ExitSearch(){
            searching=false;finder=null;books=null;results=null;queryBox=null;Responsive();Navigation();
        }
        void FindPanel(){
            rail.Clear();
            var head=Row(rail);head.Add(L("查找","sectionTitle"));head.Add(Box("grow"));head.Add(B("返回",ExitSearch,"tiny"));
            queryBox=new TextField();queryBox.AddToClassList("edit");queryBox.style.flexGrow=0;queryBox.SetValueWithoutNotify(words);rail.Add(queryBox);
            queryBox.RegisterValueChangedCallback(e=>{words=e.newValue;searchPage=0;searchAt=EditorApplication.timeSinceStartup+.14;});
            queryBox.RegisterCallback<KeyDownEvent>(e=>{if(e.keyCode==KeyCode.Escape)ExitSearch();});
            rail.Add(L("名称、代码、公式、批注或问题","subtle",true));
            var scopes=new[]{"当前画布","当前蓝图","工程内所有蓝图"};
            Drop(rail,scopes[searchScope]+"  ▾",m=>{
                for(int i=0;i<3;i++){int j=i;Opt(m,scopes[i],()=>{searchScope=j;FindPanel();},i==searchScope);}
            },"action");
            var filters=Row(rail);
            Drop(filters,filterKind==""?"类型 ▾":filterKind,m=>{
                foreach(var v in new[]{"","连线"}.Concat(Node.Kinds))Opt(m,v==""?"所有类型":v,()=>{filterKind=v;FindPanel();},filterKind==v);
            },"tiny");
            Drop(filters,filterState==""?"状态 ▾":filterState,m=>{
                foreach(var v in new[]{"","有问题","已锁定","待确认"})Opt(m,v==""?"全部状态":v,()=>{filterState=v;FindPanel();},filterState==v);
            },"tiny");
            rail.Add(L("文件或模块","fieldName"));var file=new TextField();file.AddToClassList("edit");file.style.flexGrow=0;file.SetValueWithoutNotify(fileText);
            file.RegisterValueChangedCallback(e=>{fileText=e.newValue;searchPage=0;searchAt=EditorApplication.timeSinceStartup+.14;});rail.Add(file);
            var action=Row(rail);
            action.Add(B("清空条件",()=>{words=fileText=filterKind=filterState="";FindPanel();},"tiny"));
            action.Add(B("停止扫描",()=>{books?.Clear();ShowMatches();},"tiny"));
            searchStatus=L("","subtle",true);rail.Add(searchStatus);
            results=new ScrollView(ScrollViewMode.Vertical);rail.Add(results);
            var paging=Row(rail);
            paging.Add(B("上一页",()=>{searchPage=Math.Max(0,searchPage-1);ShowMatches();},"tiny"));
            paging.Add(B("下一页",()=>{searchPage++;ShowMatches();},"tiny"));
            finder=new Finder();finder.Add(doc,searchScope==0?C.id:"");unreadable=0;searchPage=0;
            books=searchScope==2?new Queue<string>(shelf.All().Where(k=>k!=doc.id)):new Queue<string>();
            ShowMatches();
        }
        void SearchTick(){
            if(!searching||finder==null)return;
            if(books!=null&&books.Count>0){
                var book=books.Dequeue();try{var d=shelf.Open(book,out var problem);if(problem=="")finder.Add(d);else unreadable++;}
                catch{unreadable++;}
                if(books.Count==0||books.Count%4==0)ShowMatches();
            }else if(searchAt>0&&EditorApplication.timeSinceStartup>=searchAt)ShowMatches();
        }
        void ShowMatches(){
            searchAt=0;var found=finder.Search(words,filterKind,filterState,fileText).ToList();
            searchPage=Math.Min(searchPage,Math.Max(0,(found.Count-1)/30));
            searchStatus.text=found.Count+" 项 · 第 "+(searchPage+1)+" 页"+(books.Count>0?" · 待查 "+books.Count+" 份":"")+(unreadable>0?" · 跳过 "+unreadable+" 份":"");
            results.Clear();results.scrollOffset=Vector2.zero;
            foreach(var row in found.Skip(searchPage*30).Take(30)){
                var b=B(row.label,()=>TryFile(()=>GoMatch(row)),"item",row.detail);results.Add(b);
                results.Add(L(row.detail,"placeInfo",true));
            }
        }
        void GoMatch(MatchRow row){
            ExitSearch();ResetTrail();aiView=false;hideRight=false;Responsive();
            if(row.doc!=doc.id){var d=shelf.Open(row.doc,out var problem);if(problem!="")throw new InvalidOperationException("目标需恢复，请从蓝图菜单打开");Switch(d);}
            if(row.doc==doc.id)Jump(row.sheet,row.id);
        }
    }
}
