using System;
using System.Linq;
using System.IO;
using System.Globalization;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using VibeBlueprint.Source;

namespace VibeBlueprint.Managed {
    [Serializable] public class CodeSuggestion:Item {
        public string project="",version="",batch="",job="",actor="",anchor="",evidence="",code="",intent="",when="";
    }
    [Serializable] public class Rules {
        public int level;
        public string unit="",space="",definition="",confirmed="",approvedFormula="",date="";
    }
    [Serializable] class Preferences {public int level=2;}
    public static class Policy {
        public static readonly string[] Names={"继承","自由","标准","严格"};
        public static string Config=>Path.Combine(Shelf.DefaultRoot,"strictness.json");
        public static int Default {
            get {
                if(!File.Exists(Config))return 2;
                int value=JsonUtility.FromJson<Preferences>(File.ReadAllText(Config)).level;
                Item.Require(value>=1&&value<=3,"项目严格度无效");return value;
            }
            set{Item.Require(value>=1&&value<=3,"严格度非法");Shelf.WriteFile(Config,JsonUtility.ToJson(new Preferences{level=value},true));}
        }
        static int Resolve(Document d,Sheet c,Place p,int fallback,HashSet<string> visited){
            if(!visited.Add(c.id))return fallback;
            for(var q=p;q!=null;q=c.At(q.parent)){
                int val=d.Of(q).rules.level;
                if(val!=0){Item.Require(val>=1&&val<=3,"非法模块严格度");return val;}
            }
            var parentIds=d.nodes.Where(n=>n.child==c.id).Select(n=>n.id).ToList();
            var parents=from s in d.sheets from v in s.places where parentIds.Contains(v.node) select Resolve(d,s,v,fallback,new HashSet<string>(visited));
            return parents.DefaultIfEmpty(fallback).Max();
        }
        public static int Level(Document d,Node n){
            int fallback=Default;
            return (from s in d.sheets from p in s.places where p.node==n.id select Resolve(d,s,p,fallback,new HashSet<string>())).DefaultIfEmpty(n.rules.level==0?fallback:n.rules.level).Max();
        }
        public static string Equations(Node n)=>string.Join("\n",n.blocks.Where(b=>b.type=="公式").Select(b=>b.text.Trim()));
        public static string Fingerprint(Node n)=>SourceMap.Digest(Equations(n)+"|"+n.rules.unit+"|"+n.rules.space+"|"+n.rules.definition);
        public static string Missing(Node n){
            var list=new List<string>();
            if(string.IsNullOrWhiteSpace(n.rules.unit))list.Add("单位");
            if(string.IsNullOrWhiteSpace(n.rules.space))list.Add("坐标空间");
            if(string.IsNullOrWhiteSpace(Equations(n)))list.Add("关键公式");
            if(string.IsNullOrWhiteSpace(n.rules.definition))list.Add("数据定义");
            return string.Join("、",list);
        }
        public static void Confirm(Node n){
            Item.Require(Missing(n)=="","请补齐 "+Missing(n));
            if(n.rules.approvedFormula!=""&&n.rules.approvedFormula!=Equations(n))
                n.Add("文字","上次确认公式 · "+n.rules.date,n.rules.approvedFormula);
            n.rules.confirmed=Fingerprint(n);n.rules.approvedFormula=Equations(n);n.rules.date=CollabOps.Now();
        }
        public static void Allow(Document d,Node n,bool structure=false){
            Item.Require(n!=null&&n==d.Get(n.id),"当前蓝图没有该定义");
            var sites=from c in d.sheets from p in c.places where p.node==n.id select (c,p);
            Item.Require(sites.Any(),"对象已无有效摆放");
            foreach(var site in sites){
                CollabOps.EnsureUnlocked(d,site.c,site.p,"content");
                if(structure)CollabOps.EnsureUnlocked(d,site.c,site.p,"structure");
            }
            var ancestors=new HashSet<string>();
            void LockedParents(string sheet){
                if(!ancestors.Add(sheet))return;
                foreach(var owner in d.nodes.Where(o=>o.child==sheet)){
                    foreach(var c in d.sheets)foreach(var placement in c.places.Where(x=>x.node==owner.id)){
                        CollabOps.EnsureUnlocked(d,c,placement,"content");
                        if(structure)CollabOps.EnsureUnlocked(d,c,placement,"structure");
                        LockedParents(c.id);
                    }
                }
            }
            foreach(var site in sites)LockedParents(site.c.id);
            if(Level(d,n)==3){
                Item.Require(Missing(n)=="","STRICT_ASK 请先向用户提问并补齐 "+Missing(n));
                Item.Require(n.rules.confirmed==Fingerprint(n),"STRICT_FORMULA 请对照上次公式并重新确认设计");
            }
        }
        public static int Uses(Document d,Node n)=>d.sheets.Sum(c=>c.places.Count(p=>p.node==n.id));
    }
    public class Literal {
        public Part part;public NumberFact number;
        public string reason="",scope="",path="",title="";
        public double value,min,max;
        public int uses;
        public bool Auto=>reason=="";
        public static Literal Evaluate(SourceMap m,Document d,Node n,Anchor a){
            var result=new Literal();
            void Block(string text){result.reason+=(result.reason==""?"":"；")+text;}
            var diff=m.Compare(n,a);
            var p=diff.current;result.part=p;
            if(p==null){Block(diff.state);return result;}
            var f=m.File(p);result.path=f.path;result.title=p.name;
            var num=m.db.numbers.SingleOrDefault(x=>x.owner==p.id);result.number=num;
            if(num==null){Block("没有唯一静态数值声明");return result;}
            if(num.reason!="")Block(num.reason);
            if(f.outside||f.guid==""||f.issue!=""||p.condition!=""||p.issue!="")Block("来源不完整或受条件控制");
            if(m.db.folder!="Assets")Block("自动写回需要覆盖整个 Assets 的索引");
            if(diff.changed||diff.changedDesign||a.basis.version!=f.stamp)Block("蓝图或文件基线已变");
            if(Policy.Uses(d,n)!=1||n.anchors.Count(x=>!x.detached)!=1||m.Reverse(d,p).Count()!=1)Block("多处摆放或共享关联");
            bool cs=f.path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase);
            var use=m.incoming.TryGetValue(p.id,out var sites)?sites.Select(x=>m.Label(x.part)+" · L"+x.use.line).ToList():new List<string>();
            if(!cs){
                var id=new Regex(@"\b"+Regex.Escape(p.name)+@"\b");
                foreach(var file in m.db.files.Where(z=>!z.path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)))
                    foreach(Match hit in id.Matches(file.raw)){
                        if(file==f&&hit.Index>=p.start&&hit.Index<p.start+p.length)continue;
                        use.Add(file.path+" L"+(file.raw.Substring(0,hit.Index).Count(x=>x=='\n')+1));
                    }
            }
            result.scope=string.Join("\n",use);result.uses=use.Count;
            if(use.Count>1||use.Any(x=>!x.StartsWith(f.path+(cs?":":" "),StringComparison.Ordinal)))Block("多处使用或跨文件引用");
            if(m.db.parts.Count(x=>x.key==p.key&&x.kind==p.kind)>1)Block("多处声明");
            bool Parse(string s,out double v)=>double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out v)&&!double.IsInfinity(v)&&!double.IsNaN(v);
            if(!Parse(num.token.TrimEnd('f','F','u','U','d','D'),out result.value))Block("类型或常量表达式不支持");
            if(!Parse(num.min,out result.min)||!Parse(num.max,out result.max)||result.max<=result.min||result.value<result.min||result.value>result.max)Block("缺少有效的声明范围");
            if(!cs&&Regex.IsMatch(f.raw,@"(?m)^\s*#"))Block("Shader 条件或宏只允许预览");
            if(m.db.parts.Any(z=>z.file==p.file&&z.kind=="未知"))Block("本文件有未解决的语义诊断");
            try{Policy.Allow(d,n,true);}catch(Exception e){Block(e.Message);}
            if(Policy.Level(d,n)==3)Block("严格模块需逐次确认预览");
            return result;
        }
        public string Substitute(SourceMap m,double next){
            Item.Require(number!=null&&number.reason==""&&!double.IsNaN(next)&&!double.IsInfinity(next)&&next>=min&&next<=max&&min<max,"数值超出声明范围或表达式不唯一");
            bool integer=number.type=="int"||number.type=="uint";
            if(integer)Item.Require(next==Math.Truncate(next)&&next>=(number.type=="uint"?0:int.MinValue)&&next<=(number.type=="uint"?uint.MaxValue:(double)int.MaxValue),"需要范围内的整数");
            string token=number.token;
            string tail=char.IsLetter(token.Last())?token.Last().ToString():"";
            string val=integer?next.ToString("0",CultureInfo.InvariantCulture):number.type=="float"?((float)next).ToString("R",CultureInfo.InvariantCulture):next.ToString("R",CultureInfo.InvariantCulture);
            if(number.type=="float"&&tail==""&&path.EndsWith(".cs"))tail="f";
            if(!integer&&tail==""&&!val.Contains(".")&&!val.Contains("E"))val+=".0";
            string content=m.File(part).raw;
            Item.Require(content.Substring(number.start,number.length)==token,"字面量基线过期");
            return content.Substring(0,number.start)+val+tail+content.Substring(number.start+number.length);
        }
    }
}
