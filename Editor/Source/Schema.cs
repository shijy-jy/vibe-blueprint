using System;
using System.Collections.Generic;

namespace VibeBlueprint.Source
{
    // Plain UTF-16 offsets index the unmodified, BOM-decoded text. Only cache IDs use positions.
    [Serializable] public class Unit {
        public string path="",disk="",guid="";
    }
    [Serializable] public class CompilationGroup {
        public string name="",options="";
        public string[] files,refs,symbols;
    }
    [Serializable] public class IndexRequest {
        public string root="",platform="",folder="Assets",keywords="",builtin="",ticket="";
        public List<Unit> units=new List<Unit>();
        public List<Unit> packages=new List<Unit>();
        public List<CompilationGroup> groups=new List<CompilationGroup>();
    }
    [Serializable] public class Catalog {
        public string folder="",platform="",keywords="",ticket="",date="";
        public List<SourceFile> files=new List<SourceFile>();
        public List<Part> parts=new List<Part>();
        public List<BindingFact> bindings=new List<BindingFact>();
        public List<NumberFact> numbers=new List<NumberFact>();
        public List<MemberFact> fields=new List<MemberFact>();
        public List<string> warnings=new List<string>();
    }
    [Serializable] public class SourceFile {
        public string path="",guid="",stamp="",encoding="",raw="",issue="",group="",scope="",dependencies="";
        public bool outside;
        public long ticks,bytes;
    }
    [Serializable] public class Use {
        public string name="",kind="",condition="",key="",info="",reason="",stage="",context="";
        public int start,line,length;
        public List<int> ids=new List<int>();
        public bool certain;
    }
    [Serializable] public class BindingFact {
        public int host,site,line,created,upload,kernelLine,stride=-1,dispatch,readback,propertyLine;
        public string op="",target="",shader="",kernel="",resource="",property="",argument="",variable="",identity="",source="",reason="",usage="",cpu="",assembly="",scope="",variant="";
    }
    [Serializable] public class NumberFact {
        public int owner,start,length;
        public string token="",type="",reason="",min="",max="";
    }
    [Serializable] public class MemberFact {
        public int owner,start,line;
        public string type="",name="",qualifier="";
    }
    [Serializable] public class Part {
        public int id,file,start,length,line,column,last;
        public string name="",kind="",key="",signature="",condition="",pass="",stage="",context="",issue="",threads="",hash="",dependency="";
        public List<Use> links=new List<Use>();
    }
}
