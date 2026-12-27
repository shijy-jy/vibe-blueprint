using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UIElements;

namespace VibeBlueprint
{
    public partial class VibeWindow
    {
        VisualElement Preview(Content b,bool compact){
            var box=Box("preview");
            string s=b.text??"";
            if(compact&&s.Length>800&&b.type!="图片")s=s.Substring(0,800);
            switch(b.type){
                case "公式":
                    box.AddToClassList("math");
                    box.Add(Formula(s,15));
                    break;
                case "表格":
                    int row=0;
                    var lines=s.Replace("\r","").Trim().Split('\n');
                    foreach(var line in lines.Take(compact?8:150)){
                        if(Regex.IsMatch(line,@"^[\s:\-\|]+$"))continue;
                        var r=Box("tableLine");box.Add(r);if(row==0)r.AddToClassList("tableHeading");
                        foreach(string cell in line.Trim().Trim('|').Split('|').Take(12)){
                            var label=L(cell.Trim(),"cell",!compact);label.tooltip=cell.Trim();r.Add(label);
                        }
                        row++;
                    }
                    break;
                case "图片":
                    try{
                        var key=b.id+":"+s.GetHashCode();
                        if(!textures.TryGetValue(key,out Texture2D t)){
                            var data=Convert.FromBase64String(s);t=new Texture2D(2,2){hideFlags=HideFlags.HideAndDontSave};
                            if(!t.LoadImage(data,true)){DestroyImmediate(t);throw new InvalidDataException();}
                            textures[key]=t;
                        }
                        var pic=new Image{image=t,scaleMode=ScaleMode.ScaleToFit};
                        pic.style.height=compact?90:185;box.Add(pic);
                    }catch{box.Add(L("图片无法预览，请重新选择。","warning",true));}
                    break;
                case "Markdown":
                    foreach(var line in s.Replace("\r","").Split('\n').Take(compact?3:200)){
                        bool h=line.StartsWith("#");string text=h?line.TrimStart('#',' '):line;
                        if(text.StartsWith("- "))text="• "+text.Substring(2);
                        text=text.Replace("<","‹").Replace(">","›");
                        text=Regex.Replace(text,@"\*\*([^\*]+)\*\*","<b>$1</b>");
                        text=Regex.Replace(text,@"`([^`]+)`","<color=#79d5c6>$1</color>");
                        var l=L(text,h?"mdTitle":"body",true);l.enableRichText=true;box.Add(l);
                    }
                    break;
                case "链接":
                    if(!compact&&Uri.TryCreate(s,UriKind.Absolute,out var u)&&(u.Scheme=="https"||u.Scheme=="http"))
                        box.Add(B("打开网页  ↗   "+u.Host,()=>Application.OpenURL(u.AbsoluteUri),"action",s));
                    box.Add(L(s,"accent",true));break;
                default:
                    box.Add(L(s,b.type=="代码"?"codeBlock":"body",true));break;
            }
            return box;
        }
        static string Atom(string text,ref int i){
            if(i>=text.Length)return "";
            int start=i;
            if(text[i]!='{'){i++;return text[start].ToString();}
            int depth=1;i++;
            while(i<text.Length&&depth>0){if(text[i]=='{')depth++;if(text[i]=='}')depth--;i++;}
            return depth==0?text.Substring(start+1,i-start-2):text.Substring(start);
        }
        static VisualElement Formula(string raw,int size,int depth=0){
            if(depth>6||raw.Length>1024)return L(raw,"accent",true);
            var r=Box("formulaLine");string s=raw;
            foreach(string item in new[]{"alpha α","beta β","gamma γ","rho ρ","sigma σ","tau τ","theta θ","pi π","Delta Δ","mu μ","lambda λ","omega ω","cdot ·","times ×","leq ≤","geq ≥","infty ∞","exp exp","cos cos","sin sin","sqrt √","int ∫"})
            {var parts=item.Split(' ');s=s.Replace("\\"+parts[0],parts[1]);}
            var plain=new StringBuilder();
            Action emit=()=>{
                if(plain.Length==0)return;var label=L(plain.ToString(),"mathText",true);
                label.style.fontSize=size;r.Add(label);plain.Clear();
            };
            int i=0;
            while(i<s.Length){
                if(s[i]=='\\'&&s.Substring(i).StartsWith(@"\frac",StringComparison.Ordinal)){
                    emit();i+=5;var top=Atom(s,ref i);var bottom=Atom(s,ref i);
                    var f=Box("fraction");
                    var numer=Formula(top,Math.Max(10,size-1),depth+1);numer.AddToClassList("numerator");f.Add(numer);
                    f.Add(Formula(bottom,Math.Max(10,size-1),depth+1));r.Add(f);
                }else if(s[i]=='^'||s[i]=='_'){
                    emit();bool up=s[i++]=='^';
                    var exponent=Formula(Atom(s,ref i),Math.Max(10,size-4),depth+1);
                    if(up)exponent.style.marginBottom=9;else exponent.style.marginTop=9;r.Add(exponent);
                }else plain.Append(s[i++]);
            }
            emit();return r;
        }
    }
}
