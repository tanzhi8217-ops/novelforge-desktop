using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace NovelForge {
    public static class Planning {
        public const int BatchLimit = 6;
        static readonly Regex Heading = new Regex(@"(?m)^##[ \t]+第[ \t]*([0-9]{1,5})[ \t]*章[ \t]+([^\r\n]+)");

        static bool Blank(string text) { return string.IsNullOrWhiteSpace(text); }

        public static int NextIndex(Book book) {
            int last = book.Chapters.Count - 1;
            Chapter end = book.Chapters[last];
            return Blank(end.Plan) && Blank(end.Text) && Blank(end.Summary) && Blank(end.Review) && Blank(end.Previous)
                ? last : last + 1;
        }

        static string Cut(string text, int size) {
            text = (text ?? "").Trim();
            if (text.Length <= size) return text;
            if (char.IsLowSurrogate(text[size])) size--;
            return text.Substring(0, size) + "…";
        }

        public static string BatchPrompt(Book book, int count, string emphasis) {
            int next = NextIndex(book);
            if (count < 1 || count > BatchLimit) throw new ArgumentException("每批可拟 1 至 6 章。");
            if (book.TargetChapters > 0 && next + count > book.TargetChapters)
                throw new ArgumentException("这批细纲会超过全书预计章数，请调整批量数量或预计章数。");
            var already = book.Chapters.Take(next).Select((c, i) => new { c, i }).Reverse().Take(3).Reverse()
                .Select(x => "第" + (x.i + 1) + "章 " + x.c.Title + "\n拟定走向：" + Cut(x.c.Plan, 780) + "\n已定稿摘要：" + Cut(x.c.Summary, 460));
            string previous = string.Join("\n\n", already);
            string prompt = Writing.Prompt(book, Math.Min(next, book.Chapters.Count - 1), ActionKind.ChapterBatch,
                "下列连续 " + count + " 章是目标范围：第 " + (next + 1) + " 章至第 " + (next + count) + " 章。" + Cut(emphasis, 600));
            return prompt + "\n\n【最近已规划章节】\n" + previous +
                "\n\n【输出格式】从第 " + (next + 1) + " 章开始，按数字连续输出至第 " + (next + count) +
                " 章。每章用一行「## 第" + (next + 1) + "章 章名」作为标题，下面写至少两句可执行细纲。每章的标题使用自己的编号与章名。直接输出章节，省略总标题、引言和代码围栏。";
        }

        public static List<Chapter> Parse(string text, int start, int count) {
            if (count < 1 || count > BatchLimit || start < 0) throw new ArgumentOutOfRangeException("count");
            text = (text ?? "").Trim();
            string fence = new string((char)96, 3);
            if (text.StartsWith(fence, StringComparison.Ordinal) && text.EndsWith(fence, StringComparison.Ordinal)) {
                int line = text.IndexOf('\n');
                if (line >= 0 && line < text.Length - 3) text = text.Substring(line + 1, text.Length - line - 4).Trim();
            }
            var matches = Heading.Matches(text);
            if (matches.Count != count || matches[0].Index != 0)
                throw new FormatException("需要恰好 " + count + " 个章节标题。每章用「## 第" + (start + 1) + "章 章名」的格式起行。");
            var drafts = new List<Chapter>();
            for (int i = 0; i < count; i++) {
                var m = matches[i];
                int number;
                if (!int.TryParse(m.Groups[1].Value, out number) || number != start + i + 1)
                    throw new FormatException("从第 " + (start + 1) + " 章起按顺序连续编号。");
                int end = i + 1 < count ? matches[i + 1].Index : text.Length;
                var title = m.Groups[2].Value.Trim();
                var plan = text.Substring(m.Index + m.Length, end - m.Index - m.Length).Trim();
                if (title.Length == 0 || title.Length > 100 || plan.Length < 12 || plan.Length > 12000)
                    throw new FormatException("第 " + number + " 章需要短章名和具体的细纲内容。");
                drafts.Add(new Chapter { Title = title, Plan = plan });
            }
            return drafts;
        }

        public static int SaveBatch(Library library, Book book, int start, string text, int count) {
            List<Chapter> next = Parse(text, start, count);
            if (NextIndex(book) != start)
                throw new InvalidOperationException("已有章节发生变化，请重新生成这批细纲。");
            List<Chapter> before = book.Chapters;
            int selected = book.Current;
            if (start < before.Count && before[start].Title != "新章" && before[start].Title != "开篇" && !Blank(before[start].Title))
                next[0].Title = before[start].Title;
            book.Chapters = before.Take(start).Concat(next).ToList();
            book.Current = start;
            try { library.Save(book); }
            catch { book.Chapters = before; book.Current = selected; throw; }
            return start;
        }

        public static IEnumerable<int> Related(Book book, int before, string query) {
            string q = Cut(query, 3600);
            var terms = Bigrams(q);
            var activeEntities = CollectQueryEntities(book, q);
            if (terms.Count == 0 && activeEntities.Count == 0) return Enumerable.Empty<int>();

            return book.Chapters.Take(before)
                .Select((c, i) => new {
                    Index = i,
                    Score = ScoreSummary(Cut((c.Title ?? "") + " " + (c.Summary ?? ""), 1000), terms, activeEntities)
                })
                .Where(item => item.Score >= 2)
                .OrderByDescending(item => item.Score)
                .ThenByDescending(item => item.Index)
                .Take(4)
                .Select(item => item.Index)
                .OrderBy(i => i);
        }

        static List<string> CollectQueryEntities(Book book, string query) {
            var entities = new List<string>();
            if (book == null || book.Ledger == null || string.IsNullOrWhiteSpace(query)) return entities;
            if (book.Ledger.Foreshadows != null) {
                for (int i = 0; i < book.Ledger.Foreshadows.Count; i++) {
                    ForeshadowItem f = book.Ledger.Foreshadows[i];
                    if (f == null || f.Entities == null) continue;
                    for (int k = 0; k < f.Entities.Count; k++) {
                        string ent = (f.Entities[k] ?? "").Trim();
                        if (ent.Length >= 2 && query.IndexOf(ent, StringComparison.OrdinalIgnoreCase) >= 0 && !entities.Contains(ent))
                            entities.Add(ent);
                    }
                }
            }
            if (book.Ledger.Characters != null) {
                for (int i = 0; i < book.Ledger.Characters.Count; i++) {
                    string name = (book.Ledger.Characters[i].Name ?? "").Trim();
                    if (name.Length >= 2 && query.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0 && !entities.Contains(name))
                        entities.Add(name);
                }
            }
            return entities;
        }

        static int ScoreSummary(string summary, HashSet<string> terms, List<string> entities) {
            if (string.IsNullOrWhiteSpace(summary)) return 0;
            int score = Bigrams(summary).Count(terms.Contains);
            for (int i = 0; i < entities.Count; i++) {
                if (summary.IndexOf(entities[i], StringComparison.OrdinalIgnoreCase) >= 0) score += 10;
            }
            return score;
        }

        static HashSet<string> Bigrams(string text) {
            var grams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < text.Length; i++)
                if (char.IsLetterOrDigit(text[i - 1]) && char.IsLetterOrDigit(text[i]))
                    grams.Add(text.Substring(i - 1, 2));
            return grams;
        }
    }
}
