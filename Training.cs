using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NovelForge {
    public class StyleExample {
        public string Source {get;set;}
        public string Instruction {get;set;}
        public string Text {get;set;}
    }
    public class TrainingVersion {
        public string Id {get;set;}
        public string Name {get;set;}
        public string Parent {get;set;}
        public string BaseRevision {get;set;}
        public int Samples {get;set;}
        public int Steps {get;set;}
        public string DataHash {get;set;}
        public int ChangedWeights {get;set;}
        public double LastLoss {get;set;}
        public double? ValidationBefore {get;set;}
        public double? ValidationAfter {get;set;}
        public override string ToString(){return Name;}
    }
    public class TrainerRuntime {
        public string Python {get;set;}
        public string Packages {get;set;}
        public string Model {get;set;}
        public string Revision {get;set;}
        public int Threads {get;set;}
    }
    public class LocalReply {
        public string Text {get;set;}
        public string Baseline {get;set;}
    }
    public sealed class Training {
        public readonly string Root;
        readonly string store;
        readonly string versions;
        public List<StyleExample> Examples {get;private set;}

        public Training(string root, Book book) {
            Root=Path.Combine(root,"trainer");
            var project=Path.Combine(Root,"books",book.Id);
            Directory.CreateDirectory(project);
            store=Path.Combine(project,"examples.json");versions=Path.Combine(project,"versions");
            Examples=File.Exists(store)?Library.Json().Deserialize<List<StyleExample>>(File.ReadAllText(store)):new List<StyleExample>();
        }
        public int Record(IEnumerable<StyleExample> records) {
            var updated=new List<StyleExample>(Examples);
            int count=0;
            foreach(var item in records) {
                string contents=(item.Text??"").Trim();
                if(contents.Length<20)continue;
                if(contents.Length>120000)throw new ArgumentException("单份样本超过 12 万字符，请按章拆分后导入。");
                int existing=updated.FindIndex(e=>e.Source==item.Source);
                if(updated.Any(e=>e.Text==contents && e.Source!=item.Source))continue;
                if(existing>=0 && updated[existing].Text==contents && updated[existing].Instruction==item.Instruction)continue;
                if(existing>=0)updated.RemoveAt(existing);
                updated.Add(new StyleExample {Source=item.Source,Instruction=(item.Instruction??"").Trim(),Text=contents});
                count++;
            }
            if(updated.Count>600)throw new ArgumentException("每本书最多收录 600 份样本，请先整理文风库。");
            if(count>0){Library.Write(store,Library.Json().Serialize(updated));Examples=updated;}
            return count;
        }
        public void Remove(StyleExample item) {
            var next=Examples.Where(e=>e!=item).ToList();
            Library.Write(store,Library.Json().Serialize(next));Examples=next;
        }
        static HashSet<string> Terms(string text) {
            var terms=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            text=text??"";
            for(int i=1;i<text.Length;i++)
                if(char.IsLetterOrDigit(text[i-1])&&char.IsLetterOrDigit(text[i]))terms.Add(text.Substring(i-1,2));
            return terms;
        }
        public string ExamplesFor(string query) {
            var words=Terms(query);
            var selected=Examples.AsEnumerable().Reverse()
                .Select(e=>new {Entry=e, Score=Terms(e.Instruction+" "+e.Text.Substring(0,Math.Min(7000,e.Text.Length))).Count(words.Contains)})
                .OrderByDescending(x=>x.Score).Take(3).Select(x=>x.Entry.Text.Substring(0,Math.Min(480,x.Entry.Text.Length)));
            if(Examples.Count==0)return "";
            return "\n\n【文风范例】这些是作者确认的定稿片段。参考遣词、叙事视角和段落节奏。请保持当前故事的人物、事件和设定，避免照抄范例。\n- "+string.Join("\n\n- ",selected);
        }
        public List<TrainingVersion> Versions() {
            if(!Directory.Exists(versions))return new List<TrainingVersion>();
            return Directory.GetDirectories(versions).Where(d=>IsId(Path.GetFileName(d)) && File.Exists(Path.Combine(d,"adapter_model.safetensors")))
                .OrderByDescending(Path.GetFileName)
                .Select(d=>Library.Json().Deserialize<TrainingVersion>(File.ReadAllText(Path.Combine(d,"version.json")))).ToList();
        }
        static bool IsId(string id) {
            return !string.IsNullOrEmpty(id)&&id.Length<80&&id.All(ch=>char.IsDigit(ch)||(ch>='a'&&ch<='f')||ch=='-');
        }
        public TrainerRuntime Runtime() {
            var path=Path.Combine(Root,"runtime.json");
            if(!File.Exists(path))throw new InvalidOperationException("本地训练运行环境尚未安装。源码包里提供 setup-training.ps1。");
            var config=Library.Json().Deserialize<TrainerRuntime>(File.ReadAllText(path));
            if(!File.Exists(config.Python)||!File.Exists(Path.Combine(config.Model,"model.safetensors")))
                throw new InvalidOperationException("找不到 Python 或基础模型，请重新执行 setup-training.ps1。");
            return config;
        }
        string Adapter(string id,TrainerRuntime runtime) {
            if(id=="base"||string.IsNullOrEmpty(id))return null;
            if(!IsId(id))throw new ArgumentException("模型版本标识无效。");
            var full=Path.Combine(versions,id);
            if(!File.Exists(Path.Combine(full,"adapter_model.safetensors")))throw new InvalidOperationException("所选训练版本不存在，请重新选择。");
            var record=Library.Json().Deserialize<TrainingVersion>(File.ReadAllText(Path.Combine(full,"version.json")));
            if(record.BaseRevision!=runtime.Revision)throw new InvalidOperationException("所选版本与当前基础模型不匹配。");
            return full;
        }
        public Task<TrainingVersion> Train(string name,int steps,string parent,IProgress<string> progress,CancellationToken token) {
            if(Examples.Count==0)throw new InvalidOperationException("请先收录已完成的小说正文。");
            var runtime=Runtime();
            string id=DateTime.UtcNow.ToString("yyyyMMddHHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8);
            var request=new {Action="train",Model=runtime.Model,Revision=runtime.Revision,Threads=runtime.Threads,
                Name=name,Steps=steps,Samples=Examples,Adapter=Adapter(parent,runtime),Destination=Path.Combine(versions,id)};
            return Run<TrainingVersion>(runtime,Library.Json().Serialize(request),progress,token);
        }
        public Task<LocalReply> Generate(string id,string prompt,bool compare,int size,IProgress<string> progress,CancellationToken token) {
            var runtime=Runtime();
            if(compare && id=="base")throw new ArgumentException("请选择一个训练版本进行对照。");
            var request=new {Action=compare?"compare":"generate",Model=runtime.Model,Revision=runtime.Revision,
                Threads=runtime.Threads,Adapter=Adapter(id,runtime),Prompt=prompt,MaxTokens=size};
            return Run<LocalReply>(runtime,Library.Json().Serialize(request),progress,token);
        }
        static Task<T> Run<T>(TrainerRuntime runtime,string payload,IProgress<string> progress,CancellationToken token) {
            return Task.Run(()=>{
                token.ThrowIfCancellationRequested();
                string dir=Path.Combine(Path.GetTempPath(),"NovelForgeTrainer-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try {
                    using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("trainer.py"))
                    using(var output=File.Create(Path.Combine(dir,"trainer.py"))) input.CopyTo(output);
                    File.WriteAllText(Path.Combine(dir,"request.json"),payload,new UTF8Encoding(false));
                    var psi=new ProcessStartInfo(runtime.Python,"-s -B trainer.py request.json result.json") {
                        WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
                        RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
                    };
                    psi.EnvironmentVariables["PYTHONPATH"]=runtime.Packages??"";
                    psi.EnvironmentVariables["PYTHONIOENCODING"]="utf-8";
                    psi.EnvironmentVariables["PYTHONUTF8"]="1";
                    using(var process=new Process {StartInfo=psi}) {
                        process.OutputDataReceived+=(s,e)=>{
                            if(e.Data==null||progress==null)return;
                            try {progress.Report(Library.Json().Deserialize<Dictionary<string,string>>(e.Data)["message"]);}
                            catch(ArgumentException){} catch(KeyNotFoundException){} catch(InvalidOperationException){}
                        };
                        process.Start();
                        using(token.Register(()=>{try {if(!process.HasExited)process.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}})) {
                            process.BeginOutputReadLine();
                            var errors=process.StandardError.ReadToEndAsync();
                            process.WaitForExit();string details=errors.GetAwaiter().GetResult();
                            token.ThrowIfCancellationRequested();
                            var result=Path.Combine(dir,"result.json");
                            if(process.ExitCode!=0||!File.Exists(result))throw new InvalidOperationException(
                                "本地模型运行失败。\n"+string.Join("\n",details.Split('\n').Where(l=>!string.IsNullOrWhiteSpace(l)).Reverse().Take(4).Reverse()));
                            return Library.Json().Deserialize<T>(File.ReadAllText(result));
                        }
                    }
                } finally {try{Directory.Delete(dir,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
            },token);
        }
    }
}
