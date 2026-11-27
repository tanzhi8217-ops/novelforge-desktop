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
        public string PreviousSummary { get; set; }
        public bool HasPreviousSummary { get; set; }
        public string Review { get; set; }
        public string FailedDraft { get; set; }
        public bool FailedDraftIsContinuation { get; set; }
        public string FailedReport { get; set; }
        public string PreviousLedgerJson { get; set; }
        public string CommittedLedgerRevision { get; set; }

        public Chapter() {
            Title = "开篇";
            Plan = Text = Summary = "";
            FailedDraft = "";
            FailedReport = "";
            CommittedLedgerRevision = "";
        }
    }

    public class Book {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Premise { get; set; }
        public string Constitution { get; set; }
        public string Outline { get; set; }
        public string Cast { get; set; }
        public string World { get; set; }
        public string Threads { get; set; }
        public string Genre { get; set; }
        public int TargetChapters { get; set; }
        public string Timeline { get; set; }
        public bool UseStyleExamples { get; set; }
        public string LocalModel { get; set; }
        public int Current { get; set; }
        public List<Chapter> Chapters { get; set; }
        public StoryLedger Ledger { get; set; }
        public QualityConfig Quality { get; set; }
        public List<VolumeSummary> VolumeSummaries { get; set; }

        public Book() {
            Id = Guid.NewGuid().ToString("N");
            Title = "我的第一本小说";
            Premise = Constitution = Outline = Cast = World = Threads = "";
            Chapters = new List<Chapter> { new Chapter() };
            Ledger = new StoryLedger();
            Quality = new QualityConfig();
            VolumeSummaries = new List<VolumeSummary>();
        }

        public void EnsureDefaults() {
            if (Premise == null) Premise = "";
            if (Constitution == null) Constitution = "";
            if (Outline == null) Outline = "";
            if (Cast == null) Cast = "";
            if (World == null) World = "";
            if (Threads == null) Threads = "";
            if (Timeline == null) Timeline = "";
            if (Chapters == null || Chapters.Count == 0) Chapters = new List<Chapter> { new Chapter() };
            for (int i = 0; i < Chapters.Count; i++) {
                if (Chapters[i] == null) Chapters[i] = new Chapter();
                if (Chapters[i].Title == null) Chapters[i].Title = "";
                if (Chapters[i].Plan == null) Chapters[i].Plan = "";
                if (Chapters[i].Text == null) Chapters[i].Text = "";
                if (Chapters[i].Summary == null) Chapters[i].Summary = "";
                if (Chapters[i].FailedDraft == null) Chapters[i].FailedDraft = "";
                if (Chapters[i].FailedReport == null) Chapters[i].FailedReport = "";
                if (Chapters[i].CommittedLedgerRevision == null) Chapters[i].CommittedLedgerRevision = "";
            }
            if (Ledger == null) Ledger = new StoryLedger();
            Ledger.EnsureDefaults();
            if (Quality == null) Quality = new QualityConfig();
            Quality.EnsureDefaults();
            if (VolumeSummaries == null) VolumeSummaries = new List<VolumeSummary>();
        }

        public override string ToString() { return Title; }
    }

    public class ModelProfile {
        public string Engine { get; set; }
        public string Endpoint { get; set; }
        public string Model { get; set; }
        public string ProtectedKey { get; set; }
        public bool ReusePrimaryKey { get; set; }

        public ModelProfile() {
            Engine = "codex";
            Endpoint = "http://localhost:11434/v1";
            Model = "";
            ProtectedKey = "";
            ReusePrimaryKey = false;
        }

        public ModelProfile Clone() {
            return new ModelProfile {
                Engine = Engine ?? "codex",
                Endpoint = Endpoint ?? "http://localhost:11434/v1",
                Model = Model ?? "",
                ProtectedKey = ProtectedKey ?? "",
                ReusePrimaryKey = ReusePrimaryKey
            };
        }
    }

    public class Preferences {
        public string CurrentId { get; set; }
        public string Engine { get; set; }
        public string Endpoint { get; set; }
        public string Model { get; set; }
        public string ProtectedKey { get; set; }
        public bool DualModelEnabled { get; set; }
        public ModelProfile Writer { get; set; }
        public ModelProfile Logic { get; set; }

        public Preferences() {
            Engine = "codex";
            Endpoint = "http://localhost:11434/v1";
            Model = "";
            ProtectedKey = "";
            DualModelEnabled = false;
            Writer = null;
            Logic = null;
        }

        public bool CanReusePrimaryKeyForLogic() {
            if (Writer == null || Logic == null) return false;
            if (!string.Equals(Writer.Engine, "api", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(Logic.Engine, "api", StringComparison.OrdinalIgnoreCase)) return false;
            return NovelForge.Engine.IsSameOrigin(Writer.Endpoint, Logic.Endpoint);
        }

        public void Normalize() {
            if (string.IsNullOrWhiteSpace(Engine)) Engine = "codex";
            if (string.IsNullOrWhiteSpace(Endpoint)) Endpoint = "http://localhost:11434/v1";
            if (Model == null) Model = "";
            if (ProtectedKey == null) ProtectedKey = "";

            if (Writer == null) {
                Writer = new ModelProfile {
                    Engine = Engine,
                    Endpoint = Endpoint,
                    Model = Model,
                    ProtectedKey = ProtectedKey,
                    ReusePrimaryKey = false
                };
            } else {
                if (string.IsNullOrWhiteSpace(Writer.Engine)) Writer.Engine = Engine;
                if (string.IsNullOrWhiteSpace(Writer.Endpoint)) Writer.Endpoint = Endpoint;
                if (Writer.Model == null) Writer.Model = "";
                if (Writer.ProtectedKey == null) Writer.ProtectedKey = "";
                Writer.ReusePrimaryKey = false;
                Engine = Writer.Engine;
                Endpoint = Writer.Endpoint;
                Model = Writer.Model;
                ProtectedKey = Writer.ProtectedKey;
            }

            if (Logic == null) {
                Logic = new ModelProfile {
                    Engine = Engine,
                    Endpoint = Endpoint,
                    Model = Model,
                    ProtectedKey = "",
                    ReusePrimaryKey = false
                };
            } else {
                if (string.IsNullOrWhiteSpace(Logic.Engine)) Logic.Engine = Engine;
                if (string.IsNullOrWhiteSpace(Logic.Endpoint)) Logic.Endpoint = Endpoint;
                if (Logic.Model == null) Logic.Model = "";
                if (Logic.ProtectedKey == null) Logic.ProtectedKey = "";
                if (Logic.ReusePrimaryKey && !CanReusePrimaryKeyForLogic()) {
                    Logic.ReusePrimaryKey = false;
                }
            }
        }

        public ModelProfile ResolveProfile(ModelRole role) {
            Normalize();
            if (!DualModelEnabled || role == ModelRole.Writer) {
                return Writer.Clone();
            }

            ModelProfile resolved = Logic.Clone();
            if (resolved.ReusePrimaryKey) {
                if (CanReusePrimaryKeyForLogic()) {
                    resolved.ProtectedKey = Writer.ProtectedKey ?? "";
                } else {
                    resolved.ReusePrimaryKey = false;
                    resolved.ProtectedKey = Logic.ProtectedKey ?? "";
                }
            }
            return resolved;
        }
    }

    public sealed class Library {
        public readonly string Root;
        public readonly List<Book> Books = new List<Book>();
        public Preferences Prefs;

        public static JavaScriptSerializer Json() {
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        }

        public Library(string root) {
            Root = root;
            Directory.CreateDirectory(Path.Combine(Root, "books"));
            string config = Path.Combine(Root, "settings.json");
            Prefs = File.Exists(config) ? Json().Deserialize<Preferences>(File.ReadAllText(config)) : new Preferences();
            if (Prefs == null) Prefs = new Preferences();
            Prefs.Normalize();

            foreach (string f in Directory.GetFiles(Path.Combine(Root, "books"), "*.json").OrderBy(File.GetCreationTimeUtc)) {
                var b = Json().Deserialize<Book>(File.ReadAllText(f));
                if (b == null || b.Id != Path.GetFileNameWithoutExtension(f) || b.Chapters == null || b.Chapters.Count == 0)
                    throw new InvalidDataException("书稿结构不完整：" + f);
                b.EnsureDefaults();
                Books.Add(b);
            }
        }

        public static void Write(string path, string contents) {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) {
                    writer.Write(contents);
                    writer.Flush();
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
                else File.Move(temp, path);
            } finally {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        public void Save(Book b) {
            b.EnsureDefaults();
            Write(Path.Combine(Root, "books", b.Id + ".json"), Json().Serialize(b));
        }

        public void SavePrefs() {
            Prefs.Normalize();
            Write(Path.Combine(Root, "settings.json"), Json().Serialize(Prefs));
        }

        public Book Add(string title, string idea) {
            var b = new Book { Title = title, Premise = idea };
            b.EnsureDefaults();
            Save(b);
            Books.Add(b);
            return b;
        }

        public static string Export(Book b) {
            var text = new StringBuilder().AppendLine(b.Title);
            for (int i = 0; i < b.Chapters.Count; i++)
                text.AppendLine().AppendLine("第" + (i + 1) + "章 " + b.Chapters[i].Title).AppendLine().AppendLine(b.Chapters[i].Text);
            return text.ToString();
        }
    }

    public enum ActionKind { Write, Continue, Outline, Plan, Summary, World, Cast, ChapterBatch, Check }

    public static class Writing {
        public static ModelRole RoleFor(ActionKind task) {
            if (task == ActionKind.Write || task == ActionKind.Continue) return ModelRole.Writer;
            return ModelRole.Logic;
        }

        public static string Prompt(Book b, int index, ActionKind task, string wish) {
            return MemoryEngine.Assemble(b, index, task, wish).Prompt;
        }

        public static string Apply(Book b, int index, ActionKind task, string result) {
            var c = b.Chapters[index];
            result = result.Trim();
            if (result.Length == 0) throw new ArgumentException("生成结果为空。");
            switch (task) {
                case ActionKind.Write:
                    c.Previous = c.Text;
                    c.PreviousSummary = null;
                    c.HasPreviousSummary = false;
                    c.PreviousLedgerJson = null;
                    c.CommittedLedgerRevision = "";
                    c.Text = result;
                    return "正文";
                case ActionKind.Continue:
                    c.Previous = c.Text;
                    c.PreviousSummary = null;
                    c.HasPreviousSummary = false;
                    c.PreviousLedgerJson = null;
                    c.CommittedLedgerRevision = "";
                    c.Text = string.IsNullOrWhiteSpace(c.Text) ? result : c.Text.TrimEnd() + "\r\n\r\n" + result;
                    return "正文";
                case ActionKind.Plan:
                    c.Plan = result;
                    return "本章细纲";
                case ActionKind.Summary:
                    c.Summary = result;
                    return "章末摘要";
                case ActionKind.World:
                    b.World = result;
                    return "世界设定";
                case ActionKind.Cast:
                    b.Cast = result;
                    return "人物档案";
                case ActionKind.Outline:
                    b.Outline = result;
                    return "全书大纲";
                case ActionKind.Check:
                    c.Review = result;
                    return "连续性检查";
                default:
                    throw new ArgumentException("请使用章节规划导入分章细纲。");
            }
        }
    }
}
