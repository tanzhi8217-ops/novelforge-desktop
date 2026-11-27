using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Reflection;
using Microsoft.Win32;

namespace NovelForge {
    public sealed class Studio {
        public Window Window { get; private set; }
        readonly Library library;
        Book book;
        int index;
        bool loading, changed, closing;
        CancellationTokenSource job;
        readonly DispatcherTimer saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        static readonly string[] Fields = { "ChapterTitle", "Manuscript", "Plan", "Summary", "Review", "BookTitle", "Premise", "Outline", "Cast", "World", "Threads" };
        T Get<T>(string id) where T : FrameworkElement { return (T)Window.FindName(id); }
        TextBox Field(string id) { return Get<TextBox>(id); }
        string Value(string id) { return Field(id).Text; }
        void Put(string id, string value) { Field(id).Text = value ?? ""; }
        void Status(string msg) { Get<TextBlock>("Status").Text = msg; }
        void On(string id, Action action) { Get<Button>(id).Click += (s, e) => { try { action(); } catch (Exception ex) { Error(ex); } }; }
        void Error(Exception ex) { MessageBox.Show(Window, ex.Message, "网文工坊", MessageBoxButton.OK, MessageBoxImage.Warning); }

        public Studio(Library lib) {
            library = lib;
            Theme.EnsureResources();
            using (var x = Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml")) Window = (Window)XamlReader.Load(x);
            Theme.Apply(Window);
            if (lib.Books.Count == 0) lib.Add("我的第一本小说", "");
            book = lib.Books.FirstOrDefault(b => b.Id == lib.Prefs.CurrentId) ?? lib.Books[0];
            book.EnsureDefaults();
            index = Math.Max(0, Math.Min(book.Current, book.Chapters.Count - 1));
            foreach (string id in Fields) Field(id).TextChanged += (s, e) => Edited();
            Field("Wish").TextChanged += (s, e) => Get<TextBlock>("WishHint").Visibility = Value("Wish").Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<ComboBox>("Books").SelectionChanged += (s, e) => SwitchBook();
            Get<ListBox>("Chapters").SelectionChanged += (s, e) => SwitchChapter();
            Field("BookTitle").LostKeyboardFocus += (s, e) => { if (!loading) RefreshLists(); };
            Field("ChapterTitle").LostKeyboardFocus += (s, e) => { if (!loading) RefreshLists(); };
            saveTimer.Tick += (s, e) => { saveTimer.Stop(); try { Save(); } catch (Exception ex) { Status("保存失败：" + ex.Message); } };
            On("NewBook", AddBook);
            On("NewChapter", AddChapter);
            On("ExportButton", Export);
            On("ProjectButton", OpenProject);
            On("LedgerButton", OpenLedger);
            On("OpenFailedDraft", ReviewPreservedFailedDraft);
            On("ModelButton", () => {
                if (Dialogs.Settings(Window, lib.Prefs)) {
                    lib.SavePrefs();
                    UpdateRuntimeSummary();
                    Status(lib.Prefs.DualModelEnabled ? "双模型路由设置已保存" : "模型设置已保存");
                }
            });
            On("TrainingButton", () => {
                Save();
                TrainingDialog.Show(Window, lib, book, index, Value("Wish"));
                UpdateRuntimeSummary();
                Status(book.UseStyleExamples ? "文风库已启用 · 设置已保存" : "训练设置已保存");
            });
            On("UndoAI", Undo);
            On("Cancel", () => { if (job != null) job.Cancel(); });
            BindAI("Write", ActionKind.Write);
            BindAI("Continue", ActionKind.Continue);
            BindAI("MakeOutline", ActionKind.Outline);
            BindAI("MakePlan", ActionKind.Plan);
            BindAI("MakeSummary", ActionKind.Summary);
            BindAI("CheckChapter", ActionKind.Check);
            Window.ContentRendered += (s, e) => Field("Manuscript").Focus();
            Window.PreviewKeyDown += (s, e) => {
                if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) {
                    try { Save(); } catch (Exception ex) { Error(ex); }
                    e.Handled = true;
                }
            };
            Window.Closing += (s, e) => {
                try { Save(); closing = true; saveTimer.Stop(); if (job != null) job.Cancel(); }
                catch (Exception ex) { e.Cancel = true; Error(ex); }
            };
            LoadSelection();
            Status("书稿已打开 · 自动保存");
        }

        void BindAI(string name, ActionKind kind) { Get<Button>(name).Click += async (s, e) => await Generate(kind); }

        void Capture() {
            var c = book.Chapters[index];
            c.Title = Value("ChapterTitle");
            c.Text = Value("Manuscript");
            c.Plan = Value("Plan");
            c.Summary = Value("Summary");
            c.Review = Value("Review");
            book.Title = Value("BookTitle");
            book.Premise = Value("Premise");
            book.Outline = Value("Outline");
            book.Cast = Value("Cast");
            book.World = Value("World");
            book.Threads = Value("Threads");
            book.Current = index;
        }

        void Save() {
            if (!changed) return;
            Capture();
            library.Save(book);
            changed = false;
            Status("已保存 · " + DateTime.Now.ToString("HH:mm"));
        }

        void Edited() {
            if (loading) return;
            changed = true;
            UpdateStats();
            Status("正在自动保存…");
            saveTimer.Stop();
            saveTimer.Start();
        }

        void UpdateStats() {
            book.EnsureDefaults();
            string text = Value("Manuscript");
            Get<TextBlock>("Hint").Visibility = text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            int count = QualityChecker.CountWords(text, book.Quality);
            var label = Get<TextBlock>("Count");
            string note = "";
            string brush = "MutedBrush";
            WordCountState countState = QualityChecker.ClassifyWordCount(count, book.Quality);
            if (countState == WordCountState.InRange) {
                brush = "AccentBrush";
                note = "达标 · ";
            } else if (countState == WordCountState.AboveMax) {
                brush = "DangerBrush";
                note = "超出 " + (count - book.Quality.MaxWords).ToString("N0") + " 字 · ";
            }
            label.Foreground = Theme.Brush(brush);
            label.Text = "本章 " + count.ToString("N0") + " 字（" + note + "目标 "
                + book.Quality.MinWords + "–" + book.Quality.MaxWords + "）";
        }

        void UpdateRuntimeSummary() {
            var status = Get<TextBlock>("RuntimeSummary");
            status.Text = new DefaultModelClient(library, book).FormatRuntimeSummary();
            status.ToolTip = status.Text;
        }

        void RefreshLists() {
            bool previous = loading;
            loading = true;
            try {
                if (changed) Capture();
                var books = Get<ComboBox>("Books");
                books.ItemsSource = library.Books;
                books.Items.Refresh();
                books.SelectedItem = book;
                var ch = Get<ListBox>("Chapters");
                ch.ItemsSource = book.Chapters.Select((c, i) => String.Format("{0:00}   {1}", i + 1, string.IsNullOrWhiteSpace(c.Title) ? "未命名章" : c.Title)).ToList();
                ch.SelectedIndex = index;
                ch.ScrollIntoView(ch.SelectedItem);
            } finally {
                loading = previous;
            }
        }

        void LoadSelection() {
            loading = true;
            try {
                book.EnsureDefaults();
                var c = book.Chapters[index];
                Put("ChapterTitle", c.Title);
                Put("Manuscript", c.Text);
                Put("Plan", c.Plan);
                Put("Summary", c.Summary);
                Put("Review", c.Review);
                Put("BookTitle", book.Title);
                Put("Premise", book.Premise);
                Put("Outline", book.Outline);
                Put("Cast", book.Cast);
                Put("World", book.World);
                Put("Threads", book.Threads);
                foreach (string id in Fields) { Field(id).IsUndoEnabled = false; Field(id).IsUndoEnabled = true; }
                Get<TextBlock>("ChapterNo").Text = "第 " + (index + 1) + " 章";
                changed = false;
                RefreshLists();
                UpdateStats();
                UpdateRuntimeSummary();
                Get<Button>("UndoAI").IsEnabled = c.Previous != null;
                bool hasFailed = !string.IsNullOrWhiteSpace(c.FailedDraft);
                Get<Border>("FailedDraftBar").Visibility = hasFailed ? Visibility.Visible : Visibility.Collapsed;
                Window.Title = (string.IsNullOrWhiteSpace(book.Title) ? "未命名小说" : book.Title) + " · 网文工坊";
            } finally {
                loading = false;
            }
        }

        void SelectBook(Book next) {
            book = next;
            book.EnsureDefaults();
            index = Math.Max(0, Math.Min(book.Current, book.Chapters.Count - 1));
            library.Prefs.CurrentId = book.Id;
            library.SavePrefs();
            Put("Wish", "");
            LoadSelection();
            Get<TabControl>("Tabs").SelectedIndex = 0;
        }

        void SwitchBook() {
            var next = Get<ComboBox>("Books").SelectedItem as Book;
            if (loading || next == null || next == book) return;
            try { Save(); SelectBook(next); } catch (Exception ex) { RefreshLists(); Error(ex); }
        }

        void SwitchChapter() {
            int next = Get<ListBox>("Chapters").SelectedIndex;
            if (loading || next < 0 || next == index) return;
            try { Save(); book.Current = next; library.Save(book); index = next; Put("Wish", ""); LoadSelection(); }
            catch (Exception ex) { RefreshLists(); Error(ex); }
        }

        void AddBook() {
            string title, idea;
            if (!Dialogs.NewBook(Window, out title, out idea)) return;
            Save();
            SelectBook(library.Add(title, idea));
            OpenProject();
        }

        void OpenProject() {
            Save();
            int? next = ProjectBoard.Show(Window, library, book, index, GenerateLogicRequest);
            if (next.HasValue) index = next.Value;
            LoadSelection();
            if (next.HasValue) Get<TabControl>("Tabs").SelectedIndex = 0;
            Status("创作资料已保存");
        }

        void OpenLedger() {
            Save();
            LedgerDialog.Show(Window, library, book, index, new DefaultModelClient(library, book));
            LoadSelection();
            Status("硬账本与质检规则已保存");
        }

        void ReviewPreservedFailedDraft() {
            Save();
            var c = book.Chapters[index];
            if (string.IsNullOrWhiteSpace(c.FailedDraft)) {
                Status("本章没有保留的失败草稿。");
                return;
            }
            var client = new DefaultModelClient(library, book);
            bool append = c.FailedDraftIsContinuation;
            ActionKind kind = append ? ActionKind.Continue : ActionKind.Write;
            QualityMode mode = append ? QualityMode.Continuation : QualityMode.FullChapter;
            QualityReport recheck = QualityChecker.CheckDeterministic(book, index, c.FailedDraft, mode);
            var preserved = new PipelineResult {
                Kind = kind,
                Mode = mode,
                Passed = false,
                Attempts = 1 + Math.Max(0, Math.Min(2, book.Quality.MaxAutoRetries)),
                RetriesUsed = Math.Max(0, Math.Min(2, book.Quality.MaxAutoRetries)),
                Draft = c.FailedDraft,
                Report = recheck
            };
            if (!string.IsNullOrWhiteSpace(c.FailedReport)) {
                preserved.Report.Issues.Insert(0, new QualityIssue {
                    Severity = "warn",
                    Category = "PreservedReport",
                    Detail = c.FailedReport
                });
            }
            PipelineReviewDecision decision = Dialogs.ReviewPipeline(
                Window,
                "审阅保留的失败草稿 · 第 " + (index + 1) + " 章",
                book,
                index,
                preserved,
                append,
                (edited, prog, tok) => GenerationPipeline.RevalidateEditedDraftAsync(book, index, kind, edited, client, prog, tok));
            if (decision.Accepted) {
                GenerationPipeline.CommitPipelineAcceptance(
                    library, book, index, decision.VerifiedResult, decision.Text, decision.ApplyLedger);
                LoadSelection();
                Get<TabControl>("Tabs").SelectedIndex = 0;
                Status(decision.ApplyLedger ? "修改稿已通过重新验收并同步更新账本落盘" : "修改稿已通过重新验收并落盘");
            }
        }

        void AddChapter() {
            Save();
            book.Chapters.Add(new Chapter { Title = "新章" });
            book.Current = book.Chapters.Count - 1;
            try { library.Save(book); }
            catch { book.Chapters.RemoveAt(book.Chapters.Count - 1); book.Current = index; throw; }
            index = book.Current;
            Put("Wish", "");
            LoadSelection();
            Get<TabControl>("Tabs").SelectedIndex = 0;
            Field("ChapterTitle").Focus();
            Field("ChapterTitle").SelectAll();
        }

        void Undo() {
            var c = book.Chapters[index];
            if (c.Previous == null) return;
            if (MessageBox.Show(Window, "恢复采纳上一份 AI 正文与摘要前的内容？仅当本章为最新账本提交时才会回滚全书硬账本。", "撤回写入", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            Save();
            UndoResult undo = GenerationPipeline.UndoLastAcceptanceWithDetails(library, book, index);
            LoadSelection();
            Status(undo.Message);
        }

        void Export() {
            Save();
            string safe = String.Concat((book.Title ?? "小说").Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
            var dialog = new SaveFileDialog {
                Title = "导出整本小说",
                FileName = String.IsNullOrWhiteSpace(safe) ? "小说" : safe,
                Filter = "纯文本小说 (*.txt)|*.txt",
                DefaultExt = ".txt",
                AddExtension = true
            };
            if (dialog.ShowDialog(Window) == true) {
                Library.Write(dialog.FileName, Library.Export(book));
                Status("已导出全书");
            }
        }

        void SetBusy(bool busy) {
            string[] controls = { "Side", "Heading", "Tabs", "Wish", "Continue", "Write", "LedgerButton", "TrainingButton", "ProjectButton", "ModelButton", "ExportButton" };
            foreach (string id in controls) Get<FrameworkElement>(id).IsEnabled = !busy;
            Get<Button>("UndoAI").IsEnabled = !busy && book.Chapters[index].Previous != null;
            Get<Button>("Cancel").Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        }

        Task<string> GenerateLogicRequest(string prompt, int maxTokens, IProgress<string> progress, CancellationToken token) {
            var client = new DefaultModelClient(library, book);
            if (progress != null) progress.Report("正在请求 · " + client.Describe(ModelRole.Logic) + "…");
            return client.GenerateAsync(ModelRole.Logic, prompt, maxTokens, progress, token);
        }

        async Task Generate(ActionKind kind) {
            if (job != null) return;
            try {
                Save();
                if ((kind == ActionKind.Continue || kind == ActionKind.Summary || kind == ActionKind.Check) && string.IsNullOrWhiteSpace(book.Chapters[index].Text)) {
                    Status("请先写入正文。");
                    return;
                }

                var client = new DefaultModelClient(library, book);
                using (var active = new CancellationTokenSource()) {
                    job = active;
                    SetBusy(true);

                    if (kind == ActionKind.Write || kind == ActionKind.Continue) {
                        PipelineResult pipe = await GenerationPipeline.RunAsync(
                            library, book, index, kind, Value("Wish"), client, new Progress<string>(Status), active.Token);
                        if (closing || active.IsCancellationRequested) return;

                        if (pipe.PreflightBlocked) {
                            Status("写前细纲预检已拦截，未调用执笔模型。请先修正细纲或要求。");
                            Get<TabControl>("Tabs").SelectedIndex = 1;
                            MessageBox.Show(
                                Window,
                                (pipe.Report != null ? pipe.Report.FormatSummary() : "写前细纲预检未通过。")
                                    + "\r\n\r\n请先修改「本章细纲」或「这一次想怎么写？」后再重新生成。",
                                "写前细纲预检拦截",
                                MessageBoxButton.OK,
                                MessageBoxImage.Warning);
                            return;
                        }

                        string title = kind == ActionKind.Continue ? "审阅续写草稿与质检报告" : "审阅本章生成稿、质检与账本变动";
                        PipelineReviewDecision decision = Dialogs.ReviewPipeline(
                            Window,
                            title,
                            book,
                            index,
                            pipe,
                            kind == ActionKind.Continue,
                            (edited, prog, tok) => GenerationPipeline.RevalidateEditedDraftAsync(book, index, kind, edited, client, prog, tok));
                        if (!decision.Accepted) {
                            LoadSelection();
                            Status(pipe.Passed ? "已放弃这份生成稿，原正文与账本未改动" : "已保留失败草稿供稍后审阅，原正文与账本未改动");
                            return;
                        }

                        GenerationPipeline.CommitPipelineAcceptance(
                            library, book, index, decision.VerifiedResult, decision.Text, decision.ApplyLedger);
                        LoadSelection();
                        Get<TabControl>("Tabs").SelectedIndex = 0;
                        Status(decision.ApplyLedger ? "已采纳正文并同步更新硬账本落盘" : "已采纳正文并落盘");
                    } else {
                        ModelRole role = Writing.RoleFor(kind);
                        string prompt = Writing.Prompt(book, index, kind, Value("Wish"));
                        Status("AI 处理中 · " + client.Describe(role) + " · 可点击停止生成");
                        string raw = await client.GenerateAsync(role, prompt, 1024, new Progress<string>(Status), active.Token);
                        if (closing || active.IsCancellationRequested) return;
                        string target = kind == ActionKind.Outline ? "全书大纲" : kind == ActionKind.Plan ? "本章细纲" :
                            kind == ActionKind.Summary ? "章末摘要" : "连续性检查";
                        string selected = Dialogs.Review(Window, "审阅 AI 生成稿 · " + target, raw, target, false);
                        if (selected == null) { Status("已放弃这份生成稿"); return; }
                        Writing.Apply(book, index, kind, selected);
                        LoadSelection();
                        changed = true;
                        Save();
                        Get<TabControl>("Tabs").SelectedIndex = kind == ActionKind.Outline ? 2 : 1;
                        Status("已写入" + target + "并保存");
                    }
                }
            } catch (OperationCanceledException) {
                if (!closing) Status("已停止生成，原稿与账本已保留");
            } catch (Exception ex) {
                if (!closing) { Status("操作未完成：" + ex.Message); Error(ex); }
            } finally {
                job = null;
                if (!closing) SetBusy(false);
            }
        }
    }

    public static class Program {
        [STAThread]
        public static void Main() {
            bool first;
            using (var gate = new Mutex(true, "Local\\NovelForgeTraining.1", out first)) {
                if (!first) { MessageBox.Show("网文工坊已打开，请切换到现有的写作窗口。", "网文工坊"); return; }
                try {
                    System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                    var app = new Application();
                    string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    string root = Path.Combine(local, "NovelForgeTraining");
                    ImportDesktopBooks(Path.Combine(local, "NovelForgeDesktop", "books"), Path.Combine(root, "books"));
                    var ui = new Studio(new Library(root));
                    app.Run(ui.Window);
                } catch (Exception ex) {
                    MessageBox.Show("启动失败：" + ex.GetBaseException().Message, "网文工坊");
                }
            }
        }

        static void ImportDesktopBooks(string source, string destination) {
            if (Directory.Exists(destination) || !Directory.Exists(source)) return;
            string staging = destination + "-" + Guid.NewGuid().ToString("N") + ".tmp";
            Directory.CreateDirectory(staging);
            try {
                foreach (string file in Directory.GetFiles(source, "*.json"))
                    File.Copy(file, Path.Combine(staging, Path.GetFileName(file)));
                Directory.Move(staging, destination);
            } finally {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
        }
    }
}
