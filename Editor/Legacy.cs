using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Text;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Seq=System.Collections.Generic.List<object>;

namespace VibeBlueprint
{
    // Read only data, never HTML or script. Both older formats are imported into a new document.
    public static class Legacy
    {
        sealed class Reader
        {
            readonly string src;int i;
            public Reader(string text){src=text;}
            char Peek(){while(i<src.Length&&char.IsWhiteSpace(src[i]))i++;return i<src.Length?src[i]:'\0';}
            void Eat(char ch){Item.Require(Peek()==ch,"不是有效的 JSON。");i++;}
            string Str(){
                Eat('"');var s=new StringBuilder();
                while(i<src.Length){
                    var ch=src[i++];if(ch=='"')return s.ToString();
                    if(ch=='\\'){
                        ch=src[i++];
                        if(ch=='u'){s.Append((char)Convert.ToInt32(src.Substring(i,4),16));i+=4;continue;}
                        int k="\"\\/bfnrt".IndexOf(ch);
                        Item.Require(k>=0,"JSON 转义无效");ch="\"\\/\b\f\n\r\t"[k];
                    }s.Append(ch);
                }
                throw new InvalidDataException("JSON 字符串不完整。");
            }
            public object Read(int depth=0){
                Item.Require(depth<64,"嵌套过深");
                switch(Peek()){
                    case '{':
                        i++;var m=new Map();
                        if(Peek()!='}')while(true){var key=Str();Eat(':');m.Add(key,Read(depth+1));if(Peek()!=',')break;i++;}
                        Eat('}');return m;
                    case '[':
                        i++;var a=new Seq();if(Peek()!=']')while(true){a.Add(Read(depth+1));if(Peek()!=',')break;i++;}
                        Eat(']');return a;
                    case '"':return Str();
                    default:
                        int start=i;while(i<src.Length&&",]} \t\n\r".IndexOf(src[i])<0)i++;
                        var token=src.Substring(start,i-start);
                        Item.Require(token=="true"||token=="false"||token=="null"||double.TryParse(token,NumberStyles.Float,CultureInfo.InvariantCulture,out _),"JSON 值无效。");
                        return token;
                }
            }
        }
        static string S(Map m,string k,string def="")=>m.TryGetValue(k,out var v)&&v is string s?s:def;
        static Seq A(Map m,string k)=>m.TryGetValue(k,out var v)&&v is Seq a?a:new Seq();
        static float F(object o,float def=0)=>float.TryParse(o?.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var x)?x:def;
        public static Document Import(string json){
            var m=new Reader(json).Read() as Map;
            Item.Require(m!=null,"请选择蓝图 JSON 文件。");
            if(m.ContainsKey("format"))return Document.Parse(json);
            bool old=m.TryGetValue("canvases",out var pages)&&pages is Map;
            Item.Require(old||(m.ContainsKey("nodes")&&m.ContainsKey("edges")),"不支持的蓝图格式。");
            var d=new Document{title=S(m,"title",S(m,"name","旧蓝图"))};
            int skipped=0;
            foreach(var pair in old?(Map)pages:new Map{{"示例",m}}){
                var sheet=(Map)pair.Value;var page=d.Page(S(sheet,"label",pair.Key));var byId=new Dictionary<string,Place>();
                int index=0;
                foreach(Map a in A(sheet,"nodes")){
                    var kind=S(a,"kind");
                    var n=new Node{name=S(a,"cn",S(a,"name",S(a,"title","节点"))),symbol=S(a,"en",S(a,"title")),kind=kind=="function"?"函数":kind=="variable"?"变量":"功能",summary=S(a,"text",S(a,"description"))};
                    foreach(var k in new[]{"math","why","code","notes","codeRef","status","note"})if(S(a,k)!="")n.Add(k=="math"?"公式":k=="code"?"代码":"文字","旧资料 · "+k,S(a,k));
                    var xy=A(a,"p0");if(xy.Count<2)xy=A(a,"pos");
                    var p=d.Add(n,xy.Count>=2?F(xy[0]):F(S(a,"x")),xy.Count>=2?F(xy[1]):F(S(a,"y")));
                    var id=old?S(a,"id"):index.ToString();index++;byId.Add(id,p);
                    if(old){
                        foreach(var t in new[]{"ins","outs"})foreach(var item in A(a,t)){
                            var ar=item as Seq;n.AddPort(t=="outs",ar!=null?(string)ar[0]:item.ToString(),ar?.Count>1?ar[1].ToString():"");
                        }
                    }else{n.AddPort(false,"输入");n.AddPort(true,"输出");}
                }
                foreach(var v in A(sheet,"edges")){
                    var edge=v as Map;var ar=v as Seq;
                    string a=old?(string)ar[0]:S(edge,"a"),b=old?(string)ar[2]:S(edge,"b");
                    if(!byId.TryGetValue(a,out var x)||!byId.TryGetValue(b,out var y)){skipped++;continue;}
                    var outs=d.Of(x).ports.Where(p=>p.output&&(!old||p.name==(string)ar[1])).ToList();
                    var ins=d.Of(y).ports.Where(p=>!p.output&&(!old||p.name==(string)ar[3])).ToList();
                    if(outs.Count!=1||ins.Count!=1||x==y){skipped++;continue;}
                    var w=page.Connect(x,outs[0],y,ins[0],old?"数据":"自由",old?"":S(edge,"text"));
                    if(!old)w.note=S(edge,"note");
                }
            }
            d.migration="已导入 "+d.nodes.Count+" 个节点，"+d.sheets.Sum(c=>c.wires.Count)+" 条连线。未匹配 "+skipped+" 条。旧端口按名称匹配，网页原型连线按自由关系导入。旧分组、图片、引导、审核与多视图布局未迁移。请保留原件。";
            d.Validate();return d;
        }
    }
}
