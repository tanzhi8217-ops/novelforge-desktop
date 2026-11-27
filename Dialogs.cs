using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NovelForge {
    public sealed class PipelineReviewDecision {
        public bool Accepted { get; set; }
        public string Text { get; set; }
        public bool ApplyLedger { get; set; }
        public PipelineResult VerifiedResult { get; set; }
    }

    public static class Dialogs {
        internal static Window Frame(Window parent, string title, int width, int height, out DockPanel root, out StackPanel buttons) {
            var win = new Window {
                Title = title,
                Owner = parent,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = width,
                Height = height,
                MinWidth = Math.Min(width, 430),
                MinHeight = Math.Min(height, 300),
                ShowInTaskbar = false,
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 14,
                UseLayoutRounding = true
            };
            Theme.Apply(win);
            root = new DockPanel { Margin = new Thickness(20) };
            win.Content = root;
            buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            return win;
        }

        internal static Button Button(string text, bool ok) {
            var button = new Button { Content = text, Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(4, 0, 0, 0) };
            if (ok) button.SetResourceReference(FrameworkElement.StyleProperty, "Primary");
            return button;
        }

        internal static TextBlock Label(string text) {
            return new TextBlock { Text = text, Margin = new Thickness(0, 8, 0, 4), TextWrapping = TextWrapping.Wrap };
        }

        internal static TextBox Input(string value, bool multi) {
            return new TextBox {
                Text = value ?? "",
                AcceptsReturn = multi,
                TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap,
                Padding = new Thickness(8),
                VerticalScrollBarVisibility = multi ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden,
                MinHeight = multi ? 95 : 29
            };
        }

        public static bool NewBook(Window owner, out string title, out string premise) {
            DockPanel root;
            StackPanel buttons;
            var w = Frame(owner, "新建小说", 505, 350, out root, out buttons);
            var form = new StackPanel();
            root.Children.Add(form);
            form.Children.Add(Label("书名"));
            var name = Input("", false);
            form.Children.Add(name);
            form.Children.Add(Label("故事想法（可选）"));
            var idea = Input("", true);
            form.Children.Add(idea);
            var cancel = Button("取消", false);
            cancel.IsCancel = true;
            buttons.Children.Add(cancel);
            var start = Button("开始写作", true);
            buttons.Children.Add(start);
            start.Click += (s, e) => { if (name.Text.Trim().Length == 0) { name.Focus(); return; } w.DialogResult = true; };
            w.ContentRendered += (s, e) => name.Focus();
            bool result = w.ShowDialog() == true;
            title = name.Text.Trim();
            premise = idea.Text.Trim();
            return result;
        }

        public static string Review(Window owner, string title, string generated, string target, bool append) {
            DockPanel root;
            StackPanel buttons;
            var w = Frame(owner, title, 730, 570, out root, out buttons);
            var note = Label(append ? "采纳后将接在当前正文末尾。你可以先修改下方生成稿。" : "采纳后将写入「" + target + "」。你可以先修改下方生成稿。");
            DockPanel.SetDock(note, Dock.Top);
            root.Children.Add(note);
            var editor = Input(generated, true);
            editor.FontSize = 16;
            root.Children.Add(editor);
            var discard = Button("放弃这份生成稿", false);
            discard.IsCancel = true;
            buttons.Children.Add(discard);
            var accept = Button(append ? "采纳并追加" : "采纳到" + target, true);
            buttons.Children.Add(accept);
            accept.Click += (s, e) => { if (!string.IsNullOrWhiteSpace(editor.Text)) w.DialogResult = true; };
            return w.ShowDialog() == true ? editor.Text : null;
        }

        public static PipelineReviewDecision ReviewPipeline(
            Window owner,
            string title,
            Book book,
            int chapterIndex,
            PipelineResult result,
            bool append,
            Func<string, IProgress<string>, CancellationToken, Task<PipelineResult>> revalidateAsync) {

            PipelineResult currentResult = result;
            CancellationTokenSource activeCheck = null;

            DockPanel root;
            StackPanel buttons;
            var w = Frame(owner, title, 880, 720, out root, out buttons);

            var topInfo = new StackPanel();
            DockPanel.SetDock(topInfo, Dock.Top);
            root.Children.Add(topInfo);

            var statusLabel = Label("");
            topInfo.Children.Add(statusLabel);

            var reportBox = Input("", true);
            reportBox.IsReadOnly = true;
            reportBox.Height = 112;
            reportBox.FontSize = 12;
            topInfo.Children.Add(reportBox);

            var bottomLedger = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(bottomLedger, Dock.Bottom);
            root.Children.Add(bottomLedger);

            var applyLedgerBox = new CheckBox {
                Content = "采纳正文时同步落盘硬状态账本变动与章末摘要",
                IsChecked = false,
                Margin = new Thickness(0, 4, 0, 4)
            };
            bottomLedger.Children.Add(applyLedgerBox);

            var diffBox = Input("", true);
            diffBox.IsReadOnly = true;
            diffBox.Height = 92;
            diffBox.FontSize = 12;
            bottomLedger.Children.Add(diffBox);

            var draftLabel = Label("待审正文草稿（人工修改后必须先「重新验收并提取账本」，禁止沿用旧候选账本或绕过硬质检）");
            DockPanel.SetDock(draftLabel, Dock.Top);
            root.Children.Add(draftLabel);

            var editor = Input(result.Draft, true);
            editor.FontSize = 16;
            root.Children.Add(editor);

            var stopCheckBtn = Button("停止验收", false);
            stopCheckBtn.Visibility = Visibility.Collapsed;
            buttons.Children.Add(stopCheckBtn);

            var recheckBtn = Button("重新验收并提取账本", false);
            buttons.Children.Add(recheckBtn);

            var cancelBtn = Button(result.Passed ? "放弃这份生成稿" : "保留失败草稿稍后审阅", false);
            cancelBtn.IsCancel = true;
            buttons.Children.Add(cancelBtn);

            var acceptBtn = Button(append ? "采纳并追加" : "采纳并落盘", true);
            buttons.Children.Add(acceptBtn);

            bool suppressDirtyEvent = false;

            Action syncState = () => {
                bool isEdited = !GenerationPipeline.SameText(currentResult.Draft, editor.Text);
                string attemptNote = "共执行 " + currentResult.Attempts + " 轮生成（自动回炉 " + currentResult.RetriesUsed + " 次）。";
                if (isEdited) {
                    attemptNote += " 检测到人工改稿：旧验收结论与旧候选账本已失效，请点击「重新验收并提取账本」通过后再采纳。";
                } else if (!currentResult.Passed) {
                    attemptNote += " 仍存在未通过的硬红线，禁止直接采纳。请修改下方草稿并点击「重新验收并提取账本」，或取消以保留失败草稿。";
                } else {
                    attemptNote += append
                        ? " 续写硬质检与审查通过。采纳后将追加到正文末尾。"
                        : " 整章硬质检与审查通过。采纳后将写入正文并同步落盘。";
                }
                statusLabel.Text = attemptNote;
                reportBox.Text = currentResult.Report != null ? currentResult.Report.FormatSummary() : "";

                bool canUseLedger = !isEdited && currentResult.Passed && currentResult.ProposedLedger != null;
                if (canUseLedger) {
                    bool hasDiff = (currentResult.LedgerDiffLines != null && currentResult.LedgerDiffLines.Count > 0)
                        || (currentResult.ProposedDelta != null && !string.IsNullOrWhiteSpace(currentResult.ProposedDelta.Summary));
                    applyLedgerBox.IsEnabled = true;
                    applyLedgerBox.IsChecked = hasDiff;
                    applyLedgerBox.Content = "采纳正文时同步落盘硬状态账本变动"
                        + (currentResult.ProposedDelta != null && !string.IsNullOrWhiteSpace(currentResult.ProposedDelta.Summary) ? "与章末摘要" : "");
                    string diffPreview = currentResult.FormatLedgerDiff();
                    if (currentResult.ProposedDelta != null && !string.IsNullOrWhiteSpace(currentResult.ProposedDelta.Summary)) {
                        diffPreview += "\r\n\r\n【候选章末摘要】" + currentResult.ProposedDelta.Summary.Trim();
                    }
                    diffBox.Text = diffPreview;
                } else {
                    applyLedgerBox.IsChecked = false;
                    applyLedgerBox.IsEnabled = false;
                    diffBox.Text = isEdited
                        ? "正文已修改，修改前的候选账本与摘要已作废且禁止沿用；请点击「重新验收并提取账本」重新生成。"
                        : (!currentResult.Passed
                            ? "当前草稿未通过硬质检，尚未生成可入账的候选账本变动。"
                            : "本次未提取到候选账本变动，可直接采纳正文或点击「重新验收并提取账本」。");
                }

                cancelBtn.Content = currentResult.Passed ? "放弃这份生成稿" : "保留失败草稿稍后审阅";
                acceptBtn.Content = append ? "采纳并追加" : "采纳并落盘";
            };

            editor.TextChanged += (s, e) => {
                if (!suppressDirtyEvent) syncState();
            };

            Func<Task<bool>> runRevalidation = async () => {
                if (activeCheck != null) return false;
                string draftNow = (editor.Text ?? "").Trim();
                if (draftNow.Length == 0) {
                    MessageBox.Show(w, "正文草稿不能为空。", "重新验收");
                    return false;
                }
                if (revalidateAsync == null) {
                    QualityReport det = QualityChecker.CheckDeterministic(book, chapterIndex, draftNow, currentResult.Mode);
                    if (book.Quality.EnableLogicAudit) {
                        QualityChecker.AddLogicAuditException(det, new InvalidOperationException("当前模式无法执行逻辑审查。"));
                    }
                    currentResult = new PipelineResult {
                        Kind = currentResult.Kind,
                        Mode = currentResult.Mode,
                        Passed = det.Passed,
                        Attempts = currentResult.Attempts,
                        RetriesUsed = currentResult.RetriesUsed,
                        Draft = draftNow,
                        Report = det
                    };
                    syncState();
                    return currentResult.Passed;
                }

                using (var cts = new CancellationTokenSource()) {
                    activeCheck = cts;
                    editor.IsReadOnly = true;
                    recheckBtn.IsEnabled = false;
                    acceptBtn.IsEnabled = false;
                    cancelBtn.IsEnabled = false;
                    stopCheckBtn.Visibility = Visibility.Visible;
                    statusLabel.Text = "正在对修改后的草稿重新执行硬质检、逻辑审查与账本提取…";
                    try {
                        PipelineResult updated = await revalidateAsync(draftNow, new Progress<string>(m => statusLabel.Text = m), cts.Token);
                        suppressDirtyEvent = true;
                        currentResult = updated;
                        suppressDirtyEvent = false;
                        syncState();
                        return currentResult.Passed;
                    } catch (OperationCanceledException) {
                        statusLabel.Text = "已停止重新验收。";
                        return false;
                    } catch (Exception ex) {
                        MessageBox.Show(w, "重新验收失败：" + ex.Message, "重新验收");
                        return false;
                    } finally {
                        activeCheck = null;
                        editor.IsReadOnly = false;
                        recheckBtn.IsEnabled = true;
                        acceptBtn.IsEnabled = true;
                        cancelBtn.IsEnabled = true;
                        stopCheckBtn.Visibility = Visibility.Collapsed;
                    }
                }
            };

            stopCheckBtn.Click += (s, e) => { if (activeCheck != null) activeCheck.Cancel(); };
            w.Closing += (s, e) => { if (activeCheck != null) { e.Cancel = true; statusLabel.Text = "请先停止正在进行的验收。"; } };

            recheckBtn.Click += async (s, e) => {
                await runRevalidation();
            };

            acceptBtn.Click += async (s, e) => {
                string draftNow = (editor.Text ?? "").Trim();
                if (draftNow.Length == 0) {
                    MessageBox.Show(w, "正文草稿不能为空。", "采纳确认");
                    return;
                }
                bool isEdited = !GenerationPipeline.SameText(currentResult.Draft, draftNow);
                if (isEdited || !currentResult.Passed) {
                    bool recheckPassed = await runRevalidation();
                    if (!recheckPassed) {
                        MessageBox.Show(w, "当前草稿未通过硬质检或逻辑审查，禁止直接采纳。请根据上方质检报告修正后再试。", "硬质检拦截");
                        return;
                    }
                    // 若刚因为改稿触发了重新验收并提取了新账本，先让作者确认新的账本变动再点一次采纳
                    if (isEdited && currentResult.ProposedLedger != null) {
                        MessageBox.Show(w, "修改后的草稿已重新验收通过，并已基于新正文更新候选账本变动。请核对下方账本勾选后再次点击「采纳」。", "重新验收通过");
                        return;
                    }
                }
                w.DialogResult = true;
            };

            syncState();
            bool ok = w.ShowDialog() == true;
            return new PipelineReviewDecision {
                Accepted = ok,
                Text = ok ? editor.Text : null,
                ApplyLedger = ok && applyLedgerBox.IsEnabled && applyLedgerBox.IsChecked == true,
                VerifiedResult = currentResult
            };
        }

        public static bool Settings(Window owner, Preferences prefs) {
            prefs.Normalize();
            DockPanel root;
            StackPanel buttons;
            var w = Frame(owner, "写作模型与双模型路由", 620, 650, out root, out buttons);
            var form = new StackPanel();
            root.Children.Add(new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            string exe = Engine.FindCodex();
            string codexHint = exe == null
                ? "使用 Codex 模式需要先安装并登录 Codex CLI。"
                : "已找到本机 Codex。生成时会使用它当前登录的账号。";

            form.Children.Add(new TextBlock { Text = "正文执笔模型（单模型模式下用于全部任务）", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 2, 0, 4) });
            var writerMode = new ComboBox { Padding = new Thickness(4) };
            writerMode.Items.Add("本机 Codex 登录");
            writerMode.Items.Add("OpenAI 兼容接口（支持本机模型）");
            form.Children.Add(writerMode);
            var writerTip = Label(codexHint);
            form.Children.Add(writerTip);

            var writerFields = new StackPanel();
            form.Children.Add(writerFields);
            writerFields.Children.Add(Label("接口根地址，例如 https://api.openai.com/v1"));
            var writerEndpoint = Input(prefs.Writer.Endpoint, false);
            writerFields.Children.Add(writerEndpoint);
            writerFields.Children.Add(Label("模型名称，填写服务端提供的模型 ID"));
            var writerModel = Input(prefs.Writer.Model, false);
            writerFields.Children.Add(writerModel);
            writerFields.Children.Add(Label("API 密钥（本机服务可留空，使用本机 DPAPI 加密保存）"));
            var writerSecret = new PasswordBox { Padding = new Thickness(8) };
            writerSecret.Password = Engine.Unprotect(prefs.Writer.ProtectedKey);
            writerFields.Children.Add(writerSecret);

            var dualCheck = new CheckBox {
                Content = "启用双模型路由（逻辑大脑与正文执笔分开配置）",
                IsChecked = prefs.DualModelEnabled,
                Margin = new Thickness(0, 16, 0, 6),
                FontWeight = FontWeights.SemiBold
            };
            form.Children.Add(dualCheck);

            var logicPanel = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
            form.Children.Add(logicPanel);
            logicPanel.Children.Add(Label("逻辑大脑模型用于：大纲、分章细纲、章末摘要、状态账本提取、逻辑审查与卷压缩。"));

            var logicMode = new ComboBox { Padding = new Thickness(4) };
            logicMode.Items.Add("本机 Codex 登录");
            logicMode.Items.Add("OpenAI 兼容接口（支持本机模型）");
            logicPanel.Children.Add(logicMode);
            var logicTip = Label(codexHint);
            logicPanel.Children.Add(logicTip);

            var logicFields = new StackPanel();
            logicPanel.Children.Add(logicFields);
            logicFields.Children.Add(Label("逻辑模型接口根地址"));
            var logicEndpoint = Input(prefs.Logic.Endpoint, false);
            logicFields.Children.Add(logicEndpoint);
            logicFields.Children.Add(Label("逻辑模型名称（建议强推理模型）"));
            var logicModel = Input(prefs.Logic.Model, false);
            logicFields.Children.Add(logicModel);

            var reuseKeyCheck = new CheckBox {
                Content = "复用正文执笔模型的 API 密钥（仅允许同源 API 服务）",
                IsChecked = prefs.Logic.ReusePrimaryKey && prefs.CanReusePrimaryKeyForLogic(),
                Margin = new Thickness(0, 8, 0, 2)
            };
            logicFields.Children.Add(reuseKeyCheck);

            var reuseKeyHint = Label("");
            reuseKeyHint.Foreground = Theme.Brush("MutedBrush");
            reuseKeyHint.FontSize = 12;
            reuseKeyHint.Margin = new Thickness(0, 0, 0, 4);
            logicFields.Children.Add(reuseKeyHint);

            var logicSecretPanel = new StackPanel();
            logicFields.Children.Add(logicSecretPanel);
            logicSecretPanel.Children.Add(Label("逻辑模型独立 API 密钥（跨服务必须填写独立密钥；本机服务可留空）"));
            var logicSecret = new PasswordBox { Padding = new Thickness(8) };
            logicSecret.Password = Engine.Unprotect(prefs.Logic.ProtectedKey);
            logicSecretPanel.Children.Add(logicSecret);

            Action syncVisibility = () => {
                writerFields.Visibility = writerMode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
                writerTip.Visibility = writerMode.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;

                logicPanel.Visibility = dualCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                logicFields.Visibility = logicMode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
                logicTip.Visibility = logicMode.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;

                bool sameOriginApi = writerMode.SelectedIndex == 1
                    && logicMode.SelectedIndex == 1
                    && Engine.IsSameOrigin(writerEndpoint.Text, logicEndpoint.Text);

                if (!sameOriginApi) {
                    reuseKeyCheck.IsChecked = false;
                    reuseKeyCheck.IsEnabled = false;
                    reuseKeyHint.Text = "安全保护：当前与执笔接口不是同一服务来源（或执笔未使用 API），禁止跨服务复用密钥，请在下方填写逻辑模型独立密钥。";
                } else {
                    reuseKeyCheck.IsEnabled = true;
                    reuseKeyHint.Text = "当前逻辑接口与执笔接口同源（协议、域名与端口一致），可按需复用执笔密钥或使用独立密钥。";
                }

                logicSecretPanel.Visibility = (sameOriginApi && reuseKeyCheck.IsChecked == true)
                    ? Visibility.Collapsed
                    : Visibility.Visible;
            };

            writerMode.SelectionChanged += (s, e) => syncVisibility();
            writerEndpoint.TextChanged += (s, e) => syncVisibility();
            dualCheck.Click += (s, e) => syncVisibility();
            reuseKeyCheck.Click += (s, e) => syncVisibility();
            logicMode.SelectionChanged += (s, e) => syncVisibility();
            logicEndpoint.TextChanged += (s, e) => syncVisibility();

            writerMode.SelectedIndex = prefs.Writer.Engine == "api" ? 1 : 0;
            logicMode.SelectedIndex = prefs.Logic.Engine == "api" ? 1 : 0;
            syncVisibility();

            var cancel = Button("取消", false);
            cancel.IsCancel = true;
            buttons.Children.Add(cancel);
            var save = Button("保存", true);
            buttons.Children.Add(save);

            save.Click += (s, e) => {
                try {
                    if (writerMode.SelectedIndex == 1) {
                        Engine.ChatUri(writerEndpoint.Text);
                        if (string.IsNullOrWhiteSpace(writerModel.Text)) throw new Exception("请填写正文执笔模型名称。");
                    }
                    bool dual = dualCheck.IsChecked == true;
                    if (dual && logicMode.SelectedIndex == 1) {
                        Engine.ChatUri(logicEndpoint.Text);
                        if (string.IsNullOrWhiteSpace(logicModel.Text)) throw new Exception("请填写逻辑大脑模型名称。");
                    }

                    bool reuseKey = reuseKeyCheck.IsChecked == true;
                    bool sameOriginApi = writerMode.SelectedIndex == 1
                        && logicMode.SelectedIndex == 1
                        && Engine.IsSameOrigin(writerEndpoint.Text, logicEndpoint.Text);
                    if (dual && reuseKey && !sameOriginApi) {
                        throw new Exception("逻辑接口与执笔接口不同源，禁止跨服务复用 API 密钥，请填写逻辑模型独立密钥。");
                    }

                    string writerEncrypted = Engine.Protect(writerSecret.Password.Trim());
                    prefs.Writer = new ModelProfile {
                        Engine = writerMode.SelectedIndex == 1 ? "api" : "codex",
                        Endpoint = writerEndpoint.Text.Trim(),
                        Model = writerModel.Text.Trim(),
                        ProtectedKey = writerEncrypted,
                        ReusePrimaryKey = false
                    };
                    prefs.DualModelEnabled = dual;
                    bool effectiveReuse = reuseKey && sameOriginApi;
                    prefs.Logic = new ModelProfile {
                        Engine = logicMode.SelectedIndex == 1 ? "api" : "codex",
                        Endpoint = logicEndpoint.Text.Trim(),
                        Model = logicModel.Text.Trim(),
                        ProtectedKey = effectiveReuse ? "" : Engine.Protect(logicSecret.Password.Trim()),
                        ReusePrimaryKey = effectiveReuse
                    };
                    prefs.Normalize();
                    w.DialogResult = true;
                } catch (Exception ex) {
                    MessageBox.Show(w, ex.Message, "模型设置");
                }
            };
            return w.ShowDialog() == true;
        }
    }
}
