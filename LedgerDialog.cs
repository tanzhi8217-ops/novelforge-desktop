using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace NovelForge {
    public static class LedgerDialog {
        public static void Show(Window owner, Library library, Book book, int chapterIndex, IModelClient client) {
            book.EnsureDefaults();
            DockPanel root;
            StackPanel buttons;
            var window = Dialogs.Frame(owner, "硬账本、伏笔与质检规则 · " + book.Title, 900, 690, out root, out buttons);
            var status = Dialogs.Label("");
            status.Foreground = Theme.Brush("MutedBrush");
            DockPanel.SetDock(status, Dock.Bottom);
            root.Children.Add(status);

            var tabs = new TabControl();
            root.Children.Add(tabs);

            CancellationTokenSource job = null;
            var stopBtn = Dialogs.Button("停止任务", false);
            stopBtn.Visibility = Visibility.Collapsed;
            buttons.Children.Add(stopBtn);
            var saveBtn = Dialogs.Button("保存并关闭", true);
            buttons.Children.Add(saveBtn);

            stopBtn.Click += (s, e) => { if (job != null) job.Cancel(); };
            window.Closing += (s, e) => {
                if (job != null) { e.Cancel = true; status.Text = "请先停止正在运行的任务。"; }
            };

            // Tab 1: 硬状态账本
            var ledgerPanel = new StackPanel { Margin = new Thickness(12) };
            tabs.Items.Add(new TabItem {
                Header = "硬状态账本",
                Content = new ScrollViewer { Content = ledgerPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            });

            ledgerPanel.Children.Add(Dialogs.Label("时间线与倒计时（每章采纳时可由逻辑模型自动提取变动并同步更新）"));
            var timeGrid = new Grid();
            timeGrid.ColumnDefinitions.Add(new ColumnDefinition());
            timeGrid.ColumnDefinitions.Add(new ColumnDefinition());
            ledgerPanel.Children.Add(timeGrid);

            var leftTime = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            var rightTime = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(leftTime, 0);
            Grid.SetColumn(rightTime, 1);
            timeGrid.Children.Add(leftTime);
            timeGrid.Children.Add(rightTime);

            leftTime.Children.Add(Dialogs.Label("当前时间节点"));
            var timeInput = Dialogs.Input(book.Ledger.Timeline.CurrentTime, false);
            leftTime.Children.Add(timeInput);
            leftTime.Children.Add(Dialogs.Label("倒计时名称"));
            var cdNameInput = Dialogs.Input(book.Ledger.Timeline.CountdownName, false);
            leftTime.Children.Add(cdNameInput);

            rightTime.Children.Add(Dialogs.Label("当前主场景"));
            var locInput = Dialogs.Input(book.Ledger.Timeline.Location, false);
            rightTime.Children.Add(locInput);
            rightTime.Children.Add(Dialogs.Label("倒计时剩余"));
            var cdRemInput = Dialogs.Input(book.Ledger.Timeline.CountdownRemaining, false);
            rightTime.Children.Add(cdRemInput);

            ledgerPanel.Children.Add(Dialogs.Label("快捷登记/更新道具与消耗品（数量设为 0 或勾选已耗尽后，正文中再次使用将被硬拦截）"));
            var resRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
            ledgerPanel.Children.Add(resRow);
            var resName = Dialogs.Input("", false); resName.Width = 150; resName.ToolTip = "道具/资源名称";
            var resQty = Dialogs.Input("1", false); resQty.Width = 60; resQty.Margin = new Thickness(6, 0, 0, 0); resQty.ToolTip = "数量";
            var resUnit = Dialogs.Input("个", false); resUnit.Width = 55; resUnit.Margin = new Thickness(6, 0, 0, 0); resUnit.ToolTip = "单位";
            var resDep = new CheckBox { Content = "已耗尽", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
            var addResBtn = Dialogs.Button("登记/更新道具", false);
            resRow.Children.Add(resName);
            resRow.Children.Add(resQty);
            resRow.Children.Add(resUnit);
            resRow.Children.Add(resDep);
            resRow.Children.Add(addResBtn);

            ledgerPanel.Children.Add(Dialogs.Label("当前硬状态账本 JSON（可直接精修人物、道具、状态；保存时自动校验格式）"));
            var ledgerJsonBox = Dialogs.Input(Library.Json().Serialize(book.Ledger), true);
            ledgerJsonBox.Height = 250;
            ledgerJsonBox.FontSize = 12;
            ledgerPanel.Children.Add(ledgerJsonBox);

            Action refreshLedgerJson = () => {
                book.Ledger.Timeline.CurrentTime = timeInput.Text.Trim();
                book.Ledger.Timeline.Location = locInput.Text.Trim();
                book.Ledger.Timeline.CountdownName = cdNameInput.Text.Trim();
                book.Ledger.Timeline.CountdownRemaining = cdRemInput.Text.Trim();
                ledgerJsonBox.Text = Library.Json().Serialize(book.Ledger);
            };

            addResBtn.Click += (s, e) => {
                string name = resName.Text.Trim();
                if (name.Length == 0) { status.Text = "请输入道具或资源名称。"; return; }
                int q;
                if (!int.TryParse(resQty.Text.Trim(), out q) || q < 0) q = 0;
                bool dep = resDep.IsChecked == true || q == 0;
                if (dep) q = 0;
                ResourceItem existing = book.Ledger.Resources.FirstOrDefault(r => string.Equals((r.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
                if (existing == null) {
                    book.Ledger.Resources.Add(new ResourceItem {
                        Name = name, Quantity = q, Unit = resUnit.Text.Trim(), Depleted = dep
                    });
                } else {
                    existing.Quantity = q;
                    existing.Unit = resUnit.Text.Trim();
                    existing.Depleted = dep;
                }
                refreshLedgerJson();
                resName.Clear();
                status.Text = "已更新道具「" + name + "」" + (dep ? "（已耗尽）" : "（数量 " + q + "）");
            };

            // Tab 2: 伏笔状态机与卷压缩
            var forePanel = new StackPanel { Margin = new Thickness(12) };
            tabs.Items.Add(new TabItem {
                Header = "伏笔与卷摘要",
                Content = new ScrollViewer { Content = forePanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            });

            forePanel.Children.Add(Dialogs.Label("伏笔状态机（未回收伏笔会按关联实体与回收章号在第 4 层精准召回）"));
            var foreList = new ListBox { Height = 155 };
            forePanel.Children.Add(foreList);

            var foreAddGrid = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
            forePanel.Children.Add(foreAddGrid);
            var fTitle = Dialogs.Input("", false); fTitle.Width = 170; fTitle.ToolTip = "伏笔标题";
            var fEntities = Dialogs.Input("", false); fEntities.Width = 160; fEntities.Margin = new Thickness(6, 0, 0, 0); fEntities.ToolTip = "关联实体（逗号分隔）";
            var fPlant = Dialogs.Input((chapterIndex + 1).ToString(), false); fPlant.Width = 50; fPlant.Margin = new Thickness(6, 0, 0, 0); fPlant.ToolTip = "埋设章号";
            var fTarget = Dialogs.Input("0", false); fTarget.Width = 50; fTarget.Margin = new Thickness(6, 0, 0, 0); fTarget.ToolTip = "预计回收章号(0=未定)";
            var addForeBtn = Dialogs.Button("新增伏笔", false);
            var advForeBtn = Dialogs.Button("标记推进中", false);
            var resForeBtn = Dialogs.Button("标记已回收", false);
            var delForeBtn = Dialogs.Button("删除所选", false);
            foreAddGrid.Children.Add(fTitle);
            foreAddGrid.Children.Add(fEntities);
            foreAddGrid.Children.Add(fPlant);
            foreAddGrid.Children.Add(fTarget);
            foreAddGrid.Children.Add(addForeBtn);

            var fDetail = Dialogs.Input("", false);
            fDetail.ToolTip = "伏笔具体细节说明";
            forePanel.Children.Add(Dialogs.Label("新伏笔具体细节（标题 / 关联实体用中文或英文逗号隔开 / 埋设章 / 回收章）"));
            forePanel.Children.Add(fDetail);

            var foreActions = new WrapPanel { Margin = new Thickness(0, 6, 0, 12) };
            foreActions.Children.Add(advForeBtn);
            foreActions.Children.Add(resForeBtn);
            foreActions.Children.Add(delForeBtn);
            forePanel.Children.Add(foreActions);

            Action refreshForeshadows = () => {
                foreList.ItemsSource = book.Ledger.Foreshadows.Select(LedgerEngine.FormatForeshadowLine).ToList();
                refreshLedgerJson();
            };

            addForeBtn.Click += (s, e) => {
                string t = fTitle.Text.Trim();
                if (t.Length == 0) { status.Text = "请输入伏笔标题。"; return; }
                int planted, target;
                if (!int.TryParse(fPlant.Text.Trim(), out planted) || planted < 1) planted = chapterIndex + 1;
                if (!int.TryParse(fTarget.Text.Trim(), out target) || target < 0) target = 0;
                var ents = fEntities.Text.Split(new[] { ',', '，', '、', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToList();
                book.Ledger.Foreshadows.Add(new ForeshadowItem {
                    Id = LedgerEngine.NextForeshadowId(book.Ledger),
                    Title = t,
                    Detail = fDetail.Text.Trim(),
                    PlantedChapter = planted,
                    LastMentionedChapter = planted,
                    TargetChapter = target,
                    Status = "Planted",
                    Entities = ents
                });
                fTitle.Clear(); fDetail.Clear(); fEntities.Clear();
                refreshForeshadows();
                status.Text = "已新增伏笔并写入账本。";
            };
            advForeBtn.Click += (s, e) => {
                int idx = foreList.SelectedIndex;
                if (idx < 0 || idx >= book.Ledger.Foreshadows.Count) return;
                book.Ledger.Foreshadows[idx].Status = "Advancing";
                book.Ledger.Foreshadows[idx].LastMentionedChapter = chapterIndex + 1;
                refreshForeshadows();
                status.Text = "已标记为推进中。";
            };
            resForeBtn.Click += (s, e) => {
                int idx = foreList.SelectedIndex;
                if (idx < 0 || idx >= book.Ledger.Foreshadows.Count) return;
                book.Ledger.Foreshadows[idx].Status = "Resolved";
                book.Ledger.Foreshadows[idx].LastMentionedChapter = chapterIndex + 1;
                refreshForeshadows();
                status.Text = "已标记为已回收。";
            };
            delForeBtn.Click += (s, e) => {
                int idx = foreList.SelectedIndex;
                if (idx < 0 || idx >= book.Ledger.Foreshadows.Count) return;
                book.Ledger.Foreshadows.RemoveAt(idx);
                refreshForeshadows();
                status.Text = "已删除所选伏笔。";
            };

            forePanel.Children.Add(Dialogs.Label("分卷摘要 · 每卷 " + MemoryEngine.VolumeSpan + " 章，保留最近 " + MemoryEngine.RecentSummaryWindow + " 章"));
            var volBox = Dialogs.Input("", true);
            volBox.IsReadOnly = true;
            volBox.Height = 130;
            forePanel.Children.Add(volBox);

            Action refreshVolumes = () => {
                var savedSummaries = book.VolumeSummaries.Where(v => v != null).ToArray();
                if (savedSummaries.Length == 0) {
                    volBox.Text = "尚无分卷摘要。首卷可在写满 "
                        + (MemoryEngine.VolumeSpan + MemoryEngine.RecentSummaryWindow) + " 章后压缩。";
                } else {
                    volBox.Text = string.Join("\r\n\r\n", savedSummaries
                        .OrderBy(v => v.StartChapter)
                        .Select(v => "【第" + v.StartChapter + "–" + v.EndChapter + "章 · " + v.Title + "】\r\n" + v.Summary)
                        .ToArray());
                }
            };
            refreshForeshadows();
            refreshVolumes();

            var compressBtn = Dialogs.Button("用逻辑大脑压缩下一卷摘要", false);
            compressBtn.HorizontalAlignment = HorizontalAlignment.Left;
            compressBtn.Margin = new Thickness(0, 8, 0, 0);
            forePanel.Children.Add(compressBtn);

            compressBtn.Click += async (s, e) => {
                if (job != null || client == null) return;
                int startCh, endCh;
                string reason;
                if (!MemoryEngine.TryGetNextCompressibleVolume(book, out startCh, out endCh, out reason)) {
                    status.Text = reason;
                    return;
                }
                if (reason.Length > 0 && MessageBox.Show(window, reason + "\r\n\r\n继续压缩这一卷？",
                    "缺少章末摘要", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return;
                using (var cts = new CancellationTokenSource()) {
                    job = cts;
                    tabs.IsEnabled = false; saveBtn.IsEnabled = false; stopBtn.Visibility = Visibility.Visible;
                    status.Text = "正在用逻辑模型压缩第 " + startCh + "–" + endCh + " 章摘要…";
                    try {
                        string prompt = MemoryEngine.BuildVolumeCompressPrompt(book, startCh, endCh);
                        string compressed = await client.GenerateAsync(ModelRole.Logic, prompt, 768, new Progress<string>(m => status.Text = m), cts.Token);
                        cts.Token.ThrowIfCancellationRequested();
                        if (string.IsNullOrWhiteSpace(compressed)) {
                            status.Text = "逻辑模型返回空白卷摘要，请重试。";
                            return;
                        }
                        string reviewed = Dialogs.Review(window, "审阅第 " + startCh + "–" + endCh + " 章卷摘要",
                            compressed.Trim(), "卷摘要", false);
                        if (reviewed == null) {
                            status.Text = "已放弃本次卷摘要。";
                            return;
                        }
                        MemoryEngine.CommitVolumeSummary(library, book, new VolumeSummary {
                            StartChapter = startCh,
                            EndChapter = endCh,
                            Title = "第" + (book.VolumeSummaries.Count + 1) + "卷总述",
                            Summary = reviewed.Trim()
                        });
                        refreshVolumes();
                        status.Text = "已压缩并保存第 " + startCh + "–" + endCh + " 章卷摘要。";
                    } catch (OperationCanceledException) {
                        status.Text = "已停止压缩。";
                    } catch (Exception ex) {
                        status.Text = "压缩失败：" + ex.Message;
                    } finally {
                        job = null; tabs.IsEnabled = true; saveBtn.IsEnabled = true; stopBtn.Visibility = Visibility.Collapsed;
                    }
                }
            };

            // Tab 3: 本书质检规则与常驻铁律
            var qPanel = new StackPanel { Margin = new Thickness(12) };
            tabs.Items.Add(new TabItem {
                Header = "质检规则与铁律",
                Content = new ScrollViewer { Content = qPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            });

            qPanel.Children.Add(Dialogs.Label("本书单章字数验收区间（仅作用于「AI 写本章」整章验收；「接着正文续写」自动跳过字数下限）"));
            var numRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
            qPanel.Children.Add(numRow);

            numRow.Children.Add(Dialogs.Label("最小字数"));
            var minWordsInput = Dialogs.Input(book.Quality.MinWords.ToString(), false);
            minWordsInput.Width = 75; minWordsInput.Margin = new Thickness(6, 0, 14, 0);
            numRow.Children.Add(minWordsInput);

            numRow.Children.Add(Dialogs.Label("最大字数"));
            var maxWordsInput = Dialogs.Input(book.Quality.MaxWords.ToString(), false);
            maxWordsInput.Width = 75; maxWordsInput.Margin = new Thickness(6, 0, 14, 0);
            numRow.Children.Add(maxWordsInput);

            numRow.Children.Add(Dialogs.Label("段落上限"));
            var maxParaInput = Dialogs.Input(book.Quality.MaxParagraphLength.ToString(), false);
            maxParaInput.Width = 65; maxParaInput.Margin = new Thickness(6, 0, 14, 0);
            numRow.Children.Add(maxParaInput);

            numRow.Children.Add(Dialogs.Label("自动回炉上限(0–2)"));
            var retryInput = Dialogs.Input(book.Quality.MaxAutoRetries.ToString(), false);
            retryInput.Width = 50; retryInput.Margin = new Thickness(6, 0, 0, 0);
            numRow.Children.Add(retryInput);

            var cbPunct = new CheckBox { Content = "字数统计包含中文标点（剔除标题、空格与空行）", IsChecked = book.Quality.IncludePunctuation, Margin = new Thickness(0, 3, 0, 3) };
            var cbTitle = new CheckBox { Content = "统计正文时自动剥离首行章名标题", IsChecked = book.Quality.ExcludeFirstTitleLine, Margin = new Thickness(0, 3, 0, 3) };
            var cbMd = new CheckBox { Content = "硬拦截 Markdown 粗斜体、标题井号与代码围栏", IsChecked = book.Quality.BlockMarkdownFormatting, Margin = new Thickness(0, 3, 0, 3) };
            var cbTags = new CheckBox { Content = "硬拦截 .md 文件名与后台备注标签残留", IsChecked = book.Quality.BlockInternalTags, Margin = new Thickness(0, 3, 0, 3) };
            var cbAudit = new CheckBox { Content = "启用逻辑大脑审查（联合硬账本拦截矛盾并自动回炉）", IsChecked = book.Quality.EnableLogicAudit, Margin = new Thickness(0, 3, 0, 8) };
            qPanel.Children.Add(cbPunct);
            qPanel.Children.Add(cbTitle);
            qPanel.Children.Add(cbMd);
            qPanel.Children.Add(cbTags);
            qPanel.Children.Add(cbAudit);

            qPanel.Children.Add(Dialogs.Label("第一层常驻创作铁律（如无女主/多女主锁定、文风红线、禁打卡/禁硬卡点；留空则沿用故事创意）"));
            var constInput = Dialogs.Input(book.Constitution, true);
            constInput.Height = 110;
            qPanel.Children.Add(constInput);

            qPanel.Children.Add(Dialogs.Label("本书去 AI 味黑名单（一行一词，命中后将拦截回炉）"));
            var blInput = Dialogs.Input(string.Join("\r\n", (book.Quality.AiBlacklist ?? new List<string>()).ToArray()), true);
            blInput.Height = 135;
            qPanel.Children.Add(blInput);

            saveBtn.Click += (s, e) => {
                try {
                    int minW, maxW, maxP, retries;
                    if (!int.TryParse(minWordsInput.Text.Trim(), out minW) || minW < 100) throw new ArgumentException("最小字数请填不小于 100 的整数。");
                    if (!int.TryParse(maxWordsInput.Text.Trim(), out maxW) || maxW < minW) throw new ArgumentException("最大字数不能小于最小字数。");
                    if (!int.TryParse(maxParaInput.Text.Trim(), out maxP) || maxP < 40) throw new ArgumentException("段落上限请填不小于 40 的整数。");
                    if (!int.TryParse(retryInput.Text.Trim(), out retries) || retries < 0 || retries > 2) throw new ArgumentException("自动回炉上限范围为 0 到 2。");

                    StoryLedger parsedLedger = Library.Json().Deserialize<StoryLedger>(ledgerJsonBox.Text);
                    if (parsedLedger == null) throw new ArgumentException("账本 JSON 格式无效。");
                    parsedLedger.EnsureDefaults();
                    parsedLedger.Timeline.CurrentTime = timeInput.Text.Trim();
                    parsedLedger.Timeline.Location = locInput.Text.Trim();
                    parsedLedger.Timeline.CountdownName = cdNameInput.Text.Trim();
                    parsedLedger.Timeline.CountdownRemaining = cdRemInput.Text.Trim();

                    var blacklist = blInput.Text.Replace("\r\n", "\n").Split('\n')
                        .Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToList();

                    parsedLedger.RevisionId = Guid.NewGuid().ToString("N");
                    book.Ledger = parsedLedger;
                    book.Constitution = constInput.Text.Trim();
                    book.Quality.MinWords = minW;
                    book.Quality.MaxWords = maxW;
                    book.Quality.MaxParagraphLength = maxP;
                    book.Quality.MaxAutoRetries = retries;
                    book.Quality.IncludePunctuation = cbPunct.IsChecked == true;
                    book.Quality.ExcludeFirstTitleLine = cbTitle.IsChecked == true;
                    book.Quality.BlockMarkdownFormatting = cbMd.IsChecked == true;
                    book.Quality.BlockInternalTags = cbTags.IsChecked == true;
                    book.Quality.EnableLogicAudit = cbAudit.IsChecked == true;
                    book.Quality.AiBlacklist = blacklist;

                    library.Save(book);
                    window.DialogResult = true;
                } catch (Exception ex) {
                    MessageBox.Show(window, ex.Message, "保存账本与质检规则");
                }
            };

            window.ShowDialog();
        }
    }
}
