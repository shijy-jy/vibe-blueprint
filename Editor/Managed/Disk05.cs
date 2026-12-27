using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using VibeBlueprint.Source;
using static VibeBlueprint.Item;

namespace VibeBlueprint.Managed {
    // Session capabilities are deliberately absent from documents, SessionState and the bridge.
    public sealed class WriteScope {
        readonly string project=SourceAccess.Project;
        readonly string branch=Branch();
        internal static string Branch(){
            var dir=Path.GetFullPath(".");
            while(!string.IsNullOrEmpty(dir)){
                var git=Path.Combine(dir,".git");
                if(File.Exists(git)){
                    string pointer=File.ReadAllText(git).Trim();
                    Require(pointer.StartsWith("gitdir: "),"无法识别当前工作树");
                    git=Path.GetFullPath(Path.Combine(dir,pointer.Substring(8)));
                }
                if(Directory.Exists(git))return SourceMap.Digest(git+"|"+File.ReadAllText(Path.Combine(git,"HEAD")).Trim());
                dir=Path.GetDirectoryName(dir);
            }
            return "local";
        }
        public readonly string folder;
        bool closed;
        public WriteScope(string folder,string confirmedCopy){
            Require(Path.GetFullPath(".").TrimEnd('\\','/')==confirmedCopy,"需要重新确认当前副本的绝对路径");
            Require(folder.StartsWith("Assets/",StringComparison.Ordinal)&&Directory.Exists(folder),"仅开放已存在的 Assets 子目录");
            Files.Check(folder);this.folder=folder;
        }
        public void Check(string file){
            Require(branch==Branch()&&project==SourceAccess.Project&&!closed&&!EditorApplication.isPlayingOrWillChangePlaymode&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating,"授权已失效，或 Unity 正在导入、编译、运行");
            Require(file.StartsWith(folder+"/",StringComparison.Ordinal)&&Scan.Supported(file),"超出本次授权范围 "+file);
            Files.Check(file);
            Require(Directory.Exists(Path.GetDirectoryName(file))&&!Directory.Exists(file),"只支持已有目录中的源文件");
            Require(!Regex.IsMatch(file,@"(?i)(\.g(\.i)?\.|\.designer\.|\.generated\.|/generated/|/obj/|/bin/|/packages/|/streamingassets/|/plugins/.*generated/)"),"生成文件只读");
            Files.Check(file+".meta");
        }
        public void Close(){closed=true;}
    }

    internal static class Files {
        public const string None="-";
        internal static void Check(string path){
            Require(!string.IsNullOrEmpty(path)&&!Path.IsPathRooted(path)&&!path.Contains("\\")&&!path.Contains(":"),"仅可使用工程相对路径");
            string sub="";
            foreach(string name in path.Split('/')){
                Require(name!=""&&!name.StartsWith(".")&&name.Trim()==name&&!name.EndsWith(".")&&name.IndexOfAny(Path.GetInvalidFileNameChars())<0&&!Regex.IsMatch(name,@"(?i)^(con|prn|aux|nul|lpt\d|com\d)(\.|$)"),"非法路径 "+name);
                sub=Path.Combine(sub,name);
                try{Require((File.GetAttributes(sub)&FileAttributes.ReparsePoint)==0,"拒绝链接和联接点 "+sub);}
                catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
            }
        }
        public static string Board(string id)=>"VibeBlueprint/Boards/"+Guid.ParseExact(id,"N").ToString("N")+".json";
        public static string State(string path)=>File.Exists(path)?SourceMap.Stamp(path):None;
        public static void Writable(string path){
            Check(path);
            if(File.Exists(path))Require((File.GetAttributes(path)&FileAttributes.ReadOnly)==0,path+" 为只读");
        }
        public static string Eol(string text){
            var rows=Regex.Matches(text,@"\r\n|\r|\n").Cast<Match>().Select(m=>m.Value).Distinct().Take(2).ToList();
            return rows.Count==0?"无换行":rows.Count==2?"混合":rows[0]=="\r\n"?"CRLF":rows[0]=="\n"?"LF":"CR";
        }
        public static Encoding Codec(byte[] bytes){
            if(bytes.Take(3).SequenceEqual(new byte[]{239,187,191}))return new UTF8Encoding(true,true);
            if(bytes.Take(2).SequenceEqual(new byte[]{255,254}))return new UnicodeEncoding(false,true,true);
            if(bytes.Take(2).SequenceEqual(new byte[]{254,255}))return new UnicodeEncoding(true,true,true);
            return new UTF8Encoding(false,true);
        }
        public static string Read(byte[] bytes){
            var enc=Codec(bytes);int start=enc.GetPreamble().Length;
            string text=enc.GetString(bytes,start,bytes.Length-start);
            Require(!text.Contains("\0")&&Encode(bytes,text).SequenceEqual(bytes),"编码不能无损往返");
            return text;
        }
        public static byte[] Encode(byte[] before,string value){
            var enc=Codec(before);return enc.GetPreamble().Concat(enc.GetBytes(value)).ToArray();
        }
        public static void Save(string path,byte[] data){
            using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(data,0,data.Length);f.Flush(true);}
        }
        public static void Install(string path,string expected,string snapshot,string target,string directory){
            Writable(path);
            if(expected==target){Require(State(path)==expected,"基线已变 "+path);return;}
            string race=directory+"/held-"+Key()+".bin";
            string tmp=path+"."+Key()+".tmp";
            try{
                if(target!=None){
                    Require(State(snapshot)==target,"备份校验失败 "+snapshot);
                    Save(tmp,File.ReadAllBytes(snapshot));
                    Require(State(tmp)==target,"暂存失败 "+path);
                }
                Require(State(path)==expected,"外部修改 "+path);
                if(expected==None)File.Move(tmp,path);
                else{
                    if(target==None)File.Move(path,race);else File.Replace(tmp,path,race);
                    if(State(race)!=expected){
                        if(State(path)==target){
                            if(target==None)File.Move(race,path);
                            else File.Replace(race,path,directory+"/race-"+Key()+".bin");
                        }
                        throw new IOException("检测到并发写入。保留现状和抢占备份 "+path);
                    }
                }
                Require(State(path)==target,"写入后发生变化 "+path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
    }
}
