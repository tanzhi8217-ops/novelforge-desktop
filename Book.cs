using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace NovelForge {
    public class Chapter {
        public string Title { get; set; }
        public string Plan { get; set; }
        public string Text { get; set; }
        public string Summary { get; set; }
        public string Previous { get; set; }
        public Chapter() { Title = "开篇"; Plan = Text = Summary = ""; }
    }
    public class Book {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Premise { get; set; }
        public string Outline { get; set; }
        public string Cast { get; set; }
        public string World { get; set; }
        public string Threads { get; set; }
        public bool UseStyleExamples { get; set; }
        public string LocalModel { get; set; }
        public int Current { get; set; }
        public List<Chapter> Chapters { get; set; }
        public Book() {
            Id = Guid.NewGuid().ToString("N"); Title = "我的第一本小说";
            Premise = Outline = Cast = World = Threads = "";
            Chapters = new List<Chapter> {new Chapter()};
        }
        public override string ToString() { return Title; }
    }
    public class Preferences {
        public string CurrentId { get; set; }
        public string Engine { get; set; }
        public string Endpoint { get; set; }
        public string Model { get; set; }
        public string ProtectedKey { get; set; }
        public Preferences() {
            Engine = "codex"; Endpoint = "http://localhost:11434/v1"; Model = ""; ProtectedKey = "";
        }
    }
    public sealed class Library {
        public readonly string Root;
        public readonly List<Book> Books = new List<Book>();
        public Preferences Prefs;
        public static JavaScriptSerializer Json() { return new JavaScriptSerializer {MaxJsonLength = int.MaxValue}; }
        public Library(string root) {
            Root = root; Directory.CreateDirectory(Path.Combine(Root, "books"));
            string config = Path.Combine(Root, "settings.json");
            Prefs = File.Exists(config) ? Json().Deserialize<Preferences>(File.ReadAllText(config)) : new Preferences();
            foreach (string f in Directory.GetFiles(Path.Combine(Root,"books"), "*.json").OrderBy(File.GetCreationTimeUtc)) {
                var b = Json().Deserialize<Book>(File.ReadAllText(f));
                if (b == null || b.Id != Path.GetFileNameWithoutExtension(f) || b.Chapters == null || b.Chapters.Count == 0)
                    throw new InvalidDataException("书稿结构不完整：" + f);
                Books.Add(b);
            }
        }
        public static void Write(string path, string contents) {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) {
                    writer.Write(contents); writer.Flush(); stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
                else File.Move(temp, path);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        public void Save(Book b) { Write(Path.Combine(Root,"books",b.Id+".json"), Json().Serialize(b)); }
        public void SavePrefs() { Write(Path.Combine(Root,"settings.json"), Json().Serialize(Prefs)); }
        public Book Add(string title, string idea) {
            var b = new Book {Title=title,Premise=idea}; Save(b); Books.Add(b); return b;
        }
        public static string Export(Book b) {
            var text = new StringBuilder().AppendLine(b.Title);
            for(int i=0;i<b.Chapters.Count;i++)
                text.AppendLine().AppendLine("第"+(i+1)+"章 "+b.Chapters[i].Title).AppendLine().AppendLine(b.Chapters[i].Text);
            return text.ToString();
        }
    }
    public enum ActionKind { Write, Continue, Outline, Plan, Summary }
    public static class Writing {
        static string Slice(string s, int max, bool end=false) {
            s = (s??"").Trim(); if(s.Length<=max) return s;
            int cut = end ? s.Length-max : max;
            if(cut>0 && char.IsLowSurrogate(s[cut])) cut += end ? 1 : -1;
            return end ? "…"+s.Substring(cut) : s.Substring(0,cut)+"…";
        }
        public static string Prompt(Book b, int index, ActionKind task, string wish) {
            Chapter c = b.Chapters[index];
            string[] tasks = {"按设定和细纲创作本章完整正文。","承接本章已有正文的最后一句，只写新增段落，避免重复。","为这本书拟一份从开端到结局的可执行大纲，交代转折与伏笔回收。","为当前章节写场景细纲，给出行动、阻力、选择、结果与章末衔接。","将本章已发生的事实浓缩为150字内的章末摘要，记录关键物品、人物状态和未解问题。"};
            var s = new StringBuilder("你是中文长篇小说作者。直接交付中文写作结果。不要使用工具、浏览网页、访问或修改文件。");
            s.AppendLine().AppendLine(tasks[(int)task]).AppendLine("写正文时使用小说段落，省略章标题、编者按和 Markdown 格式。");
            Action<string,string,int> add = (label,value,limit) => { if(!string.IsNullOrWhiteSpace(value)) s.AppendLine().AppendLine("【"+label+"】").AppendLine(Slice(value,limit)); };
            add("书名",b.Title,300); add("故事创意与写作约定",b.Premise,6000); add("全书大纲",b.Outline,11000);
            add("人物",b.Cast,6500); add("世界规则",b.World,4500); add("伏笔",b.Threads,4500);
            if (task != ActionKind.Outline) {
                add("当前章","第"+(index+1)+"章 "+c.Title,400);
                int start=Math.Max(0,index-16);
                for(int i=start;i<index;i++) add("第"+(i+1)+"章摘要",b.Chapters[i].Summary,700);
                if(index>0) add("上一章结尾",Slice(b.Chapters[index-1].Text,3200,true),3300);
                add("本章细纲",c.Plan,7000);
                if(task==ActionKind.Continue) add("已有正文末段",Slice(c.Text,6500,true),6600);
                if(task==ActionKind.Summary) add("本章正文",c.Text,35000);
            }
            add("本次要求",wish,3500); return s.ToString();
        }
        public static string Apply(Book b,int index,ActionKind task,string result) {
            var c=b.Chapters[index]; result=result.Trim();
            if(result.Length==0) throw new ArgumentException("生成结果为空。");
            switch(task) {
                case ActionKind.Write: c.Previous=c.Text; c.Text=result; return "正文";
                case ActionKind.Continue: c.Previous=c.Text; c.Text=string.IsNullOrWhiteSpace(c.Text)?result:c.Text.TrimEnd()+"\r\n\r\n"+result; return "正文";
                case ActionKind.Plan: c.Plan=result; return "本章细纲";
                case ActionKind.Summary: c.Summary=result; return "章末摘要";
                default: b.Outline=result; return "全书大纲";
            }
        }
    }
}
