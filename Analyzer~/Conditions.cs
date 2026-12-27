using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace VibeBlueprint.Source
{
    internal partial class Indexer {
        // +1 proven, -1 excluded, 0 not enough information. A missing keyword is not assumed false.
        sealed class Conditions {
            sealed class Frame { public string previous="",current="";public int any,now; }
            readonly Stack<Frame> frames=new();
            readonly Dictionary<string,string> macros=new();
            readonly string input;
            public string Label=>string.Join(" && ",frames.Reverse().Select(x=>x.current));
            public int State=>frames.Any(x=>x.now<0)?-1:frames.Any(x=>x.now==0)?0:1;
            public int Depth=>frames.Count;
            public Conditions(string hints){input=hints;Reset();}
            public void Reset(){
                frames.Clear();macros.Clear();
                foreach(var k in Regex.Split(input.Trim(),@"[\s,;，]+").Where(x=>x!="")){
                    var pair=k.TrimStart('-').Split('=');
                    macros[pair[0]]=k.StartsWith("-")?null:pair.Length>1?pair[1]:"1";
                }
            }
            public int Eval(string exp,int level=0) {
                if(level>32)return 0;
                string s=exp.Trim();int depth=0,or=-1,and=-1,comp=-1;
                for(int i=0;i<s.Length;i++) {
                    if(s[i]=='(')depth++;
                    if(s[i]==')')depth--;
                    if(depth<0)return 0;
                    if(depth!=0||i+1>=s.Length)continue;
                    if(s[i]=='|'&&s[i+1]=='|')or=i;
                    if(s[i]=='&'&&s[i+1]=='&')and=i;
                    if((s[i]=='='||s[i]=='!')&&s[i+1]=='=')comp=i;
                }
                if(depth!=0||s=="")return 0;
                int a=or>=0?or:and;
                if(a>=0) {
                    int x=Eval(s.Substring(0,a),level+1),y=Eval(s.Substring(a+2),level+1);
                    return or>=0?Math.Max(x,y):Math.Min(x,y);
                }
                if(comp>=0){
                    bool Number(string value,out int n){
                        value=value.Trim();
                        if(macros.TryGetValue(value,out var sub))value=sub??"0";
                        return int.TryParse(value,out n);
                    }
                    if(Number(s.Substring(0,comp),out int x)&&Number(s.Substring(comp+2),out int y))return (x==y)==(s[comp]=='=')?1:-1;
                    return 0;
                }
                if(s[0]=='!' )return -Eval(s.Substring(1),level+1);
                if(s[0]=='('&&s.EndsWith(")"))return Eval(s.Substring(1,s.Length-2),level+1);
                var m=Regex.Match(s,@"^defined(?:\s*\(\s*(\w+)\s*\)|\s+(\w+))$");
                if(m.Success)return macros.TryGetValue(m.Groups[1].Value+m.Groups[2].Value,out var v)?v==null?-1:1:0;
                if(int.TryParse(s,out int value))return value==0?-1:1;
                return macros.TryGetValue(s,out var sub)?sub==null?-1:Eval(sub,level+1):0;
            }
            public bool Step(string cmd,string expr) {
                if(cmd=="ifdef")expr="defined("+expr+")";
                if(cmd=="ifndef")expr="!defined("+expr+")";
                if(cmd=="if"||cmd=="ifdef"||cmd=="ifndef"){
                    int value=Eval(expr);
                    frames.Push(new Frame{previous="("+expr+")",current="("+expr+")",any=value,now=value});
                }else if(cmd=="endif"){
                    if(frames.Count==0)return false;
                    frames.Pop();
                }else if(cmd=="elif"||cmd=="else"){
                    if(frames.Count==0)return false;
                    var top=frames.Peek();
                    int test=cmd=="else"?1:Eval(expr);
                    top.current="!("+top.previous+")"+(cmd=="else"?"":" && ("+expr+")");
                    top.now=Math.Min(-top.any,test);top.any=Math.Max(top.any,test);
                    top.previous+=" || ("+expr+")";
                }else if((cmd=="define"||cmd=="undef")&&State>=0){
                    var m=Regex.Match(expr,@"^(\w+)(.*)$");
                    string name=m.Groups[1].Value,val=m.Groups[2].Value.Trim();
                    if(State==0)macros.Remove(name);else macros[name]=cmd=="undef"?null:val==""?"1":val;
                }
                return true;
            }
        }
    }
}
