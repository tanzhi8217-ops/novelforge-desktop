using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NovelForge {
    public enum QualityMode {
        FullChapter,
        Continuation
    }

    public enum WordCountState {
        BelowMin,
        InRange,
        AboveMax
    }

    public class QualityConfig {
        public int MinWords { get; set; }
        public int MaxWords { get; set; }
        public bool IncludePunctuation { get; set; }
        public bool ExcludeFirstTitleLine { get; set; }
        public int MaxParagraphLength { get; set; }
        public bool BlockMarkdownFormatting { get; set; }
        public bool BlockInternalTags { get; set; }
        public int MaxAutoRetries { get; set; }
        public bool EnableLogicAudit { get; set; }
        public List<string> AiBlacklist { get; set; }

        public QualityConfig() {
            MinWords = 1950;
            MaxWords = 2050;
            IncludePunctuation = true;
            ExcludeFirstTitleLine = true;
            MaxParagraphLength = 120;
            BlockMarkdownFormatting = true;
            BlockInternalTags = true;
            MaxAutoRetries = 2;
            EnableLogicAudit = true;
            AiBlacklist = DefaultBlacklist();
        }

        public static List<string> DefaultBlacklist() {
            return new List<string> {
                "不由得", "瞳孔骤缩", "目光如炬", "冷笑一声", "死一般寂静",
                "空气仿佛凝固", "嘴角勾起一抹", "深吸一口气", "一股莫名的", "心中暗道",
                "沉声道", "微微颔首", "神色复杂", "令人窒息", "不可置信",
                "话音未落", "刹那间", "电光火石", "倒吸一口凉气", "眼中闪过一丝",
                "浑身一震", "如遭雷击", "缓缓开口", "淡淡说道", "不置可否",
                "意味深长", "莫名的悸动", "泛起一丝涟漪", "眉梢微挑", "心头一凛"
            };
        }

        public void EnsureDefaults() {
            if (MinWords <= 0) MinWords = 1950;
            if (MaxWords <= 0) MaxWords = 2050;
            if (MaxWords < MinWords) MaxWords = MinWords;
            if (MaxParagraphLength <= 0) MaxParagraphLength = 120;
            if (MaxAutoRetries < 0) MaxAutoRetries = 0;
            if (MaxAutoRetries > 2) MaxAutoRetries = 2;
            if (AiBlacklist == null) AiBlacklist = DefaultBlacklist();
        }
    }

    public class QualityIssue {
        public string Severity { get; set; } // "hard" | "warn"
        public string Category { get; set; } // WordCount | DirtyFormat | InternalTag | AiBlacklist | LongParagraph | DepletedItemMisuse | PreflightDepletedItemMisuse | LogicConflict | LogicAuditFailure
        public string Detail { get; set; }
        public string FixHint { get; set; }

        public bool IsHard() {
            return string.Equals(Severity, "hard", StringComparison.OrdinalIgnoreCase);
        }
    }

    public class QualityReport {
        public QualityMode Mode { get; set; }
        public bool IsPreflight { get; set; }
        public int WordCount { get; set; }
        public int MinWords { get; set; }
        public int MaxWords { get; set; }
        public List<QualityIssue> Issues { get; set; }
        public bool LogicAuditExecuted { get; set; }

        public QualityReport() {
            Issues = new List<QualityIssue>();
        }

        public bool Passed {
            get {
                return Issues == null || !Issues.Any(i => i.IsHard());
            }
        }

        public List<QualityIssue> HardIssues() {
            return Issues == null ? new List<QualityIssue>() : Issues.Where(i => i.IsHard()).ToList();
        }

        public List<QualityIssue> Warnings() {
            return Issues == null ? new List<QualityIssue>() : Issues.Where(i => !i.IsHard()).ToList();
        }

        public bool HasOnlyLogicAuditFailures() {
            List<QualityIssue> hards = HardIssues();
            return hards.Count > 0 && hards.All(i => string.Equals(i.Category, "LogicAuditFailure", StringComparison.OrdinalIgnoreCase));
        }

        public string FormatSummary() {
            var sb = new StringBuilder();
            if (IsPreflight) {
                sb.AppendLine("【写前预检结论】" + (Passed ? "通过" : "已拦截（未调用执笔模型）"));
            } else {
                string modeName = Mode == QualityMode.FullChapter ? "整章验收" : "短段续写验收";
                string status = Passed ? "通过" : "未通过（触发拦截）";
                sb.AppendLine("【质检结论】" + status + " · " + modeName);
                if (Mode == QualityMode.FullChapter) {
                    sb.AppendLine("【精准字数】" + WordCount + " 字（目标 " + MinWords + "–" + MaxWords + " 字）");
                } else {
                    sb.AppendLine("【本次新增字数】" + WordCount + " 字（短段续写不套用整章字数下限）");
                }
            }

            List<QualityIssue> hards = HardIssues();
            if (hards.Count > 0) {
                sb.AppendLine("【硬红线违规（" + hards.Count + " 项）】");
                for (int i = 0; i < hards.Count; i++) {
                    sb.AppendLine((i + 1) + ". [" + hards[i].Category + "] " + hards[i].Detail
                        + (string.IsNullOrWhiteSpace(hards[i].FixHint) ? "" : " -> 修正：" + hards[i].FixHint));
                }
            }

            List<QualityIssue> warns = Warnings();
            if (warns.Count > 0) {
                sb.AppendLine("【提示项（" + warns.Count + " 项）】");
                for (int i = 0; i < warns.Count; i++) {
                    sb.AppendLine("- [" + warns[i].Category + "] " + warns[i].Detail);
                }
            }

            return sb.ToString().Trim();
        }
    }

    public class LogicAuditPayload {
        public bool? passed { get; set; }
        public List<QualityIssue> issues { get; set; }
    }

    public static class QualityChecker {
        static readonly Regex FrontmatterRe = new Regex(@"\A---\r?\n[\s\S]*?\r?\n---(?:\r?\n|$)", RegexOptions.Compiled);
        static readonly Regex TitleLineRe = new Regex(@"^(#{1,6}\s+|第\s*[0-9零一二三四五六七八九十百千万两]+\s*章)", RegexOptions.Compiled);
        static readonly Regex BoldRe = new Regex(@"(\*\*[^*\r\n]+?\*\*|__[^_\r\n]+?__)", RegexOptions.Compiled);
        static readonly Regex ItalicRe = new Regex(@"(^|[^*])(\*[^*\s\r\n][^*\r\n]*?\*)(?!\*)", RegexOptions.Compiled);
        static readonly Regex HeadingRe = new Regex(@"(?m)^#{1,6}\s+.+$", RegexOptions.Compiled);
        static readonly Regex FenceRe = new Regex(@"```", RegexOptions.Compiled);
        static readonly Regex MdFileRe = new Regex(@"[A-Za-z0-9_\-\u4e00-\u9fa5]+\.md\b", RegexOptions.Compiled);
        static readonly Regex InternalTagRe = new Regex(@"(\[(?:注|备注|大纲|设定|AI|提示|待补|字数|后台)[^\]]*\]|【(?:注|备注|大纲|设定|AI|提示|待补|字数|后台)[^】]*】)", RegexOptions.Compiled);
        static readonly Regex PunctRe = new Regex(@"[，。！？、；：“”‘’（）《》【】—…·,.;:!?'" + "\"" + @"()\[\]\-_~`@#$%^&*+=|\\/<>]", RegexOptions.Compiled);

        static readonly string[] ActiveUseVerbs = new[] {
            "掏出", "取出", "摸出", "拿出", "拔出", "举起", "扣动", "发射", "点燃",
            "吞服", "服下", "使用", "动用", "挥舞", "扔出", "掷出", "射出", "亮出",
            "注入", "扎进", "注射", "饮下", "吃下", "祭出", "激发", "引爆", "装填",
            "换上", "塞入", "握紧", "递给", "递出", "开启", "启动", "用掉", "消耗",
            "拍出", "甩出", "捏碎", "服用", "抓起", "架起", "扛起", "挥动", "泼出",
            "撒出", "释放", "投掷", "投出", "打响", "击发", "射向", "砸向", "甩向",
            "刺向", "放倒", "制服"
        };

        static readonly string[] NegationCues = new[] {
            "没有", "没了", "早已用完", "已经用完", "早就用完", "已用完", "用完了",
            "用光", "用尽", "耗尽", "早已耗尽", "已经耗尽", "耗光", "空了", "空荡荡",
            "不再有", "缺少", "断了", "没剩", "零发", "零支", "无弹", "打光", "打空",
            "摸了个空", "扑了个空", "才想起已经", "可惜已经", "找不到", "忘了带",
            "早就没", "已空", "只剩空壳", "早已消耗", "已经消耗", "早已打光",
            "不可使用", "无法使用", "不能使用", "不能再用", "别用", "不要用",
            "严禁使用", "禁止使用", "用不了", "失效"
        };

        static readonly string[] AdversativeCues = new[] {
            "却", "但", "可", "结果", "才发现", "才想起", "然而"
        };

        public static string ExtractBody(string rawText, bool excludeFirstTitleLine) {
            if (string.IsNullOrEmpty(rawText)) return "";
            string text = rawText;
            Match fm = FrontmatterRe.Match(text);
            if (fm.Success) text = text.Substring(fm.Length);

            if (excludeFirstTitleLine) {
                int i = 0;
                while (i < text.Length && (text[i] == ' ' || text[i] == '\t' || text[i] == '\r' || text[i] == '\n')) i++;
                int nl = text.IndexOf('\n', i);
                string firstLine = (nl >= 0 ? text.Substring(i, nl - i) : text.Substring(i)).Trim();
                if (TitleLineRe.IsMatch(firstLine)) {
                    text = nl >= 0 ? text.Substring(nl + 1) : "";
                }
            }
            return text;
        }

        public static int CountWords(string rawText, QualityConfig config) {
            QualityConfig cfg = config ?? new QualityConfig();
            string body = ExtractBody(rawText, cfg.ExcludeFirstTitleLine);
            if (!cfg.IncludePunctuation) {
                body = PunctRe.Replace(body, "");
            }
            int count = 0;
            for (int i = 0; i < body.Length; i++) {
                if (!char.IsWhiteSpace(body[i])) count++;
                if (char.IsHighSurrogate(body[i]) && i + 1 < body.Length && char.IsLowSurrogate(body[i + 1])) i++;
            }
            return count;
        }

        public static WordCountState ClassifyWordCount(int count, QualityConfig config) {
            if (count < config.MinWords) return WordCountState.BelowMin;
            if (count > config.MaxWords) return WordCountState.AboveMax;
            return WordCountState.InRange;
        }

        // 写前细纲与要求预检：在调用执笔模型之前拦下明确的已耗尽道具误用
        public static QualityReport CheckPreWrite(Book book, int chapterIndex, string wish, QualityMode mode) {
            book.EnsureDefaults();
            var report = new QualityReport {
                Mode = mode,
                IsPreflight = true,
                MinWords = book.Quality.MinWords,
                MaxWords = book.Quality.MaxWords
            };

            if (book.Ledger == null || book.Ledger.Resources == null || book.Ledger.Resources.Count == 0) {
                return report;
            }

            string plan = (chapterIndex >= 0 && chapterIndex < book.Chapters.Count)
                ? (book.Chapters[chapterIndex].Plan ?? "")
                : "";
            if (!string.IsNullOrWhiteSpace(plan)) {
                CheckDepletedResources(book.Ledger, plan, report, "PreflightDepletedItemMisuse", "本章细纲");
            }
            if (!string.IsNullOrWhiteSpace(wish)) {
                CheckDepletedResources(book.Ledger, wish, report, "PreflightDepletedItemMisuse", "本次要求");
            }
            return report;
        }

        public static QualityReport CheckDeterministic(Book book, int chapterIndex, string draftText, QualityMode mode) {
            book.EnsureDefaults();
            QualityConfig cfg = book.Quality;
            string body = ExtractBody(draftText ?? "", cfg.ExcludeFirstTitleLine);
            int wordCount = CountWords(draftText ?? "", cfg);

            var report = new QualityReport {
                Mode = mode,
                WordCount = wordCount,
                MinWords = cfg.MinWords,
                MaxWords = cfg.MaxWords
            };

            // 1. 字数校验：严格区分整章验收与短段续写
            if (mode == QualityMode.FullChapter) {
                WordCountState countState = ClassifyWordCount(wordCount, cfg);
                if (countState == WordCountState.BelowMin) {
                    int diff = cfg.MinWords - wordCount;
                    report.Issues.Add(new QualityIssue {
                        Severity = "hard",
                        Category = "WordCount",
                        Detail = "正文仅 " + wordCount + " 字，低于本书下限 " + cfg.MinWords + " 字（少 " + diff + " 字）。",
                        FixHint = "请用具体动作、对话和环境细节充实场景，将正文扩写至 " + cfg.MinWords + "–" + cfg.MaxWords + " 字（含标点）。"
                    });
                } else if (countState == WordCountState.AboveMax) {
                    int diff = wordCount - cfg.MaxWords;
                    report.Issues.Add(new QualityIssue {
                        Severity = "hard",
                        Category = "WordCount",
                        Detail = "正文达 " + wordCount + " 字，超出本书上限 " + cfg.MaxWords + " 字（超 " + diff + " 字）。",
                        FixHint = "请精简冗余描写与重复对话，将正文收束至 " + cfg.MinWords + "–" + cfg.MaxWords + " 字（含标点）。"
                    });
                }
            } else {
                if (wordCount < 10) {
                    report.Issues.Add(new QualityIssue {
                        Severity = "hard",
                        Category = "WordCount",
                        Detail = "续写内容过短（仅 " + wordCount + " 字）。",
                        FixHint = "请输出有效的后续小说段落。"
                    });
                }
            }

            // 2. 脏格式拦截
            if (cfg.BlockMarkdownFormatting) {
                Match bold = BoldRe.Match(body);
                if (bold.Success) {
                    report.Issues.Add(new QualityIssue {
                        Severity = "hard",
                        Category = "DirtyFormat",
                        Detail = "正文包含 Markdown 粗体符号：" + bold.Value,
                        FixHint = "删除所有 ** 或 __ 粗体符号，仅输出纯白话正文。"
                    });
                }
                Match italic = ItalicRe.Match(body);
                if (italic.Success) {
                    report.Issues.Add(new QualityIssue {
                        Severity = "hard",
                        Category = "DirtyFormat",
                        Detail = "正文包含 Markdown 斜体符号：" + italic.Groups[2].Value,
                        FixHint = "删除正文中的 * 斜体符号。"
                    });
                }
                Match heading = HeadingRe.Match(body);
                if (heading.Success) {
                    report.Issues.Add(new QualityIssue {
                        Severity = "hard",
                        Category = "DirtyFormat",
                        Detail = "正文包含标题井号：" + heading.Value.Trim(),
                        FixHint = "删除正文中的 # 标题符号，直接写自然段。"
                    });
                }
                if (FenceRe.IsMatch(body)) {
                    report.Issues.Add(new QualityIssue {
                        Severity = "hard",
                        Category = "DirtyFormat",
                        Detail = "正文包含代码围栏 ```。",
                        FixHint = "去除所有 ``` 围栏。"
                    });
                }
            }

            // 3. 后台标注与文件名泄密拦截
            if (cfg.BlockInternalTags) {
                Match md = MdFileRe.Match(body);
                if (md.Success) {
                    report.Issues.Add(new QualityIssue {
                        Severity = "hard",
                        Category = "InternalTag",
                        Detail = "正文出现 .md 文件名残留：" + md.Value,
                        FixHint = "彻底删除文件名引用。"
                    });
                }
                Match tag = InternalTagRe.Match(body);
                if (tag.Success) {
                    report.Issues.Add(new QualityIssue {
                        Severity = "hard",
                        Category = "InternalTag",
                        Detail = "正文出现后台标注/备注残留：" + tag.Value,
                        FixHint = "删除所有括号备注或后台提示，只保留小说正文。"
                    });
                }
            }

            // 4. 去 AI 味黑名单拦截
            if (cfg.AiBlacklist != null && cfg.AiBlacklist.Count > 0) {
                var hitWords = new List<string>();
                for (int i = 0; i < cfg.AiBlacklist.Count; i++) {
                    string w = (cfg.AiBlacklist[i] ?? "").Trim();
                    if (w.Length == 0 || w.StartsWith("#")) continue;
                    if (body.IndexOf(w, StringComparison.Ordinal) >= 0) {
                        hitWords.Add(w);
                    }
                }
                if (hitWords.Count > 0) {
                    report.Issues.Add(new QualityIssue {
                        Severity = "hard",
                        Category = "AiBlacklist",
                        Detail = "命中去 AI 味黑名单词（" + hitWords.Count + " 个）：" + string.Join("、", hitWords.Take(8).ToArray()),
                        FixHint = "用具体动作与白话细节替换以下套话：" + string.Join("、", hitWords.ToArray())
                    });
                }
            }

            // 5. 长段落预警
            string[] lines = body.Replace("\r\n", "\n").Split('\n');
            int longCount = 0;
            for (int i = 0; i < lines.Length; i++) {
                string trimmed = lines[i].Trim();
                if (trimmed.Length == 0) continue;
                int pureLen = 0;
                for (int k = 0; k < trimmed.Length; k++) {
                    if (!char.IsWhiteSpace(trimmed[k])) pureLen++;
                }
                if (pureLen > cfg.MaxParagraphLength) longCount++;
            }
            if (longCount > 0) {
                report.Issues.Add(new QualityIssue {
                    Severity = "warn",
                    Category = "LongParagraph",
                    Detail = "有 " + longCount + " 个自然段超过 " + cfg.MaxParagraphLength + " 字，建议拆分短段方便手机阅读。",
                    FixHint = "将过长自然段按动作或对话换段。"
                });
            }

            // 6. 确定性硬账本校验：拦截已耗尽道具被误用
            CheckDepletedResources(book.Ledger, body, report, "DepletedItemMisuse", "草稿");

            return report;
        }

        static bool ContainsAny(string text, string[] cues) {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < cues.Length; i++) {
                if (text.IndexOf(cues[i], StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        static string MatchActiveUseVerb(string clause, string itemName) {
            for (int v = 0; v < ActiveUseVerbs.Length; v++) {
                if (clause.IndexOf(ActiveUseVerbs[v], StringComparison.Ordinal) >= 0) {
                    return ActiveUseVerbs[v];
                }
            }
            // 兼容细纲简写动词与常见量词：例如“用麻醉针”“用最后一支麻醉针”“扔那枚震撼弹”“服回血丹”
            string escaped = Regex.Escape(itemName);
            Match m = Regex.Match(clause, "(用|拿|靠|借|持|扔|掷|丢|放|开|打|喝|吃|服|点)(?:[这那该残余最后仅剩一点半几一二两三四五六七八九十0-9]+[根支枚颗发瓶袋把张件个份盒管筒的\\s]*|[\\s的]*)" + escaped, RegexOptions.IgnoreCase);
            if (m.Success) {
                return m.Groups[1].Value;
            }
            return null;
        }

        static void CheckDepletedResources(StoryLedger ledger, string text, QualityReport report, string category, string sourceLabel) {
            if (ledger == null || ledger.Resources == null || string.IsNullOrWhiteSpace(text)) return;
            var depleted = ledger.Resources.Where(r => r != null && !string.IsNullOrWhiteSpace(r.Name) && r.IsDepleted()).ToList();
            if (depleted.Count == 0) return;

            string[] sentences = Regex.Split(text, @"[。！？!?\r\n；;]+");
            for (int i = 0; i < depleted.Count; i++) {
                string itemName = depleted[i].Name.Trim();
                bool itemFlagged = false;

                for (int s = 0; s < sentences.Length && !itemFlagged; s++) {
                    string sentence = sentences[s].Trim();
                    if (sentence.Length == 0) continue;
                    if (sentence.IndexOf(itemName, StringComparison.OrdinalIgnoreCase) < 0) continue;

                    string[] clauses = Regex.Split(sentence, @"[，,、]+");
                    for (int c = 0; c < clauses.Length; c++) {
                        string clause = clauses[c].Trim();
                        if (clause.Length == 0) continue;
                        if (clause.IndexOf(itemName, StringComparison.OrdinalIgnoreCase) < 0) continue;

                        if (ContainsAny(clause, NegationCues)) continue;

                        // 若下一分句紧接转折并指出该道具已空/用完，则视为合理回忆或落空描写
                        if (c + 1 < clauses.Length) {
                            string nextClause = clauses[c + 1].Trim();
                            if (ContainsAny(nextClause, AdversativeCues) && ContainsAny(nextClause, NegationCues)) {
                                continue;
                            }
                        }

                        string matchedVerb = MatchActiveUseVerb(clause, itemName);
                        if (matchedVerb != null) {
                            string prefix = category == "PreflightDepletedItemMisuse" ? "写前预检拦截：" : "硬账本冲突：";
                            report.Issues.Add(new QualityIssue {
                                Severity = "hard",
                                Category = category,
                                Detail = prefix + sourceLabel + "中道具「" + itemName + "」已耗尽（数量为 0），但出现使用动作（“" + matchedVerb + "”）：「" + TrimSnippet(clause, 50) + "」",
                                FixHint = "「" + itemName + "」在当前账本中已耗尽不可使用，请先修改" + sourceLabel + "删除该使用情节，或改用仍持有的道具/替代方案。"
                            });
                            itemFlagged = true;
                            break;
                        }
                    }
                }
            }
        }

        static string TrimSnippet(string s, int max) {
            if (string.IsNullOrEmpty(s) || s.Length <= max) return s ?? "";
            return s.Substring(0, max) + "…";
        }

        public static string BuildLogicAuditPrompt(Book book, int chapterIndex, string draftText, QualityMode mode) {
            book.EnsureDefaults();
            Chapter ch = book.Chapters[chapterIndex];
            var sb = new StringBuilder();
            sb.AppendLine("你是严格的长篇网文逻辑审稿员。请逐条核对“待审草稿”是否违背“硬状态账本”、“全书创作铁律”或“本章细纲”。");
            sb.AppendLine("重点拦截三类硬冲突（severity 填 \"hard\"）：");
            sb.AppendLine("1. 使用了账本中已耗尽（数量为 0）的道具或无中生有变出未持有物资。");
            sb.AppendLine("2. 人物位置、伤势、境界、时间线或倒计时与账本直接矛盾。");
            sb.AppendLine("3. 违背全书铁律（例如感情线禁令）或严重偏离本章细纲核心事件。");
            if (mode == QualityMode.Continuation) {
                sb.AppendLine("注意：本次待审草稿是【短段续写】，只需核对与已有正文和账本的一致性，不要因为未写完整章细纲而报错。");
            }
            sb.AppendLine("请只输出一个合法 JSON 对象，格式如下：");
            sb.AppendLine("{ \"passed\": true, \"issues\": [ { \"severity\": \"hard\", \"category\": \"LogicConflict\", \"detail\": \"具体冲突点\", \"fixHint\": \"修改建议\" } ] }");
            sb.AppendLine("若无硬冲突，输出 { \"passed\": true, \"issues\": [] }。");
            sb.AppendLine();
            sb.AppendLine("【全书铁律与约定】");
            sb.AppendLine(string.IsNullOrWhiteSpace(book.Constitution) ? (book.Premise ?? "") : book.Constitution);
            sb.AppendLine();
            sb.AppendLine("【当前硬状态账本】");
            string ledgerText = LedgerEngine.FormatLedgerForPrompt(book.Ledger, true);
            sb.AppendLine(string.IsNullOrWhiteSpace(ledgerText) ? "（暂无结构化账本）" : ledgerText);
            sb.AppendLine();
            sb.AppendLine("【本章细纲】第" + (chapterIndex + 1) + "章 " + (ch.Title ?? ""));
            sb.AppendLine(ch.Plan ?? "");
            sb.AppendLine();
            sb.AppendLine("【待审草稿】");
            sb.AppendLine(draftText ?? "");
            return sb.ToString();
        }

        public static void AddLogicAuditException(QualityReport report, Exception ex) {
            if (report == null) return;
            report.LogicAuditExecuted = true;
            string reason = ex == null ? "未知错误" : ex.Message;
            report.Issues.Add(new QualityIssue {
                Severity = "hard",
                Category = "LogicAuditFailure",
                Detail = "逻辑审查调用异常，已按失败拦截（启用审查时禁止静默放行）：" + reason,
                FixHint = "请检查逻辑大脑模型配置或网络连通性后重试，或审阅保留的草稿。"
            });
        }

        // Fail-closed：启用逻辑审查时，非 JSON、缺少 passed 字段、反序列化异常、以及 passed=false 但 issues 为空都必须明确判定失败
        public static void MergeLogicAudit(QualityReport report, string rawLogicOutput) {
            if (report == null) return;
            report.LogicAuditExecuted = true;

            string json = LedgerEngine.ExtractJsonObject(rawLogicOutput);
            if (string.IsNullOrEmpty(json)) {
                report.Issues.Add(new QualityIssue {
                    Severity = "hard",
                    Category = "LogicAuditFailure",
                    Detail = "逻辑审查返回非 JSON 内容，无法确认通过，已按失败拦截。",
                    FixHint = "请检查逻辑模型是否遵循 JSON 审查协议，或稍后重新验收。"
                });
                return;
            }

            LogicAuditPayload payload = null;
            try {
                payload = Library.Json().Deserialize<LogicAuditPayload>(json);
            } catch (Exception ex) {
                report.Issues.Add(new QualityIssue {
                    Severity = "hard",
                    Category = "LogicAuditFailure",
                    Detail = "逻辑审查 JSON 解析失败，已按失败拦截：" + ex.Message,
                    FixHint = "请检查逻辑模型输出格式或稍后重新验收。"
                });
                return;
            }

            if (payload == null || !payload.passed.HasValue) {
                report.Issues.Add(new QualityIssue {
                    Severity = "hard",
                    Category = "LogicAuditFailure",
                    Detail = "逻辑审查返回缺少必需的 passed 布尔字段，已按失败拦截。",
                    FixHint = "请确保逻辑模型返回包含 passed 字段的标准 JSON。"
                });
                return;
            }

            int addedHardCount = 0;
            if (payload.issues != null) {
                for (int i = 0; i < payload.issues.Count; i++) {
                    QualityIssue item = payload.issues[i];
                    if (item == null || string.IsNullOrWhiteSpace(item.Detail)) continue;
                    string sev = string.Equals((item.Severity ?? "").Trim(), "warn", StringComparison.OrdinalIgnoreCase) ? "warn" : "hard";
                    string cat = string.IsNullOrWhiteSpace(item.Category) ? "LogicConflict" : item.Category.Trim();
                    string detail = item.Detail.Trim();
                    if (sev == "hard") addedHardCount++;
                    if (report.Issues.Any(x => x.Detail == detail)) continue;
                    report.Issues.Add(new QualityIssue {
                        Severity = sev,
                        Category = cat,
                        Detail = detail,
                        FixHint = (item.FixHint ?? "").Trim()
                    });
                }
            }

            if (payload.passed.Value == false && addedHardCount == 0) {
                report.Issues.Add(new QualityIssue {
                    Severity = "hard",
                    Category = "LogicConflict",
                    Detail = "逻辑审查判定未通过（passed=false），但未返回具体硬冲突明细，已按失败拦截。",
                    FixHint = "请核对草稿与当前硬状态账本、创作铁律及本章细纲的一致性。"
                });
            }
        }

        public static string CleanDraft(string rawText, QualityConfig cfg) {
            QualityConfig c = cfg ?? new QualityConfig();
            string body = ExtractBody(rawText ?? "", c.ExcludeFirstTitleLine);
            body = BoldRe.Replace(body, m => {
                string v = m.Value;
                return v.Length >= 4 ? v.Substring(2, v.Length - 4) : v;
            });
            body = ItalicRe.Replace(body, m => {
                string g2 = m.Groups[2].Value;
                return m.Groups[1].Value + (g2.Length >= 2 ? g2.Substring(1, g2.Length - 2) : g2);
            });
            body = Regex.Replace(body, @"(?m)^#{1,6}\s+", "");
            body = InternalTagRe.Replace(body, "");
            string[] lines = body.Replace("\r\n", "\n").Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToArray();
            return string.Join("\r\n\r\n", lines);
        }
    }
}
