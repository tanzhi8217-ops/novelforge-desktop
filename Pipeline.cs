using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NovelForge {
    public sealed class PipelineResult {
        public ActionKind Kind { get; set; }
        public QualityMode Mode { get; set; }
        public bool Passed { get; set; }
        public bool PreflightBlocked { get; set; }
        public int Attempts { get; set; }
        public int RetriesUsed { get; set; }
        public string Draft { get; set; }
        public QualityReport Report { get; set; }
        public LedgerDelta ProposedDelta { get; set; }
        public StoryLedger ProposedLedger { get; set; }
        public List<string> LedgerDiffLines { get; set; }
        public MemoryAssemblyResult MemoryInfo { get; set; }

        public PipelineResult() {
            Draft = "";
            LedgerDiffLines = new List<string>();
        }

        public string FormatLedgerDiff() {
            if (LedgerDiffLines == null || LedgerDiffLines.Count == 0)
                return "本次未检测到需要入账的硬状态变动。";
            return string.Join("\r\n", LedgerDiffLines.ToArray());
        }
    }

    public sealed class UndoResult {
        public bool Undone { get; set; }
        public bool TextRestored { get; set; }
        public bool SummaryRestored { get; set; }
        public bool LedgerRestored { get; set; }
        public string Message { get; set; }

        public UndoResult() {
            Message = "";
        }
    }

    public static class GenerationPipeline {
        public static bool SameText(string first, string second) {
            string a = (first ?? "").Replace("\r\n", "\n").Trim();
            string b = (second ?? "").Replace("\r\n", "\n").Trim();
            return string.Equals(a, b, StringComparison.Ordinal);
        }

        public static async Task<PipelineResult> RunAsync(
            Library library,
            Book book,
            int chapterIndex,
            ActionKind kind,
            string wish,
            IModelClient client,
            IProgress<string> progress,
            CancellationToken token) {

            book.EnsureDefaults();
            QualityConfig cfg = book.Quality;
            QualityMode mode = kind == ActionKind.Continue ? QualityMode.Continuation : QualityMode.FullChapter;
            int maxRetries = Math.Max(0, Math.Min(2, cfg.MaxAutoRetries));

            // 写前细纲与要求预检：在调用执笔模型前拦截明确的已耗尽道具误用
            Report(progress, "写前细纲预检中…");
            QualityReport preflight = QualityChecker.CheckPreWrite(book, chapterIndex, wish, mode);
            if (!preflight.Passed) {
                return new PipelineResult {
                    Kind = kind,
                    Mode = mode,
                    Passed = false,
                    PreflightBlocked = true,
                    Attempts = 0,
                    RetriesUsed = 0,
                    Draft = "",
                    Report = preflight,
                    MemoryInfo = null
                };
            }

            MemoryAssemblyResult memory = MemoryEngine.Assemble(book, chapterIndex, kind, wish);
            string basePrompt = memory.Prompt;
            if (book.UseStyleExamples && library != null && (kind == ActionKind.Write || kind == ActionKind.Continue)) {
                var training = new Training(library.Root, book);
                basePrompt += training.ExamplesFor((wish ?? "") + " " + (book.Chapters[chapterIndex].Plan ?? ""));
            }

            string currentDraft = "";
            QualityReport lastReport = null;
            int attempts = 0;
            int retriesUsed = 0;

            for (int attempt = 0; attempt <= maxRetries; attempt++) {
                token.ThrowIfCancellationRequested();
                attempts = attempt + 1;

                if (attempt == 0) {
                    Report(progress, "执笔生成中 · " + client.Describe(ModelRole.Writer) + "…");
                    currentDraft = await client.GenerateAsync(ModelRole.Writer, basePrompt, 1536, progress, token);
                } else {
                    retriesUsed = attempt;
                    Report(progress, "触发硬质检回炉（第 " + attempt + "/" + maxRetries + " 次重写）· " + client.Describe(ModelRole.Writer) + "…");
                    string revisePrompt = BuildRetryPrompt(book, chapterIndex, mode, currentDraft, lastReport, wish);
                    currentDraft = await client.GenerateAsync(ModelRole.Writer, revisePrompt, 1536, progress, token);
                }

                token.ThrowIfCancellationRequested();
                currentDraft = (currentDraft ?? "").Trim();

                lastReport = QualityChecker.CheckDeterministic(book, chapterIndex, currentDraft, mode);

                if (cfg.EnableLogicAudit) {
                    Report(progress, "逻辑审查中 · " + client.Describe(ModelRole.Logic) + "…");
                    string auditPrompt = QualityChecker.BuildLogicAuditPrompt(book, chapterIndex, currentDraft, mode);
                    try {
                        string auditRaw = await client.GenerateAsync(ModelRole.Logic, auditPrompt, 512, progress, token);
                        QualityChecker.MergeLogicAudit(lastReport, auditRaw);
                    } catch (OperationCanceledException) {
                        throw;
                    } catch (Exception ex) {
                        // Fail-closed：绝不静默放行，记录明确失败
                        QualityChecker.AddLogicAuditException(lastReport, ex);
                    }
                }

                if (lastReport.Passed) {
                    break;
                }

                // 若草稿本身已通过本地硬质检，仅因逻辑审查服务异常或返回非 JSON 导致失败，不再无意义重跑执笔模型
                if (lastReport.HasOnlyLogicAuditFailures()) {
                    break;
                }
            }

            var result = new PipelineResult {
                Kind = kind,
                Mode = mode,
                Passed = lastReport != null && lastReport.Passed,
                PreflightBlocked = false,
                Attempts = attempts,
                RetriesUsed = retriesUsed,
                Draft = currentDraft,
                Report = lastReport,
                MemoryInfo = memory
            };

            if (!string.IsNullOrWhiteSpace(currentDraft) && result.Passed) {
                await PopulateProposedLedgerAsync(book, chapterIndex, kind, currentDraft, client, progress, token, result);
            } else if (!result.Passed) {
                PreserveFailedDraft(library, book, chapterIndex, currentDraft, lastReport);
            }

            return result;
        }

        // 作者在审阅框中人工改稿或修复失败草稿后：重新执行硬质检 + 逻辑审查，通过后基于修改后的新正文重新提取候选账本变动
        public static async Task<PipelineResult> RevalidateEditedDraftAsync(
            Book book,
            int chapterIndex,
            ActionKind kind,
            string editedDraft,
            IModelClient client,
            IProgress<string> progress,
            CancellationToken token) {

            book.EnsureDefaults();
            QualityConfig cfg = book.Quality;
            QualityMode mode = kind == ActionKind.Continue ? QualityMode.Continuation : QualityMode.FullChapter;
            string trimmed = (editedDraft ?? "").Trim();

            Report(progress, "正在对修改后的草稿执行硬质检…");
            QualityReport report = QualityChecker.CheckDeterministic(book, chapterIndex, trimmed, mode);

            if (cfg.EnableLogicAudit) {
                if (client == null) {
                    QualityChecker.AddLogicAuditException(report, new InvalidOperationException("未提供逻辑审查客户端。"));
                } else {
                    Report(progress, "正在对修改后的草稿执行逻辑审查 · " + client.Describe(ModelRole.Logic) + "…");
                    string auditPrompt = QualityChecker.BuildLogicAuditPrompt(book, chapterIndex, trimmed, mode);
                    try {
                        string auditRaw = await client.GenerateAsync(ModelRole.Logic, auditPrompt, 512, progress, token);
                        QualityChecker.MergeLogicAudit(report, auditRaw);
                    } catch (OperationCanceledException) {
                        throw;
                    } catch (Exception ex) {
                        QualityChecker.AddLogicAuditException(report, ex);
                    }
                }
            }

            var result = new PipelineResult {
                Kind = kind,
                Mode = mode,
                Passed = report.Passed,
                PreflightBlocked = false,
                Attempts = 1,
                RetriesUsed = 0,
                Draft = trimmed,
                Report = report
            };

            if (result.Passed && !string.IsNullOrWhiteSpace(trimmed) && client != null) {
                await PopulateProposedLedgerAsync(book, chapterIndex, kind, trimmed, client, progress, token, result);
            }

            return result;
        }

        static async Task PopulateProposedLedgerAsync(
            Book book,
            int chapterIndex,
            ActionKind kind,
            string draftText,
            IModelClient client,
            IProgress<string> progress,
            CancellationToken token,
            PipelineResult result) {

            Report(progress, "提取状态账本变动 · " + client.Describe(ModelRole.Logic) + "…");
            string textForLedger = kind == ActionKind.Continue && !string.IsNullOrWhiteSpace(book.Chapters[chapterIndex].Text)
                ? book.Chapters[chapterIndex].Text.TrimEnd() + "\r\n\r\n" + draftText
                : draftText;
            try {
                string deltaPrompt = LedgerEngine.BuildExtractDeltaPrompt(book, chapterIndex, textForLedger);
                string deltaRaw = await client.GenerateAsync(ModelRole.Logic, deltaPrompt, 768, progress, token);
                LedgerDelta delta = LedgerEngine.ParseDelta(deltaRaw);
                LedgerApplyResult applied = LedgerEngine.ApplyDelta(book.Ledger, delta, chapterIndex + 1);
                result.ProposedDelta = delta;
                result.ProposedLedger = applied.UpdatedLedger;
                result.LedgerDiffLines = applied.DiffLines;
            } catch (OperationCanceledException) {
                throw;
            } catch {
                result.ProposedDelta = null;
                result.ProposedLedger = null;
                result.LedgerDiffLines = new List<string>();
                result.Report.Issues.Add(new QualityIssue {
                    Severity = "warn",
                    Category = "LedgerUnavailable",
                    Detail = "此次未能取得有效的账本变动。采纳正文前，可重新验收提取，或在「账本与质检」里手工记录。"
                });
            }
        }

        static void Report(IProgress<string> progress, string message) {
            if (progress != null) progress.Report(message);
        }

        public static string BuildRetryPrompt(
            Book book,
            int chapterIndex,
            QualityMode mode,
            string failedDraft,
            QualityReport report,
            string wish) {

            var sb = new StringBuilder();
            sb.AppendLine("你是一名专业中文网文执笔作者。上一版草稿未通过硬质检与逻辑审查，请严格按照下方违规清单直接重写并输出修正后的纯白话正文。");
            sb.AppendLine("强约束：只输出修改后的小说正文，严禁输出解释、修改说明、章标题、后台标注或 Markdown 粗斜体/井号。");
            sb.AppendLine();
            sb.AppendLine("【必须全部修复的违规项】");
            List<QualityIssue> hards = report.HardIssues();
            for (int i = 0; i < hards.Count; i++) {
                sb.AppendLine((i + 1) + ". [" + hards[i].Category + "] " + hards[i].Detail);
                if (!string.IsNullOrWhiteSpace(hards[i].FixHint)) {
                    sb.AppendLine("   修改要求：" + hards[i].FixHint);
                }
            }
            sb.AppendLine();
            if (mode == QualityMode.FullChapter) {
                sb.AppendLine("【目标字数】严格落在 " + book.Quality.MinWords + "–" + book.Quality.MaxWords + " 字（含标点，不含标题和空行）。");
            } else {
                sb.AppendLine("【任务类型】短段续写，仅输出接续已有正文的新段落。");
            }
            string ledgerBlock = LedgerEngine.FormatLedgerForPrompt(book.Ledger, false);
            if (!string.IsNullOrWhiteSpace(ledgerBlock)) {
                sb.AppendLine();
                sb.AppendLine("【不可违背的硬状态账本】");
                sb.AppendLine(ledgerBlock);
            }
            if (!string.IsNullOrWhiteSpace(book.Chapters[chapterIndex].Plan)) {
                sb.AppendLine();
                sb.AppendLine("【本章细纲】");
                sb.AppendLine(book.Chapters[chapterIndex].Plan);
            }
            if (!string.IsNullOrWhiteSpace(wish)) {
                sb.AppendLine();
                sb.AppendLine("【作者补充要求】" + wish);
            }
            sb.AppendLine();
            sb.AppendLine("【需要修正的原草稿】");
            sb.AppendLine(failedDraft ?? "");
            return sb.ToString();
        }

        public static void PreserveFailedDraft(Library library, Book book, int chapterIndex, string failedDraft, QualityReport report) {
            Chapter c = book.Chapters[chapterIndex];
            c.FailedDraft = failedDraft ?? "";
            c.FailedDraftIsContinuation = report != null && report.Mode == QualityMode.Continuation;
            c.FailedReport = report != null ? report.FormatSummary() : "质检未通过。";
            if (library != null) {
                library.Save(book);
            }
        }

        // 受保护的流水线采纳入口：
        // 1) 禁止将“修改后的正文”与“修改前的旧候选账本/摘要”一起写入；
        // 2) 禁止任何未通过硬质检（及已启用的逻辑审查）的草稿或人工改稿绕过门禁直接采纳。
        public static void CommitPipelineAcceptance(
            Library library,
            Book book,
            int chapterIndex,
            PipelineResult verifiedResult,
            string finalText,
            bool applyLedger) {

            if (verifiedResult == null) throw new ArgumentNullException("verifiedResult");
            book.EnsureDefaults();
            string cleaned = (finalText ?? "").Trim();
            if (cleaned.Length == 0) throw new ArgumentException("采纳的正文不能为空。");

            bool edited = !SameText(verifiedResult.Draft, cleaned);
            if (edited) {
                if (applyLedger) {
                    throw new InvalidOperationException("正文已修改，禁止沿用修改前的候选账本与摘要；请先重新验收并重新提取候选变动。");
                }
                QualityReport detEdited = QualityChecker.CheckDeterministic(book, chapterIndex, cleaned, verifiedResult.Mode);
                if (!detEdited.Passed) {
                    throw new InvalidOperationException("修改后的草稿未通过硬质检，禁止采纳：\r\n" + detEdited.FormatSummary());
                }
                if (book.Quality.EnableLogicAudit) {
                    throw new InvalidOperationException("本书已启用逻辑审查，修改后的草稿必须先重新验收通过后才能采纳。");
                }
            } else {
                if (!verifiedResult.Passed) {
                    throw new InvalidOperationException("草稿尚未通过硬质检或逻辑审查，禁止直接采纳。请先修改并重新验收。");
                }
                QualityReport detCurrent = QualityChecker.CheckDeterministic(book, chapterIndex, cleaned, verifiedResult.Mode);
                if (!detCurrent.Passed) {
                    throw new InvalidOperationException("草稿未通过当前硬质检，禁止采纳：\r\n" + detCurrent.FormatSummary());
                }
                if (book.Quality.EnableLogicAudit && (verifiedResult.Report == null || !verifiedResult.Report.LogicAuditExecuted)) {
                    throw new InvalidOperationException("本书已启用逻辑审查，未完成有效逻辑审查的草稿禁止采纳。");
                }
            }

            if (applyLedger && verifiedResult.ProposedLedger == null) {
                throw new InvalidOperationException("当前没有与最新正文匹配的候选账本变动，无法同步入账；请先重新验收并提取变动。");
            }

            string summaryToApply = (applyLedger && verifiedResult.ProposedDelta != null && !string.IsNullOrWhiteSpace(verifiedResult.ProposedDelta.Summary))
                ? verifiedResult.ProposedDelta.Summary
                : null;

            CommitAcceptance(
                library,
                book,
                chapterIndex,
                verifiedResult.Kind,
                cleaned,
                applyLedger ? verifiedResult.ProposedLedger : null,
                summaryToApply,
                applyLedger);
        }

        public static void CommitAcceptance(
            Library library,
            Book book,
            int chapterIndex,
            ActionKind kind,
            string acceptedText,
            StoryLedger acceptedLedger,
            string acceptedSummary,
            bool applyLedger) {

            book.EnsureDefaults();
            Chapter c = book.Chapters[chapterIndex];
            string cleaned = (acceptedText ?? "").Trim();
            if (cleaned.Length == 0) throw new ArgumentException("采纳的正文不能为空。");

            string oldText = c.Text;
            string oldPrev = c.Previous;
            string oldSummary = c.Summary;
            string oldPrevSummary = c.PreviousSummary;
            bool oldHasPrevSummary = c.HasPreviousSummary;
            string oldFailedDraft = c.FailedDraft;
            string oldFailedReport = c.FailedReport;
            bool oldFailedContinuation = c.FailedDraftIsContinuation;
            string oldPrevLedgerJson = c.PreviousLedgerJson;
            string oldCommittedRev = c.CommittedLedgerRevision;
            StoryLedger oldLedger = book.Ledger.Clone();

            try {
                c.Previous = oldText;
                if (kind == ActionKind.Continue) {
                    c.Text = string.IsNullOrWhiteSpace(oldText) ? cleaned : oldText.TrimEnd() + "\r\n\r\n" + cleaned;
                } else {
                    c.Text = cleaned;
                }
                c.FailedDraft = "";
                c.FailedReport = "";
                c.FailedDraftIsContinuation = false;

                if (applyLedger && acceptedLedger != null) {
                    c.PreviousLedgerJson = Library.Json().Serialize(oldLedger);
                    StoryLedger nextLedger = acceptedLedger.Clone();
                    string newRev = Guid.NewGuid().ToString("N");
                    nextLedger.RevisionId = newRev;
                    nextLedger.LastUpdatedChapter = Math.Max(nextLedger.LastUpdatedChapter, chapterIndex + 1);
                    book.Ledger = nextLedger;
                    c.CommittedLedgerRevision = newRev;
                } else {
                    c.PreviousLedgerJson = null;
                    c.CommittedLedgerRevision = "";
                }

                if (applyLedger && !string.IsNullOrWhiteSpace(acceptedSummary)) {
                    c.PreviousSummary = oldSummary;
                    c.HasPreviousSummary = true;
                    c.Summary = acceptedSummary.Trim();
                } else {
                    c.PreviousSummary = null;
                    c.HasPreviousSummary = false;
                }

                if (library != null) {
                    library.Save(book);
                }
            } catch {
                c.Text = oldText;
                c.Previous = oldPrev;
                c.Summary = oldSummary;
                c.PreviousSummary = oldPrevSummary;
                c.HasPreviousSummary = oldHasPrevSummary;
                c.FailedDraft = oldFailedDraft;
                c.FailedReport = oldFailedReport;
                c.FailedDraftIsContinuation = oldFailedContinuation;
                c.PreviousLedgerJson = oldPrevLedgerJson;
                c.CommittedLedgerRevision = oldCommittedRev;
                book.Ledger = oldLedger;
                throw;
            }
        }

        public static bool UndoLastAcceptance(Library library, Book book, int chapterIndex) {
            return UndoLastAcceptanceWithDetails(library, book, chapterIndex).Undone;
        }

        // 撤回本章上次采纳：
        // 1) 同步恢复正文与之前的 Summary；
        // 2) 仅当全书账本当前 RevisionId 与本章 CommittedLedgerRevision 精确匹配（即本章为最新一次账本变更）时，才回滚全书账本；
        //    若后续章节或手工编辑已推进全书账本，则保留最新全书账本不跨章回退。
        public static UndoResult UndoLastAcceptanceWithDetails(Library library, Book book, int chapterIndex) {
            book.EnsureDefaults();
            Chapter c = book.Chapters[chapterIndex];
            if (c.Previous == null) {
                return new UndoResult { Undone = false, Message = "本章没有可撤回的写入记录。" };
            }

            string oldText = c.Text;
            string oldPrev = c.Previous;
            string oldSummary = c.Summary;
            string oldPrevSummary = c.PreviousSummary;
            bool oldHasPrevSummary = c.HasPreviousSummary;
            string oldPrevLedger = c.PreviousLedgerJson;
            string oldCommittedRev = c.CommittedLedgerRevision;
            StoryLedger oldLedger = book.Ledger.Clone();

            bool summaryRestored = false;
            bool ledgerRestored = false;
            bool ledgerSkippedDueToMismatch = false;

            try {
                c.Text = c.Previous;
                c.Previous = null;

                if (c.HasPreviousSummary) {
                    c.Summary = c.PreviousSummary ?? "";
                    c.PreviousSummary = null;
                    c.HasPreviousSummary = false;
                    summaryRestored = true;
                }

                if (!string.IsNullOrWhiteSpace(c.PreviousLedgerJson)) {
                    bool revisionMatches = !string.IsNullOrWhiteSpace(c.CommittedLedgerRevision)
                        && string.Equals(book.Ledger.RevisionId ?? "", c.CommittedLedgerRevision, StringComparison.Ordinal);

                    if (revisionMatches) {
                        StoryLedger restored = Library.Json().Deserialize<StoryLedger>(c.PreviousLedgerJson);
                        if (restored != null) {
                            restored.EnsureDefaults();
                            book.Ledger = restored;
                            ledgerRestored = true;
                        }
                    } else {
                        ledgerSkippedDueToMismatch = true;
                    }
                    c.PreviousLedgerJson = null;
                    c.CommittedLedgerRevision = "";
                }

                if (library != null) {
                    library.Save(book);
                }

                string msg;
                if (ledgerRestored) {
                    msg = summaryRestored ? "已撤回本章正文、摘要，并回滚最新硬账本快照" : "已撤回本章正文并回滚最新硬账本快照";
                } else if (ledgerSkippedDueToMismatch) {
                    msg = summaryRestored
                        ? "已撤回本章正文与摘要；因后续已有更新的账本提交，全书硬账本保持最新状态未回滚"
                        : "已撤回本章正文；因后续已有更新的账本提交，全书硬账本保持最新状态未回滚";
                } else {
                    msg = summaryRestored ? "已撤回本章正文与摘要" : "已撤回本章正文";
                }

                return new UndoResult {
                    Undone = true,
                    TextRestored = true,
                    SummaryRestored = summaryRestored,
                    LedgerRestored = ledgerRestored,
                    Message = msg
                };
            } catch {
                c.Text = oldText;
                c.Previous = oldPrev;
                c.Summary = oldSummary;
                c.PreviousSummary = oldPrevSummary;
                c.HasPreviousSummary = oldHasPrevSummary;
                c.PreviousLedgerJson = oldPrevLedger;
                c.CommittedLedgerRevision = oldCommittedRev;
                book.Ledger = oldLedger;
                throw;
            }
        }
    }
}
