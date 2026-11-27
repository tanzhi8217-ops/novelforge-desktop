using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace NovelForge {
    public sealed class MemoryAssemblyResult {
        public string Prompt { get; set; }
        public int TotalChars { get; set; }
        public int Layer1Chars { get; set; }
        public int Layer2Chars { get; set; }
        public int Layer3Chars { get; set; }
        public int Layer4Chars { get; set; }
        public List<string> RecalledForeshadowIds { get; set; }
        public List<int> RecalledChapters { get; set; }

        public MemoryAssemblyResult() {
            Prompt = "";
            RecalledForeshadowIds = new List<string>();
            RecalledChapters = new List<int>();
        }
    }

    public static class MemoryEngine {
        public const int VolumeSpan = 25;
        public const int RecentSummaryWindow = 5;
        public const int PreviousTailChars = 500;
        public const int Layer1Budget = 1500;
        public const int Layer2Budget = 2000;
        public const int Layer3Budget = 3200;
        public const int Layer4Budget = 2400;

        public static bool TryGetNextCompressibleVolume(Book book, out int startChapter, out int endChapter, out string reason) {
            int covered = book.VolumeSummaries == null ? 0 : book.VolumeSummaries
                .Where(v => v != null && v.StartChapter > 0 && v.EndChapter >= v.StartChapter)
                .Select(v => v.EndChapter).DefaultIfEmpty(0).Max();
            startChapter = covered + 1;
            endChapter = startChapter + VolumeSpan - 1;
            int completed = book.Chapters.TakeWhile(ch => ch != null &&
                (!string.IsNullOrWhiteSpace(ch.Text) || !string.IsNullOrWhiteSpace(ch.Summary))).Count();
            int remaining = endChapter + RecentSummaryWindow - completed;
            if (remaining > 0) {
                reason = "还差 " + remaining + " 章有效正文或摘要。每卷需满 " + VolumeSpan
                    + " 章，并保留最近 " + RecentSummaryWindow + " 章。";
                return false;
            }

            var missing = Enumerable.Range(startChapter, VolumeSpan)
                .Where(ch => string.IsNullOrWhiteSpace(book.Chapters[ch - 1].Summary)).ToArray();
            if (missing.Length == VolumeSpan) {
                reason = "第 " + startChapter + "–" + endChapter + " 章缺少章末摘要，请先从正文提取摘要。";
                return false;
            }
            reason = missing.Length == 0 ? "" : "以下章节缺少章末摘要：" + string.Join("、", missing)
                + "。卷摘要只使用已有的章末摘要。";
            return true;
        }

        public static void CommitVolumeSummary(Library library, Book book, VolumeSummary summary) {
            if (summary == null || string.IsNullOrWhiteSpace(summary.Summary))
                throw new ArgumentException("请填写卷摘要。", "summary");

            int startChapter, endChapter;
            string reason;
            if (!TryGetNextCompressibleVolume(book, out startChapter, out endChapter, out reason))
                throw new InvalidOperationException(reason);
            if (summary.StartChapter != startChapter || summary.EndChapter != endChapter)
                throw new InvalidOperationException("卷摘要章号已变化，请重新压缩。");

            book.VolumeSummaries.Add(summary);
            try {
                library.Save(book);
            } catch {
                book.VolumeSummaries.Remove(summary);
                throw;
            }
        }

        static string Slice(string s, int max, bool end) {
            s = (s ?? "").Trim();
            if (max <= 0 || s.Length <= max) return s;
            int cut = end ? s.Length - max : max;
            if (cut > 0 && cut < s.Length && char.IsLowSurrogate(s[cut])) cut += end ? 1 : -1;
            return end ? "…" + s.Substring(cut) : s.Substring(0, cut) + "…";
        }

        public static MemoryAssemblyResult Assemble(Book book, int index, ActionKind task, string wish) {
            book.EnsureDefaults();
            Chapter c = book.Chapters[index];
            int chapterNum = index + 1;

            var result = new MemoryAssemblyResult();
            var sb = new StringBuilder();

            sb.AppendLine("你是中文长篇小说作者。直接交付中文写作结果。不要使用工具、浏览网页、访问或修改文件。");
            sb.AppendLine(TaskInstruction(book, task));
            sb.AppendLine("写正文时使用小说纯白话自然段，严禁输出章标题、编者按、后台标注、.md 文件名或任何 Markdown 粗斜体/井号格式。");

            // Layer 1: 常驻宪法
            var l1 = new StringBuilder();
            AppendBlock(l1, "书名", book.Title, 120);
            AppendBlock(l1, "题材", book.Genre, 120);
            if (book.TargetChapters > 0) AppendBlock(l1, "全书预计章数", book.TargetChapters.ToString(), 20);
            string constitution = !string.IsNullOrWhiteSpace(book.Constitution)
                ? book.Constitution
                : book.Premise;
            AppendBlock(l1, "常驻创作铁律与故事创意", constitution, 900);
            if (!string.IsNullOrWhiteSpace(book.Constitution) && !string.IsNullOrWhiteSpace(book.Premise)) {
                AppendBlock(l1, "故事创意补充", book.Premise, 350);
            }
            if (task == ActionKind.Outline || task == ActionKind.World || task == ActionKind.Cast) {
                AppendBlock(l1, "现有全书大纲", book.Outline, 3000);
                AppendBlock(l1, "现有世界规则", book.World, 2000);
                AppendBlock(l1, "现有人物档案", book.Cast, 2000);
                AppendBlock(l1, "现有伏笔记录", book.Threads, 1500);
            } else {
                AppendBlock(l1, task == ActionKind.Check ? "全书主线规划（非已发生事实）" : "全书主线骨架", book.Outline, 550);
            }
            string l1Text = Slice(l1.ToString(), task == ActionKind.Outline || task == ActionKind.World || task == ActionKind.Cast ? 8000 : Layer1Budget, false);
            result.Layer1Chars = l1Text.Length;
            if (l1Text.Length > 0) {
                sb.AppendLine().AppendLine("=== 第一层：常驻宪法 ===").AppendLine(l1Text);
            }

            if (task == ActionKind.Outline || task == ActionKind.World || task == ActionKind.Cast) {
                if (!string.IsNullOrWhiteSpace(wish)) {
                    sb.AppendLine().AppendLine("【本次要求】").AppendLine(Slice(wish, 2000, false));
                }
                result.Prompt = sb.ToString().Trim();
                result.TotalChars = result.Prompt.Length;
                return result;
            }

            int recentStart = Math.Max(0, index - RecentSummaryWindow);

            // Layer 2: 分卷压缩层
            var l2 = new StringBuilder();
            if (recentStart > 0) {
                List<VolumeSummary> vols = CollectVolumeSummaries(book, recentStart);
                for (int i = 0; i < vols.Count; i++) {
                    VolumeSummary v = vols[i];
                    string head = "第" + v.StartChapter + "–" + v.EndChapter + "章"
                        + (string.IsNullOrWhiteSpace(v.Title) ? "" : " · " + v.Title);
                    l2.AppendLine("[" + head + "] " + Slice(v.Summary, 400, false));
                }
            }
            string l2Text = Slice(l2.ToString(), Layer2Budget, true);
            result.Layer2Chars = l2Text.Length;
            if (l2Text.Length > 0) {
                sb.AppendLine().AppendLine("=== 第二层：分卷压缩记忆 ===").AppendLine(l2Text);
            }

            // Layer 3: 近期强记忆 + 硬状态账本基线
            var l3 = new StringBuilder();
            string ledgerBlock = LedgerEngine.FormatLedgerForPrompt(book.Ledger, false);
            if (!string.IsNullOrWhiteSpace(ledgerBlock)) {
                l3.AppendLine("【当前硬状态账本基线（严禁违背）】");
                l3.AppendLine(Slice(ledgerBlock, 1400, false));
            } else if (!string.IsNullOrWhiteSpace(book.Timeline)) {
                AppendBlock(l3, "作者确认的时间线", book.Timeline, 600);
            }

            for (int i = recentStart; i < index; i++) {
                if (!string.IsNullOrWhiteSpace(book.Chapters[i].Summary)) {
                    l3.AppendLine("【第" + (i + 1) + "章摘要】" + Slice(book.Chapters[i].Summary, 240, false));
                }
            }

            if (index > 0 && !string.IsNullOrWhiteSpace(book.Chapters[index - 1].Text)) {
                l3.AppendLine("【上一章结尾原句（用于动作与场景无缝衔接）】");
                l3.AppendLine(Slice(book.Chapters[index - 1].Text, PreviousTailChars, true));
            }
            string l3Text = Slice(l3.ToString(), Layer3Budget, false);
            result.Layer3Chars = l3Text.Length;
            if (l3Text.Length > 0) {
                sb.AppendLine().AppendLine("=== 第三层：近期强记忆与硬状态账本 ===").AppendLine(l3Text);
            }

            // Layer 4: 精准实体与未回收伏笔召回
            string query = (c.Title ?? "") + "\n" + (c.Plan ?? "") + "\n" + (wish ?? "");
            if (task == ActionKind.Check || task == ActionKind.Continue) {
                query += "\n" + Slice(c.Text, 1200, true);
            }

            var l4 = new StringBuilder();

            List<ForeshadowItem> recalledForeshadows = RecallForeshadows(book, chapterNum, query);
            if (recalledForeshadows.Count > 0) {
                l4.AppendLine("【精准召回的未回收伏笔】");
                for (int i = 0; i < recalledForeshadows.Count; i++) {
                    ForeshadowItem f = recalledForeshadows[i];
                    if (!string.IsNullOrWhiteSpace(f.Id)) result.RecalledForeshadowIds.Add(f.Id);
                    else result.RecalledForeshadowIds.Add(f.Title);
                    l4.AppendLine(LedgerEngine.FormatForeshadowLine(f));
                }
            }

            var recalledChapterIndices = new List<int>();
            for (int i = 0; i < recalledForeshadows.Count; i++) {
                int srcIdx = recalledForeshadows[i].PlantedChapter - 1;
                if (srcIdx >= 0 && srcIdx < recentStart && !string.IsNullOrWhiteSpace(book.Chapters[srcIdx].Summary)) {
                    if (!recalledChapterIndices.Contains(srcIdx)) recalledChapterIndices.Add(srcIdx);
                }
            }
            foreach (int oldIdx in Planning.Related(book, recentStart, query)) {
                if (!recalledChapterIndices.Contains(oldIdx)) recalledChapterIndices.Add(oldIdx);
            }
            recalledChapterIndices.Sort();
            if (recalledChapterIndices.Count > 5) {
                recalledChapterIndices = recalledChapterIndices.Take(5).ToList();
            }
            if (recalledChapterIndices.Count > 0) {
                l4.AppendLine("【跨章精准召回的历史事实】");
                for (int i = 0; i < recalledChapterIndices.Count; i++) {
                    int ci = recalledChapterIndices[i];
                    result.RecalledChapters.Add(ci + 1);
                    l4.AppendLine("- 第" + (ci + 1) + "章（" + (book.Chapters[ci].Title ?? "") + "）：" + Slice(book.Chapters[ci].Summary, 260, false));
                }
            }

            string relevantCast = ExtractRelevantParagraphs(book.Cast, query, 700);
            if (!string.IsNullOrWhiteSpace(relevantCast)) {
                l4.AppendLine("【本章相关人物档案】");
                l4.AppendLine(relevantCast);
            }
            string relevantWorld = ExtractRelevantParagraphs(book.World, query, 550);
            if (!string.IsNullOrWhiteSpace(relevantWorld)) {
                l4.AppendLine("【本章相关世界规则】");
                l4.AppendLine(relevantWorld);
            }
            string relevantThreads = ExtractRelevantParagraphs(book.Threads, query, 450);
            if (!string.IsNullOrWhiteSpace(relevantThreads)) {
                l4.AppendLine("【相关旧版伏笔备忘】");
                l4.AppendLine(relevantThreads);
            }

            string l4Text = Slice(l4.ToString(), Layer4Budget, false);
            result.Layer4Chars = l4Text.Length;
            if (l4Text.Length > 0) {
                sb.AppendLine().AppendLine("=== 第四层：精准实体与历史伏笔召回 ===").AppendLine(l4Text);
            }

            // 本章执行区
            sb.AppendLine().AppendLine("=== 本章写作指令 ===");
            sb.AppendLine("【当前章】第" + chapterNum + "章 " + (c.Title ?? ""));
            if (!string.IsNullOrWhiteSpace(c.Plan)) {
                sb.AppendLine("【本章细纲】");
                sb.AppendLine(Slice(c.Plan, 1600, false));
            }
            if (index + 1 < book.Chapters.Count && !string.IsNullOrWhiteSpace(book.Chapters[index + 1].Plan)
                && (task == ActionKind.Write || task == ActionKind.Continue)) {
                sb.AppendLine("【下一章开头参考（仅用于章尾自然过渡，严禁提前剧透或生硬卡点）】");
                sb.AppendLine(Slice(book.Chapters[index + 1].Plan, 200, false));
            }
            if (task == ActionKind.Continue) {
                sb.AppendLine("【本章已有正文末段（紧接此处续写，不要重复前文）】");
                sb.AppendLine(Slice(c.Text, 1800, true));
            } else if (task == ActionKind.Summary || task == ActionKind.Check) {
                sb.AppendLine("【本章待处理正文】");
                sb.AppendLine(Slice(c.Text, 12000, false));
            }
            if (!string.IsNullOrWhiteSpace(wish)) {
                sb.AppendLine("【本次具体要求】");
                sb.AppendLine(Slice(wish, 1000, false));
            }

            result.Prompt = sb.ToString().Trim();
            result.TotalChars = result.Prompt.Length;
            return result;
        }

        static string TaskInstruction(Book book, ActionKind task) {
            QualityConfig q = book.Quality ?? new QualityConfig();
            switch (task) {
                case ActionKind.Write:
                    return "按常驻铁律、硬状态账本和本章细纲创作完整正文。正文严格控制在 "
                        + q.MinWords + "–" + q.MaxWords + " 字（含标点，剔除标题和空行）。严禁使用账本中已耗尽的道具。";
                case ActionKind.Continue:
                    return "承接本章已有正文的最后一句，只写新增的后续短段落，避免重复已有内容，严禁使用账本中已耗尽的道具。";
                case ActionKind.Outline:
                    return "拟全书大纲，按卷或阶段写清目标、阻力、选择、造成的局势变化和结局。列出关键伏笔及预计回收阶段。";
                case ActionKind.Plan:
                    return "为当前章节写场景细纲，给出视角、行动、阻力、选择、结果与章末衔接，不得违背当前硬状态账本。";
                case ActionKind.Summary:
                    return "将本章已发生的事实浓缩为150字内的章末摘要。写清时间地点、人物去向、关键物品消耗、状态变化与未解问题。不要把猜测写成事实。";
                case ActionKind.World:
                    return "拟本书的世界设定。写清时代、主要地点、足以约束剧情的社会规则或能力边界，以及违反规则的代价。";
                case ActionKind.Cast:
                    return "拟主要人物档案。分别写明身份、目标、动机、底线、关键关系、秘密和人物在结局的变化。使用易区分的姓名。";
                case ActionKind.ChapterBatch:
                    return "按照本次要求逐章拟分章细纲。给出视角、章目标、行动、阻力、结果和章末承接。保持因果相连且贴合当前账本状态。";
                case ActionKind.Check:
                    return "核对待检查正文与硬状态账本、已确认的往事、人物和世界设定。逐项列出有根据的时间、地点、人物状态、已耗尽道具误用和伏笔冲突，指出正文依据及修改建议。";
                default:
                    return "按要求交付中文小说内容。";
            }
        }

        static void AppendBlock(StringBuilder sb, string label, string value, int limit) {
            if (string.IsNullOrWhiteSpace(value)) return;
            sb.AppendLine("【" + label + "】");
            sb.AppendLine(Slice(value, limit, false));
        }

        static List<VolumeSummary> CollectVolumeSummaries(Book book, int beforeChapterIndex) {
            var list = new List<VolumeSummary>();
            if (book.VolumeSummaries != null) {
                for (int i = 0; i < book.VolumeSummaries.Count; i++) {
                    VolumeSummary v = book.VolumeSummaries[i];
                    if (v != null && v.EndChapter <= beforeChapterIndex && !string.IsNullOrWhiteSpace(v.Summary)) {
                        list.Add(v);
                    }
                }
            }
            list = list.OrderBy(v => v.StartChapter).ToList();

            int coveredUpTo = list.Count > 0 ? list[list.Count - 1].EndChapter : 0;
            for (int start = coveredUpTo + 1; start <= beforeChapterIndex; start += VolumeSpan) {
                int end = Math.Min(beforeChapterIndex, start + VolumeSpan - 1);
                var pieces = new List<string>();
                for (int ch = start; ch <= end; ch++) {
                    string sum = (book.Chapters[ch - 1].Summary ?? "").Trim();
                    if (sum.Length > 0) pieces.Add("第" + ch + "章:" + Slice(sum, 40, false));
                }
                if (pieces.Count > 0) {
                    list.Add(new VolumeSummary {
                        StartChapter = start,
                        EndChapter = end,
                        Title = "自动压缩卷",
                        Summary = Slice(string.Join("；", pieces.ToArray()), 360, false)
                    });
                }
            }
            return list;
        }

        public static List<ForeshadowItem> RecallForeshadows(Book book, int currentChapterNum, string query) {
            if (book.Ledger == null || book.Ledger.Foreshadows == null || book.Ledger.Foreshadows.Count == 0)
                return new List<ForeshadowItem>();

            string q = query ?? "";
            HashSet<string> queryGrams = Bigrams(q);
            var scored = new List<ScoredForeshadow>();

            for (int i = 0; i < book.Ledger.Foreshadows.Count; i++) {
                ForeshadowItem f = book.Ledger.Foreshadows[i];
                if (f == null || f.IsResolved()) continue;
                if (f.PlantedChapter > currentChapterNum) continue;

                int score = 0;
                if (f.TargetChapter > 0 && Math.Abs(f.TargetChapter - currentChapterNum) <= 2) {
                    score += 100;
                }
                if (f.Entities != null) {
                    for (int e = 0; e < f.Entities.Count; e++) {
                        string ent = (f.Entities[e] ?? "").Trim();
                        if (ent.Length >= 2 && q.IndexOf(ent, StringComparison.OrdinalIgnoreCase) >= 0) {
                            score += 50;
                        }
                    }
                }
                if (!string.IsNullOrWhiteSpace(f.Title) && f.Title.Trim().Length >= 2
                    && q.IndexOf(f.Title.Trim(), StringComparison.OrdinalIgnoreCase) >= 0) {
                    score += 40;
                }
                HashSet<string> fGrams = Bigrams((f.Title ?? "") + " " + (f.Detail ?? ""));
                int overlap = fGrams.Count(queryGrams.Contains);
                if (overlap >= 2) {
                    score += overlap * 4;
                }

                if (score > 0) {
                    scored.Add(new ScoredForeshadow { Item = f, Score = score });
                }
            }

            List<ForeshadowItem> top = scored
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Item.PlantedChapter)
                .Take(6)
                .Select(x => x.Item)
                .ToList();

            if (top.Count < 2) {
                var advancing = book.Ledger.Foreshadows
                    .Where(f => f != null && !f.IsResolved() && f.PlantedChapter <= currentChapterNum && !top.Contains(f))
                    .OrderByDescending(f => f.Status == "Advancing" ? 1 : 0)
                    .ThenByDescending(f => f.LastMentionedChapter)
                    .Take(2 - top.Count);
                top.AddRange(advancing);
            }

            return top;
        }

        public static string BuildVolumeCompressPrompt(Book book, int startChapter, int endChapter) {
            var sb = new StringBuilder();
            sb.AppendLine("你是长篇网文剧情归档编辑。请将以下第 " + startChapter + " 章至第 " + endChapter + " 章的章末摘要压缩为一段 350–450 字的卷级总述。");
            sb.AppendLine("要求：只保留推动主线的关键事实、重大人物变化、关键资源得失和尚未回收的伏笔，不要加评论或标题。");
            sb.AppendLine();
            for (int ch = startChapter; ch <= endChapter && ch <= book.Chapters.Count; ch++) {
                string sum = (book.Chapters[ch - 1].Summary ?? "").Trim();
                if (sum.Length > 0) {
                    sb.AppendLine("第" + ch + "章（" + (book.Chapters[ch - 1].Title ?? "") + "）：" + sum);
                }
            }
            return sb.ToString();
        }

        static string ExtractRelevantParagraphs(string source, string query, int budget) {
            if (string.IsNullOrWhiteSpace(source)) return "";
            string trimmed = source.Trim();
            if (trimmed.Length <= budget) return trimmed;

            HashSet<string> qGrams = Bigrams(query ?? "");
            string[] blocks = trimmed.Replace("\r\n", "\n").Split(new[] { "\n\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            var ranked = new List<ScoredBlock>();
            for (int i = 0; i < blocks.Length; i++) {
                string b = blocks[i].Trim();
                if (b.Length == 0) continue;
                int score = Bigrams(b).Count(qGrams.Contains);
                ranked.Add(new ScoredBlock { Index = i, Text = b, Score = score });
            }

            var picked = ranked
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Index)
                .Take(6)
                .OrderBy(x => x.Index)
                .Select(x => x.Text)
                .ToList();

            if (picked.Count == 0) {
                return Slice(trimmed, budget, false);
            }
            return Slice(string.Join("\n", picked.ToArray()), budget, false);
        }

        static HashSet<string> Bigrams(string text) {
            var grams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            text = text ?? "";
            for (int i = 1; i < text.Length; i++) {
                if (char.IsLetterOrDigit(text[i - 1]) && char.IsLetterOrDigit(text[i])) {
                    grams.Add(text.Substring(i - 1, 2));
                }
            }
            return grams;
        }

        sealed class ScoredForeshadow {
            public ForeshadowItem Item;
            public int Score;
        }

        sealed class ScoredBlock {
            public int Index;
            public string Text;
            public int Score;
        }
    }
}
