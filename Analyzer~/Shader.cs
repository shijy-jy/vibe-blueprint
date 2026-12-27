using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace VibeBlueprint.Source
{
    internal partial class Indexer {
        sealed class Token {
            public string text,guard,pass,block;public int a,b,state;
            public int pair=-1;
        }
        static readonly Regex tokenPattern=new(@"//[^\r\n]*|/\*[\s\S]*?(?:\*/|\z)|""(?:\\.|[^""\\])*""|#(?:\\\r?\n|[^\r\n])*|[A-Za-z_]\w*|\d+(?:\.\d*)?|[^\s]",RegexOptions.Compiled);
        static readonly Regex identifier=new(@"^[A-Za-z_]\w*$");
        static readonly HashSet<string> nonCalls=new("if while do switch for return register packoffset sizeof defined numthreads unroll loop branch flatten".Split(' '));
        readonly Dictionary<int,int> active=new();
        readonly Dictionary<int,string> blockOf=new();
        
        readonly Dictionary<int,int> argc=new();
        readonly Dictionary<Use,int> callArgs=new();
        readonly Dictionary<Use,int> useState=new();
        readonly Dictionary<Use,string> includeBlock=new();
        readonly Dictionary<int,List<Use>> includes=new();
        readonly Dictionary<int,List<Part>> programs=new();
        
        string Include(int f,string rel) {
            if(string.IsNullOrWhiteSpace(rel)||rel.Contains(':')||Path.IsPathRooted(rel))return "";
            rel=Norm(rel);
            var source=db.files[f].path;
            var paths=new List<string>();
            if(rel.StartsWith("Assets/")||rel.StartsWith("Packages/"))paths.Add(rel);
            else {
                paths.Add(Norm(Path.Combine(Path.GetDirectoryName(source)??"",rel)));
                paths.Add("Builtin/"+rel);
            }
            foreach(string input in paths){
                var items=new List<string>();
                foreach(var s in input.Split('/')){
                    if(s==".."&&items.Count>0)items.RemoveAt(items.Count-1);
                    else if(s!="."&&s!="")items.Add(s);
                }
                string path=string.Join("/",items);
                if(byPath.ContainsKey(path))return path;
                if(inventory.TryGetValue(path,out var unit)){Read(unit,true);return path;}
                Unit root=req.packages.FirstOrDefault(x=>path.StartsWith(x.path+"/",StringComparison.OrdinalIgnoreCase));
                if(root!=null||path.StartsWith("Builtin/")){
                    string disk=root!=null?Path.Combine(root.disk,path.Substring(root.path.Length+1)):Path.Combine(req.builtin,path.Substring(8));
                    if(ext.IsMatch(path)&&!CS(path)&&File.Exists(disk)){Read(new Unit{disk=disk,path=path},true);return path;}
                }
            }
            return "";
        }
        void Shader(int f) {
            var file=db.files[f];string src=file.raw;
            var fp=db.parts[members[f][0]];
            bool shader=file.path.EndsWith(".shader",StringComparison.OrdinalIgnoreCase);
            string hints=req.keywords;
            var guard=Regex.Match(src,@"\A(?:\s|//[^\r\n]*|/\*[\s\S]*?\*/)*#\s*ifndef\s+(\w+)\s*#\s*define\s+\1\b");
            if(!shader&&guard.Success&&Regex.IsMatch(src,@"#\s*endif[^\r\n]*\s*\z")&&!Regex.IsMatch(hints,@"\b"+guard.Groups[1].Value+@"\b")){
                hints+=" -"+guard.Groups[1].Value;
                fp.signature+=" · 首次包含假设 "+guard.Groups[1].Value+" 未定义";
            }
            var lines=new Conditions(hints);var t=new List<Token>();
            string pass="",block=shader?"":"shared";
            int sub=0,pi=0,bi=0;
            var stack=new Stack<int>();includes[f]=new();programs[f]=new();
            var entries=new List<(Part p,string stage,string name)>();
            var words=new HashSet<string>();
            
            Part Mark(Part p,Token a){
                p.pass=a.pass;p.condition=a.guard;active[p.id]=a.state;blockOf[p.id]=a.block;
                if(a.state==0)p.issue="宏条件未知，需指定配置";
                else if(a.state<0)p.issue="当前条件未启用";
                return p;
            }
            foreach(Match m in tokenPattern.Matches(src)){
                string s=m.Value;
                if(s.StartsWith("//")||s.StartsWith("/*"))continue;
                int i=t.Count;
                if(shader&&block==""){
                    if(s=="SubShader"){sub++;pi=0;}
                    if(s=="Pass")pass="SubShader "+sub+" / Pass "+(++pi);
                    if(s.StartsWith("\"")&&i>0&&t[i-1].text=="Name"&&pass!="")pass+=" · "+s.Trim('"');
                    if(s=="HLSLPROGRAM"||s=="CGPROGRAM")block="program"+(++bi);
                    if(s=="HLSLINCLUDE"||s=="CGINCLUDE"){block="shared";pass="";}
                }
                var k=new Token{text=s,a=m.Index,b=m.Index+m.Length,guard=lines.Label,state=lines.State,pass=pass,block=block};
                if(s[0]=='#'){
                    string str=Regex.Replace(s.Replace("\\\r\n"," ").Replace("\\\n"," "),@"//.*|/\*.*?\*/","").Trim();
                    var dir=Regex.Match(str,@"^#\s*(\w+)\s*(.*)$");
                    string op=dir.Groups[1].Value,tail=dir.Groups[2].Value.Trim();
                    string name=Regex.Match(tail,@"^\w+").Value;
                    if(op=="include"||op=="include_with_pragmas"){
                        var literal=Regex.Match(tail,@"^[""<]([^"">]+)["">]");
                        string inc=literal.Success?literal.Groups[1].Value:tail;
                        var u=Link(fp,k.a,s.Length,inc,"Include",k.guard);
                        includes[f].Add(u);includeBlock[u]=block;useState[u]=k.state;
                        string path=literal.Success?Include(f,inc):"";
                        if(path=="")u.reason=literal.Success?"未知 · Include 缺失或未安装包":"未知 · Include 参数由宏生成";
                        else {
                            int dest=byPath[path];
                            u.ids.Add(members[dest][0]);u.info=path;u.certain=k.state==1;
                            if(!u.certain)u.reason=k.state<0?"条件未启用":"条件未知";
                            if(k.state>=0&&!deps[f].Contains(dest)){deps[f].Add(dest);reverse[dest].Add(f);}
                        }
                        var p=Mark(Add(f,k.a,k.b,"Include",inc,op+" "+inc,str),k);
                        p.links.Add(u);if(path=="")p.issue=u.reason;
                    }else if(op=="pragma"){
                        string[] args=Regex.Split(tail,@"\s+");
                        if(args.Length>1&&new[]{"kernel","vertex","fragment","geometry","hull","domain","raytracing","surface"}.Contains(args[0])){
                            var p=Mark(Add(f,k.a,k.b,args[0]=="kernel"?"Kernel":"入口",args[1],args[0]+" "+args[1],str),k);
                            entries.Add((p,args[0],args[1]));
                            p.stage=args[0]=="kernel"?"Compute":char.ToUpper(args[0][0])+args[0].Substring(1);
                            programs[f].Add(p);
                        }else{
                            if(name.StartsWith("multi_compile")||name.StartsWith("shader_feature"))words.UnionWith(args.Skip(1));
                            Mark(Add(f,k.a,k.b,"关键字",tail,"pragma "+tail,str),k);
                        }
                    }else {
                        var p=Mark(Add(f,k.a,k.b,"宏",op=="define"||op=="undef"?name:str,op+" "+name,str),k);
                        if(!lines.Step(op,tail))p.issue="未知 · 条件指令不成对";
                    }
                    continue;
                }
                t.Add(k);
                if(s=="("||s=="{"||s=="[")stack.Push(i);
                if(s==")"||s=="}"||s=="]"){
                    if(stack.Count==0){fp.issue+=" · 定界符不完整";continue;}
                    int a=stack.Pop();t[a].pair=i;k.pair=a;
                    if(t[a].text+s!="()"&&t[a].text+s!="{}"&&t[a].text+s!="[]")fp.issue+=" · 分支定界符待核对";
                    if(shader&&t[a].text=="{"&&a>0&&t[a-1].text=="Pass"){
                        var p=Mark(Add(f,t[a-1].a,k.b,"Pass",pass,"pass "+pass),k);p.pass=pass;pass="";
                    }
                }
                if(s=="ENDHLSL"||s=="ENDCG"){
                    int a=t.FindLastIndex(x=>x.text=="HLSLPROGRAM"||x.text=="CGPROGRAM"||x.text=="HLSLINCLUDE"||x.text=="CGINCLUDE");
                    if(a>=0)Mark(Add(f,t[a].a,k.b,"程序块",t[a].text,"program "+block),t[a]);
                    if(lines.Depth!=0)fp.issue+=" · 程序块条件未闭合";
                    lines.Reset();block="";
                }
            }
            if(stack.Count>0||lines.Depth!=0)fp.issue+=" · 条件或定界符未闭合";
            string At(int n)=>n<0||n>=t.Count?"":t[n].text;
            string Span(int a,int b)=>src.Substring(t[a].a,t[b].b-t[a].a);
            int Count(int a,int b) {
                int count=b==a+1||b==a+2&&At(a+1)=="void"?0:1;
                for(int j=a+1;j<b;j++){
                    if(t[j].pair>j&&t[j].pair<b)j=t[j].pair;
                    else if(At(j)==",")count++;
                }
                return count;
            }
            for(int i=0;i<t.Count;i++){
                var k=t[i];if(k.block==""||!identifier.IsMatch(k.text))continue;
                if((k.text=="struct"||k.text=="cbuffer")&&At(i+2)=="{"&&t[i+2].pair>0){
                    int end=t[i+2].pair;
                    Mark(Add(f,k.a,t[end].b,k.text=="struct"?"结构体":"资源",At(i+1),k.text+" "+At(i+1),Span(i,i+1)),k);
                    i=end;continue;
                }
                if(Regex.IsMatch(k.text,@"^(?:RW|Append|Consume)?(?:StructuredBuffer|Buffer|ByteAddressBuffer|Texture\w*|SamplerState|sampler\w*)$")){
                    int j=i+1;if(At(j)=="<"){while(j<t.Count&&At(j)!=">"&&At(j)!=";")j++;j++;}
                    if(identifier.IsMatch(At(j))&&At(j+1)!="("){
                        int end=j;while(end+1<t.Count&&end-j<14&&At(end)!=";"&&At(end)!="{")end++;
                        if(At(end)==";")Mark(Add(f,k.a,t[end].b,"资源",At(j),k.text+" "+At(j),Span(i,j)),k);
                    }
                }
                if(At(i+1)!="("||t[i+1].pair<=i||!identifier.IsMatch(At(i-1))||nonCalls.Contains(k.text))continue;
                int close=t[i+1].pair,next=close+1;
                if(At(next)==":")next+=2;
                if(At(next)!="{"||t[next].pair<next)continue;
                int last=t[next].pair;int start=i-1;
                while(start>0&&new[]{"static","precise","inline","const"}.Contains(At(start-1)))start--;
                string signature=Span(start,close);
                var def=Mark(Add(f,t[start].a,t[last].b,"函数",k.text,Regex.Replace(signature,@"\s+",""),signature),k);
                if(At(start-1)=="]"&&t[start-1].pair>=0&&At(t[start-1].pair+1)=="numthreads"){
                    def.threads=Span(t[start-1].pair+1,start-2);def.stage="Compute";
                }
                argc[def.id]=Count(i+1,close);
                for(int j=next+1;j<last;j++) {
                    var x=t[j];
                    if(!identifier.IsMatch(x.text)||nonCalls.Contains(x.text))continue;
                    if(At(j+1)=="("&&t[j+1].pair>j&&At(j-1)!="."&&!Regex.IsMatch(x.text,@"^(bool|u?int|half|fixed|float|double)\d?(x\d)?$")){
                        int end=t[j+1].pair;
                        var u=Link(def,x.a,t[end].b-x.a,x.text,"调用",x.guard);
                        callArgs[u]=Count(j+1,end);useState[u]=x.state;
                    }else if(At(j+1)=="["&&t[j+1].pair>0){
                        int b=t[j+1].pair+1;
                        while(At(b)==".")b+=2;
                        var u=Link(def,x.a,t[b-1].b-x.a,x.text,At(b)=="="&&At(b+1)!="="?"写":"读",x.guard);
                        useState[u]=x.state;
                    }
                }
                i=last;
            }
            ShaderDetails(f,t);
            foreach(var e in entries){
                var u=Link(e.p,e.p.start,e.p.length,e.name,"入口",e.p.condition);
                u.stage=e.p.stage;useState[u]=active[e.p.id];
            }
            fp.context=string.Join(" · ",words);
            if(!members[f].Skip(1).Any()&&src.Trim()!="")fp.issue+=" 未支持的语法或空声明，保留原文";
        }
    }
}
