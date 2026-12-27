using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Linq;

namespace VibeBlueprint.Release {
    public static partial class Exchange {
        static string Escape(string text){
            string clean=(text??"").Replace("&","&amp;").Replace("<","&lt;").Replace(">","&gt;");
            return Regex.Replace(clean,@"([\\\[\]_\x60*|!#])",@"\$1").Replace("\r","").Replace("\n","  \n");
        }
        static string Cell(string text)=>Escape(text).Replace("  \n","<br>");
        static string Block(string text,string lang=""){
            text=text??"";
            string fence=new string('~',Math.Max(3,Regex.Matches(text,"~+").Cast<Match>().Select(m=>m.Length+1).DefaultIfEmpty(3).Max()));
            return fence+lang+"\n"+text+"\n"+fence;
        }
        public static string Markdown(Document d,bool archive=false){
            d.Validate();var text=new StringBuilder();
            void Line(string s=""){text.Append(s).Append('\n');}
            void Body(string s){if(!string.IsNullOrWhiteSpace(s)){Line(Escape(s));Line();}}
            string Link(string name,string id)=>"["+Cell(name)+"](#v-"+Uri.EscapeDataString(id)+")";
            void Tag(string id){Line("<a id=\"v-"+Uri.EscapeDataString(id)+"\"></a>");Line();}
            string NodeRef(Node n)=>n==null?"待定位":Link(n.name,n.id);
            string PortName(Node n,string id)=>n?.ports.FirstOrDefault(p=>p.id==id)?.name??"";
            var media=Images(d,new List<string>());
            string ImageName(string id)=>archive?id:"data:image/"+(id.EndsWith(".png")?"png":"jpeg")+";base64,"+Convert.ToBase64String(media[id]);
            Line("# "+Cell(d.title));Line();
            Line("Vibe Blueprint "+Version+"　·　"+d.format+"　·　r"+d.revision+"　·　"+Counts(d));Line();
            Line("> 阅读副本保留作者内容及来源位置。关系表示蓝图描述，实测以注明的运行记录为准。");Line();
            Line("## 画布目录");Line();
            foreach(var s in d.sheets)Line("- "+Link(s.name,s.id)+"　"+s.places.Count+" 处摆放，"+s.wires.Count+" 条连线");
            Line();
            foreach(var s in d.sheets){
                Tag(s.id);Line("## "+Cell(s.name));Line();
                if(s.places.Count>0){
                    Line("| 摆放 | 定义 | 角色与步骤 | 条件和参数 | 局部批注 |");
                    Line("| --- | --- | --- | --- | --- |");
                    int i=0;var number=new Dictionary<string,int>();
                    foreach(var p in s.places){
                        number[p.id]=++i;
                        Line("| "+i+" | "+NodeRef(d.Of(p))+" | "+Cell((p.role+" "+p.step).Trim())+" | "+Cell((p.condition+" "+p.args).Trim())+" | "+Cell(p.note)+" |");
                    }
                    Line();
                    foreach(var p in s.places.Where(x=>!string.IsNullOrEmpty(x.before)||!string.IsNullOrEmpty(x.after)))Line("- "+number[p.id]+"　"+Cell(p.before)+" → "+Cell(p.after));
                    if(s.wires.Count>0){
                        Line();Line("### 关系与传递");Line();
                        foreach(var edge in s.wires){
                            var a=d.Of(s.At(edge.source));var b=d.Of(s.At(edge.target));
                            Line("- "+number[edge.source]+" "+NodeRef(a)+" "+Cell(PortName(a,edge.from))+" → "+number[edge.target]+" "+NodeRef(b)+" "+Cell(PortName(b,edge.to))+
                                "　**"+Cell(edge.type)+"** "+(edge.unresolved?"待核对 ":"")+Cell(string.Join(" · ",new[]{edge.label,edge.condition,edge.text,edge.note}.Where(t=>!string.IsNullOrEmpty(t)))));
                        }
                    }
                }
                Line();
            }
            Line("## 节点与推导");Line();
            foreach(var n in d.nodes){
                Tag(n.id);Line("### "+Cell(n.name)+"　·　"+Cell(n.kind));Line();
                Body(string.Join(" · ",new[]{n.symbol,n.stage,n.passName,n.threads,n.macro}.Where(v=>!string.IsNullOrEmpty(v))));
                Body(n.summary);
                if(!string.IsNullOrWhiteSpace(n.signature)){Line(Block(n.signature));Line();}
                var child=d.sheets.FirstOrDefault(s=>s.id==n.child);
                if(child!=null)Line("子画布　"+Link(child.name,child.id)+"\n");
                if(n.rules!=null){
                    Body(string.Join(" · ",new[]{n.rules.unit,n.rules.space,n.rules.definition}.Where(x=>!string.IsNullOrEmpty(x))));
                    if(!string.IsNullOrEmpty(n.rules.approvedFormula)){
                        Line("已确认公式　"+Cell(n.rules.date));Line();Line(Block(n.rules.approvedFormula));Line();
                    }
                }
                string art="assets/art-"+n.art+".png";
                if(d.HasSampleArt(n)&&media.ContainsKey(art))Line("![示例图]("+ImageName(art)+")\n");
                foreach(var b in n.blocks){
                    Line("#### "+Cell(b.title==""?b.type:b.title));Line();
                    string raw=b.text??"";
                    if(b.type=="代码"||b.type=="公式"){Line(Block(raw));Line();}
                    else if(b.type=="表格"){
                        var rows=raw.Replace("\r","").Split('\n').Select(line=>line.Trim().Trim('|').Split('|')).ToList();
                        if(rows.Count>1&&rows.All(x=>x.Length==rows[0].Length)){
                            for(int i=0;i<rows.Count;i++){
                                if(i==1&&rows[i].All(x=>Regex.IsMatch(x.Trim(),@"^:?-+:?$")))continue;
                                Line("| "+string.Join(" | ",rows[i].Select(x=>Cell(x.Trim())))+" |");
                                if(i==0)Line("| "+string.Join(" | ",rows[0].Select(x=>"---"))+" |");
                            }
                            Line();
                        }else Line(Block(raw)+"\n");
                    }else if(b.type=="图片"){
                        try{
                            var bytes=Convert.FromBase64String(raw);var key="assets/"+Digest(bytes)+"."+ImageType(bytes);
                            Line("![蓝图图片]("+ImageName(key)+")\n");
                        }catch(Exception){Line("> 图片缺失 · "+Cell(b.id)+"\n");}
                    }else if(b.type=="链接"&&Uri.TryCreate(raw,UriKind.Absolute,out var uri)&&(uri.Scheme=="https"||uri.Scheme=="http")){
                        Line("<"+uri.AbsoluteUri.Replace(">","%3E")+">\n");
                    }else if(b.type=="Markdown"){
                        foreach(var row in raw.Split('\n')){
                            string s=row.TrimEnd('\r');
                            if(s.StartsWith("#"))Line("##### "+Cell(s.TrimStart('#',' ')));
                            else if(s.StartsWith("- "))Line("- "+Cell(s.Substring(2)));
                            else Line(Escape(s)+"  ");
                        }
                        Line();
                    }else Body(raw);
                }
                if(n.anchors.Count!=0){
                    Line("**来源基线**");Line();
                    foreach(var a in n.anchors){
                        var r=a.basis;
                        Line("- "+(a.detached?"已解除 · ":"")+Cell(r.Position)+"　"+Cell(r.name)+"　"+Cell(r.condition)+"　"+Cell(r.author)+"　"+Cell(r.date)+"  ");
                        Line("  "+Cell(r.platform)+"　"+Cell(r.keywords)+"　"+Cell(r.version));
                    }
                    Line();
                }
            }
            if(d.ai.questions.Count>0){Line("## 问题与回答");Line();}
            foreach(var q in d.ai.questions){
                var sheet=d.sheets.FirstOrDefault(s=>s.id==q.sheet);
                var place=sheet==null?null:CollabOps.Owner(d,sheet,q.target);
                Line("### "+Cell(q.title));Line();
                Line((place==null?Cell(q.location):NodeRef(d.Of(place)))+"　·　"+Cell(q.author)+"　·　"+Cell(q.state)+"　·　v"+q.answerVersion);Line();
                if(q.answer!="")Body("用户回答　"+q.answer);
                if(q.response!="")Body("处理记录　"+q.response);
            }
            if(d.ai.jobs.Count>0){Line("## 任务交接");Line();}
            foreach(var j in d.ai.jobs){
                Line("### "+Cell(j.title)+"　"+j.step+"/"+j.total);Line();
                Body(j.actor+" · "+j.state);Body(j.handoff);
            }
            return text.ToString();
        }
    }
}
