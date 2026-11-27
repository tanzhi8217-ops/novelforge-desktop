using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace NovelForge {
    public class CharacterState {
        public string Name { get; set; }
        public string Location { get; set; }
        public string RealmOrStatus { get; set; }
        public string Injury { get; set; }
        public string Relationship { get; set; }
        public string Notes { get; set; }

        public CharacterState() {
            Name = "";
            Location = "";
            RealmOrStatus = "";
            Injury = "";
            Relationship = "";
            Notes = "";
        }
    }

    public class ResourceItem {
        public string Name { get; set; }
        public string Category { get; set; }
        public int Quantity { get; set; }
        public string Unit { get; set; }
        public bool Depleted { get; set; }
        public string Owner { get; set; }
        public string Notes { get; set; }

        public ResourceItem() {
            Name = "";
            Category = "道具";
            Quantity = 1;
            Unit = "";
            Depleted = false;
            Owner = "主角";
            Notes = "";
        }

        public bool IsDepleted() {
            return Depleted || Quantity <= 0;
        }
    }

    public class TimelineState {
        public string CurrentTime { get; set; }
        public string CountdownName { get; set; }
        public string CountdownRemaining { get; set; }
        public string Location { get; set; }

        public TimelineState() {
            CurrentTime = "";
            CountdownName = "";
            CountdownRemaining = "";
            Location = "";
        }
    }

    public class ForeshadowItem {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Detail { get; set; }
        public int PlantedChapter { get; set; }
        public int LastMentionedChapter { get; set; }
        public int TargetChapter { get; set; }
        public string Status { get; set; } // Planted | Advancing | Resolved
        public List<string> Entities { get; set; }
        public string Resolution { get; set; }

        public ForeshadowItem() {
            Id = "";
            Title = "";
            Detail = "";
            PlantedChapter = 1;
            LastMentionedChapter = 1;
            TargetChapter = 0;
            Status = "Planted";
            Entities = new List<string>();
            Resolution = "";
        }

        public bool IsResolved() {
            return string.Equals((Status ?? "").Trim(), "Resolved", StringComparison.OrdinalIgnoreCase)
                || string.Equals((Status ?? "").Trim(), "已回收", StringComparison.OrdinalIgnoreCase);
        }

        public string StatusLabel() {
            if (IsResolved()) return "已回收";
            if (string.Equals((Status ?? "").Trim(), "Advancing", StringComparison.OrdinalIgnoreCase)
                || string.Equals((Status ?? "").Trim(), "推进中", StringComparison.OrdinalIgnoreCase))
                return "推进中";
            return "已埋下";
        }
    }

    public class VolumeSummary {
        public int StartChapter { get; set; }
        public int EndChapter { get; set; }
        public string Title { get; set; }
        public string Summary { get; set; }

        public VolumeSummary() {
            StartChapter = 1;
            EndChapter = 1;
            Title = "";
            Summary = "";
        }
    }

    public class StoryLedger {
        public int LastUpdatedChapter { get; set; }
        public string RevisionId { get; set; }
        public TimelineState Timeline { get; set; }
        public List<CharacterState> Characters { get; set; }
        public List<ResourceItem> Resources { get; set; }
        public List<ForeshadowItem> Foreshadows { get; set; }

        public StoryLedger() {
            LastUpdatedChapter = 0;
            RevisionId = "";
            Timeline = new TimelineState();
            Characters = new List<CharacterState>();
            Resources = new List<ResourceItem>();
            Foreshadows = new List<ForeshadowItem>();
        }

        public void EnsureDefaults() {
            if (RevisionId == null) RevisionId = "";
            if (Timeline == null) Timeline = new TimelineState();
            if (Characters == null) Characters = new List<CharacterState>();
            if (Resources == null) Resources = new List<ResourceItem>();
            if (Foreshadows == null) Foreshadows = new List<ForeshadowItem>();
            for (int i = 0; i < Foreshadows.Count; i++) {
                if (Foreshadows[i].Entities == null) Foreshadows[i].Entities = new List<string>();
                if (string.IsNullOrWhiteSpace(Foreshadows[i].Status)) Foreshadows[i].Status = "Planted";
            }
        }

        public StoryLedger Clone() {
            EnsureDefaults();
            string raw = Library.Json().Serialize(this);
            StoryLedger copy = Library.Json().Deserialize<StoryLedger>(raw);
            if (copy == null) copy = new StoryLedger();
            copy.EnsureDefaults();
            return copy;
        }

        public bool HasAnyData() {
            EnsureDefaults();
            if (!string.IsNullOrWhiteSpace(Timeline.CurrentTime)
                || !string.IsNullOrWhiteSpace(Timeline.CountdownName)
                || !string.IsNullOrWhiteSpace(Timeline.CountdownRemaining)
                || !string.IsNullOrWhiteSpace(Timeline.Location))
                return true;
            return Characters.Count > 0 || Resources.Count > 0 || Foreshadows.Count > 0;
        }
    }

    public class ResourceDelta {
        public string Name { get; set; }
        public string Category { get; set; }
        public int? Quantity { get; set; }
        public int? Delta { get; set; }
        public string Unit { get; set; }
        public bool? Depleted { get; set; }
        public string Owner { get; set; }
        public string Notes { get; set; }
    }

    public class LedgerDelta {
        public string Summary { get; set; }
        public TimelineState TimelineUpdate { get; set; }
        public List<CharacterState> CharacterUpdates { get; set; }
        public List<ResourceDelta> ResourceUpdates { get; set; }
        public List<ForeshadowItem> ForeshadowUpdates { get; set; }
        public List<string> ChangeNotes { get; set; }

        public LedgerDelta() {
            Summary = "";
            CharacterUpdates = new List<CharacterState>();
            ResourceUpdates = new List<ResourceDelta>();
            ForeshadowUpdates = new List<ForeshadowItem>();
            ChangeNotes = new List<string>();
        }

        public bool HasChanges() {
            if (TimelineUpdate != null && (
                !string.IsNullOrWhiteSpace(TimelineUpdate.CurrentTime)
                || !string.IsNullOrWhiteSpace(TimelineUpdate.CountdownName)
                || !string.IsNullOrWhiteSpace(TimelineUpdate.CountdownRemaining)
                || !string.IsNullOrWhiteSpace(TimelineUpdate.Location)))
                return true;
            if (CharacterUpdates != null && CharacterUpdates.Count > 0) return true;
            if (ResourceUpdates != null && ResourceUpdates.Count > 0) return true;
            if (ForeshadowUpdates != null && ForeshadowUpdates.Count > 0) return true;
            return false;
        }
    }

    public sealed class LedgerApplyResult {
        public StoryLedger UpdatedLedger { get; set; }
        public List<string> DiffLines { get; set; }

        public LedgerApplyResult() {
            UpdatedLedger = new StoryLedger();
            DiffLines = new List<string>();
        }

        public string FormatDiff() {
            if (DiffLines == null || DiffLines.Count == 0) return "本章无硬状态账本变动。";
            return string.Join("\r\n", DiffLines.ToArray());
        }
    }

    public static class LedgerEngine {
        public static string FormatLedgerForPrompt(StoryLedger ledger, bool includeForeshadows) {
            if (ledger == null) return "";
            ledger.EnsureDefaults();
            if (!ledger.HasAnyData()) return "";

            var sb = new StringBuilder();
            if (ledger.LastUpdatedChapter > 0)
                sb.AppendLine("（最近已确认快照：第" + ledger.LastUpdatedChapter + "章末）");

            TimelineState t = ledger.Timeline;
            if (!string.IsNullOrWhiteSpace(t.CurrentTime) || !string.IsNullOrWhiteSpace(t.Location)
                || !string.IsNullOrWhiteSpace(t.CountdownName) || !string.IsNullOrWhiteSpace(t.CountdownRemaining)) {
                sb.AppendLine("【时间线与倒计时】");
                if (!string.IsNullOrWhiteSpace(t.CurrentTime)) sb.AppendLine("- 当前时间：" + t.CurrentTime);
                if (!string.IsNullOrWhiteSpace(t.Location)) sb.AppendLine("- 当前地点：" + t.Location);
                if (!string.IsNullOrWhiteSpace(t.CountdownName) || !string.IsNullOrWhiteSpace(t.CountdownRemaining))
                    sb.AppendLine("- 倒计时：" + (t.CountdownName ?? "主线") + " 剩余 " + (t.CountdownRemaining ?? ""));
            }

            if (ledger.Characters.Count > 0) {
                sb.AppendLine("【人物硬状态】");
                for (int i = 0; i < ledger.Characters.Count; i++) {
                    CharacterState c = ledger.Characters[i];
                    if (string.IsNullOrWhiteSpace(c.Name)) continue;
                    var parts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(c.Location)) parts.Add("位置=" + c.Location);
                    if (!string.IsNullOrWhiteSpace(c.RealmOrStatus)) parts.Add("状态=" + c.RealmOrStatus);
                    if (!string.IsNullOrWhiteSpace(c.Injury)) parts.Add("伤势=" + c.Injury);
                    if (!string.IsNullOrWhiteSpace(c.Relationship)) parts.Add("关系=" + c.Relationship);
                    if (!string.IsNullOrWhiteSpace(c.Notes)) parts.Add("备注=" + c.Notes);
                    sb.AppendLine("- " + c.Name + (parts.Count > 0 ? "：" + string.Join("；", parts.ToArray()) : ""));
                }
            }

            if (ledger.Resources.Count > 0) {
                var active = ledger.Resources.Where(r => !string.IsNullOrWhiteSpace(r.Name) && !r.IsDepleted()).ToList();
                var depleted = ledger.Resources.Where(r => !string.IsNullOrWhiteSpace(r.Name) && r.IsDepleted()).ToList();

                if (active.Count > 0) {
                    sb.AppendLine("【当前持有资源与道具】");
                    for (int i = 0; i < active.Count; i++) {
                        ResourceItem r = active[i];
                        string line = "- " + r.Name + "：" + r.Quantity + (string.IsNullOrWhiteSpace(r.Unit) ? "" : r.Unit);
                        if (!string.IsNullOrWhiteSpace(r.Owner)) line += "（持有：" + r.Owner + "）";
                        if (!string.IsNullOrWhiteSpace(r.Notes)) line += " · " + r.Notes;
                        sb.AppendLine(line);
                    }
                }
                if (depleted.Count > 0) {
                    sb.AppendLine("【已耗尽/不可再使用的道具（严禁在正文中再次取出或使用）】");
                    for (int i = 0; i < depleted.Count; i++) {
                        ResourceItem r = depleted[i];
                        string line = "- " + r.Name + "：数量 0（已耗尽）";
                        if (!string.IsNullOrWhiteSpace(r.Notes)) line += " · " + r.Notes;
                        sb.AppendLine(line);
                    }
                }
            }

            if (includeForeshadows && ledger.Foreshadows.Count > 0) {
                var open = ledger.Foreshadows.Where(f => !f.IsResolved()).ToList();
                if (open.Count > 0) {
                    sb.AppendLine("【未回收伏笔】");
                    for (int i = 0; i < open.Count; i++) {
                        sb.AppendLine(FormatForeshadowLine(open[i]));
                    }
                }
            }

            return sb.ToString().Trim();
        }

        public static string FormatForeshadowLine(ForeshadowItem f) {
            if (f == null) return "";
            string idPart = string.IsNullOrWhiteSpace(f.Id) ? "" : "[" + f.Id + "] ";
            string target = f.TargetChapter > 0 ? "，预计第" + f.TargetChapter + "章回收" : "";
            string entities = (f.Entities != null && f.Entities.Count > 0)
                ? "（关联：" + string.Join("、", f.Entities.ToArray()) + "）"
                : "";
            return "- " + idPart + f.Title + "（第" + f.PlantedChapter + "章埋下，当前：" + f.StatusLabel() + target + "）"
                + entities + (string.IsNullOrWhiteSpace(f.Detail) ? "" : "：" + f.Detail);
        }

        public static string BuildExtractDeltaPrompt(Book book, int chapterIndex, string draftText) {
            book.EnsureDefaults();
            int chapterNum = chapterIndex + 1;
            var sb = new StringBuilder();
            sb.AppendLine("你是严谨的长篇网文状态账本管理员。请根据“旧状态账本”和“本章正文”，提取本章真实发生的硬状态变动、伏笔状态变化和 150 字内的章末事实摘要。");
            sb.AppendLine("严格要求：");
            sb.AppendLine("1. 只记录正文里明确发生的事实，严禁臆测未发生剧情。");
            sb.AppendLine("2. 若某消耗品/道具在本章用光，必须将 Quantity 设为 0 且 Depleted 设为 true。");
            sb.AppendLine("3. 伏笔 Status 只能为 \"Planted\"（新埋下）、\"Advancing\"（推进中）或 \"Resolved\"（已回收）。");
            sb.AppendLine("4. 只输出一个合法 JSON 对象，不要输出任何额外解释或 Markdown 之外的文字。");
            sb.AppendLine();
            sb.AppendLine("JSON 结构示例：");
            sb.AppendLine("{");
            sb.AppendLine("  \"Summary\": \"本章150字内纯事实摘要\",");
            sb.AppendLine("  \"TimelineUpdate\": { \"CurrentTime\": \"\", \"CountdownName\": \"\", \"CountdownRemaining\": \"\", \"Location\": \"\" },");
            sb.AppendLine("  \"CharacterUpdates\": [ { \"Name\": \"角色名\", \"Location\": \"\", \"RealmOrStatus\": \"\", \"Injury\": \"\", \"Relationship\": \"\", \"Notes\": \"\" } ],");
            sb.AppendLine("  \"ResourceUpdates\": [ { \"Name\": \"道具名\", \"Category\": \"消耗品\", \"Quantity\": 0, \"Delta\": -1, \"Unit\": \"支\", \"Depleted\": true, \"Owner\": \"主角\", \"Notes\": \"本章已用完\" } ],");
            sb.AppendLine("  \"ForeshadowUpdates\": [ { \"Id\": \"F001\", \"Title\": \"伏笔名\", \"Detail\": \"细节\", \"PlantedChapter\": " + chapterNum + ", \"LastMentionedChapter\": " + chapterNum + ", \"TargetChapter\": 0, \"Status\": \"Advancing\", \"Entities\": [\"关键词\"], \"Resolution\": \"\" } ],");
            sb.AppendLine("  \"ChangeNotes\": [ \"道具名：1 -> 0（已耗尽）\" ]");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("【当前章】第" + chapterNum + "章 " + (book.Chapters[chapterIndex].Title ?? ""));
            sb.AppendLine("【旧状态账本 JSON】");
            sb.AppendLine(Library.Json().Serialize(book.Ledger));
            sb.AppendLine();
            sb.AppendLine("【本章正文】");
            sb.AppendLine(draftText ?? "");
            return sb.ToString();
        }

        public static string ExtractJsonObject(string raw) {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string s = raw.Trim();
            int first = s.IndexOf('{');
            int last = s.LastIndexOf('}');
            if (first < 0 || last <= first) return null;
            return s.Substring(first, last - first + 1);
        }

        public static LedgerDelta ParseDelta(string raw) {
            string json = ExtractJsonObject(raw);
            if (string.IsNullOrEmpty(json)) throw new FormatException("未返回账本 JSON。");
            var fields = Library.Json().Deserialize<Dictionary<string, object>>(json);
            if (fields == null || !fields.Keys.Any(k => new[] {
                "Summary", "TimelineUpdate", "CharacterUpdates", "ResourceUpdates", "ForeshadowUpdates", "ChangeNotes"
            }.Contains(k, StringComparer.OrdinalIgnoreCase))) throw new FormatException("账本 JSON 缺少可识别的字段。");
            LedgerDelta delta = Library.Json().Deserialize<LedgerDelta>(json);
            if (delta == null) throw new FormatException("账本 JSON 无效。");
            if (delta.CharacterUpdates == null) delta.CharacterUpdates = new List<CharacterState>();
            if (delta.ResourceUpdates == null) delta.ResourceUpdates = new List<ResourceDelta>();
            if (delta.ForeshadowUpdates == null) delta.ForeshadowUpdates = new List<ForeshadowItem>();
            if (delta.ChangeNotes == null) delta.ChangeNotes = new List<string>();
            return delta;
        }

        public static LedgerApplyResult ApplyDelta(StoryLedger baseLedger, LedgerDelta delta, int chapterNumber) {
            StoryLedger next = baseLedger == null ? new StoryLedger() : baseLedger.Clone();
            var diffs = new List<string>();
            if (delta == null) {
                return new LedgerApplyResult { UpdatedLedger = next, DiffLines = diffs };
            }

            if (delta.TimelineUpdate != null) {
                TimelineState u = delta.TimelineUpdate;
                if (!string.IsNullOrWhiteSpace(u.CurrentTime) && u.CurrentTime != next.Timeline.CurrentTime) {
                    diffs.Add("时间：" + EmptyLabel(next.Timeline.CurrentTime) + " -> " + u.CurrentTime.Trim());
                    next.Timeline.CurrentTime = u.CurrentTime.Trim();
                }
                if (!string.IsNullOrWhiteSpace(u.Location) && u.Location != next.Timeline.Location) {
                    diffs.Add("场景：" + EmptyLabel(next.Timeline.Location) + " -> " + u.Location.Trim());
                    next.Timeline.Location = u.Location.Trim();
                }
                if (!string.IsNullOrWhiteSpace(u.CountdownName) && u.CountdownName != next.Timeline.CountdownName) {
                    diffs.Add("倒计时项：" + EmptyLabel(next.Timeline.CountdownName) + " -> " + u.CountdownName.Trim());
                    next.Timeline.CountdownName = u.CountdownName.Trim();
                }
                if (!string.IsNullOrWhiteSpace(u.CountdownRemaining) && u.CountdownRemaining != next.Timeline.CountdownRemaining) {
                    diffs.Add("倒计时剩余：" + EmptyLabel(next.Timeline.CountdownRemaining) + " -> " + u.CountdownRemaining.Trim());
                    next.Timeline.CountdownRemaining = u.CountdownRemaining.Trim();
                }
            }

            if (delta.CharacterUpdates != null) {
                for (int i = 0; i < delta.CharacterUpdates.Count; i++) {
                    CharacterState u = delta.CharacterUpdates[i];
                    if (u == null || string.IsNullOrWhiteSpace(u.Name)) continue;
                    string name = u.Name.Trim();
                    CharacterState existing = next.Characters.FirstOrDefault(c => string.Equals((c.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
                    if (existing == null) {
                        var added = new CharacterState {
                            Name = name,
                            Location = (u.Location ?? "").Trim(),
                            RealmOrStatus = (u.RealmOrStatus ?? "").Trim(),
                            Injury = (u.Injury ?? "").Trim(),
                            Relationship = (u.Relationship ?? "").Trim(),
                            Notes = (u.Notes ?? "").Trim()
                        };
                        next.Characters.Add(added);
                        diffs.Add("新增人物状态：" + name + (string.IsNullOrWhiteSpace(added.RealmOrStatus) ? "" : "（" + added.RealmOrStatus + "）"));
                    } else {
                        var changes = new List<string>();
                        if (!string.IsNullOrWhiteSpace(u.Location) && u.Location.Trim() != existing.Location) {
                            changes.Add("位置:" + EmptyLabel(existing.Location) + "->" + u.Location.Trim());
                            existing.Location = u.Location.Trim();
                        }
                        if (!string.IsNullOrWhiteSpace(u.RealmOrStatus) && u.RealmOrStatus.Trim() != existing.RealmOrStatus) {
                            changes.Add("状态:" + EmptyLabel(existing.RealmOrStatus) + "->" + u.RealmOrStatus.Trim());
                            existing.RealmOrStatus = u.RealmOrStatus.Trim();
                        }
                        if (!string.IsNullOrWhiteSpace(u.Injury) && u.Injury.Trim() != existing.Injury) {
                            changes.Add("伤势:" + EmptyLabel(existing.Injury) + "->" + u.Injury.Trim());
                            existing.Injury = u.Injury.Trim();
                        }
                        if (!string.IsNullOrWhiteSpace(u.Relationship) && u.Relationship.Trim() != existing.Relationship) {
                            changes.Add("关系:" + EmptyLabel(existing.Relationship) + "->" + u.Relationship.Trim());
                            existing.Relationship = u.Relationship.Trim();
                        }
                        if (!string.IsNullOrWhiteSpace(u.Notes) && u.Notes.Trim() != existing.Notes) {
                            changes.Add("备注更新");
                            existing.Notes = u.Notes.Trim();
                        }
                        if (changes.Count > 0) diffs.Add("人物[" + name + "]：" + string.Join("；", changes.ToArray()));
                    }
                }
            }

            if (delta.ResourceUpdates != null) {
                for (int i = 0; i < delta.ResourceUpdates.Count; i++) {
                    ResourceDelta u = delta.ResourceUpdates[i];
                    if (u == null || string.IsNullOrWhiteSpace(u.Name)) continue;
                    string name = u.Name.Trim();
                    ResourceItem existing = next.Resources.FirstOrDefault(r => string.Equals((r.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
                    if (existing == null) {
                        int qty = u.Quantity.HasValue ? Math.Max(0, u.Quantity.Value) : (u.Delta.HasValue ? Math.Max(0, u.Delta.Value) : 1);
                        bool dep = u.Depleted.HasValue ? u.Depleted.Value : (qty <= 0);
                        if (dep) qty = 0;
                        var added = new ResourceItem {
                            Name = name,
                            Category = string.IsNullOrWhiteSpace(u.Category) ? "道具" : u.Category.Trim(),
                            Quantity = qty,
                            Unit = (u.Unit ?? "").Trim(),
                            Depleted = dep,
                            Owner = string.IsNullOrWhiteSpace(u.Owner) ? "主角" : u.Owner.Trim(),
                            Notes = (u.Notes ?? "").Trim()
                        };
                        next.Resources.Add(added);
                        diffs.Add("新增资源[" + name + "]：" + added.Quantity + added.Unit + (added.IsDepleted() ? "（已耗尽）" : ""));
                    } else {
                        int oldQty = existing.Quantity;
                        bool oldDep = existing.IsDepleted();
                        int newQty = oldQty;
                        if (u.Quantity.HasValue) newQty = Math.Max(0, u.Quantity.Value);
                        else if (u.Delta.HasValue) newQty = Math.Max(0, oldQty + u.Delta.Value);
                        bool newDep = u.Depleted.HasValue ? u.Depleted.Value : (newQty <= 0);
                        if (newDep) newQty = 0;
                        if (!string.IsNullOrWhiteSpace(u.Unit)) existing.Unit = u.Unit.Trim();
                        if (!string.IsNullOrWhiteSpace(u.Category)) existing.Category = u.Category.Trim();
                        if (!string.IsNullOrWhiteSpace(u.Owner)) existing.Owner = u.Owner.Trim();
                        if (!string.IsNullOrWhiteSpace(u.Notes)) existing.Notes = u.Notes.Trim();
                        existing.Quantity = newQty;
                        existing.Depleted = newDep;
                        if (oldQty != newQty || oldDep != existing.IsDepleted()) {
                            diffs.Add("资源[" + name + "]：" + oldQty + existing.Unit + " -> " + newQty + existing.Unit
                                + (existing.IsDepleted() ? "（已耗尽）" : ""));
                        }
                    }
                }
            }

            if (delta.ForeshadowUpdates != null) {
                for (int i = 0; i < delta.ForeshadowUpdates.Count; i++) {
                    ForeshadowItem u = delta.ForeshadowUpdates[i];
                    if (u == null || (string.IsNullOrWhiteSpace(u.Id) && string.IsNullOrWhiteSpace(u.Title))) continue;
                    string id = (u.Id ?? "").Trim();
                    string title = (u.Title ?? "").Trim();
                    ForeshadowItem existing = null;
                    if (!string.IsNullOrEmpty(id))
                        existing = next.Foreshadows.FirstOrDefault(f => string.Equals((f.Id ?? "").Trim(), id, StringComparison.OrdinalIgnoreCase));
                    if (existing == null && !string.IsNullOrEmpty(title))
                        existing = next.Foreshadows.FirstOrDefault(f => string.Equals((f.Title ?? "").Trim(), title, StringComparison.OrdinalIgnoreCase));

                    string normStatus = NormalizeForeshadowStatus(u.Status);
                    if (existing == null) {
                        string newId = string.IsNullOrEmpty(id) ? NextForeshadowId(next) : id;
                        var added = new ForeshadowItem {
                            Id = newId,
                            Title = string.IsNullOrEmpty(title) ? newId : title,
                            Detail = (u.Detail ?? "").Trim(),
                            PlantedChapter = u.PlantedChapter > 0 ? u.PlantedChapter : chapterNumber,
                            LastMentionedChapter = chapterNumber,
                            TargetChapter = u.TargetChapter > 0 ? u.TargetChapter : 0,
                            Status = normStatus,
                            Entities = u.Entities != null ? u.Entities.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Trim()).Distinct().ToList() : new List<string>(),
                            Resolution = (u.Resolution ?? "").Trim()
                        };
                        next.Foreshadows.Add(added);
                        diffs.Add("新增伏笔[" + added.Id + "] " + added.Title + "（" + added.StatusLabel() + "）");
                    } else {
                        string oldStatus = existing.StatusLabel();
                        existing.Status = normStatus;
                        existing.LastMentionedChapter = chapterNumber;
                        if (!string.IsNullOrWhiteSpace(u.Detail)) existing.Detail = u.Detail.Trim();
                        if (u.TargetChapter > 0) existing.TargetChapter = u.TargetChapter;
                        if (!string.IsNullOrWhiteSpace(u.Resolution)) existing.Resolution = u.Resolution.Trim();
                        if (u.Entities != null) {
                            for (int k = 0; k < u.Entities.Count; k++) {
                                string ent = (u.Entities[k] ?? "").Trim();
                                if (ent.Length > 0 && !existing.Entities.Any(x => string.Equals(x, ent, StringComparison.OrdinalIgnoreCase)))
                                    existing.Entities.Add(ent);
                            }
                        }
                        diffs.Add("伏笔[" + existing.Id + "] " + existing.Title + "：" + oldStatus + " -> " + existing.StatusLabel());
                    }
                }
            }

            if (diffs.Count > 0 || chapterNumber > next.LastUpdatedChapter)
                next.LastUpdatedChapter = Math.Max(next.LastUpdatedChapter, chapterNumber);

            return new LedgerApplyResult { UpdatedLedger = next, DiffLines = diffs };
        }

        public static string NormalizeForeshadowStatus(string status) {
            string s = (status ?? "").Trim();
            if (string.Equals(s, "Resolved", StringComparison.OrdinalIgnoreCase) || s == "已回收")
                return "Resolved";
            if (string.Equals(s, "Advancing", StringComparison.OrdinalIgnoreCase) || s == "推进中")
                return "Advancing";
            return "Planted";
        }

        public static string NextForeshadowId(StoryLedger ledger) {
            int max = 0;
            if (ledger != null && ledger.Foreshadows != null) {
                for (int i = 0; i < ledger.Foreshadows.Count; i++) {
                    string id = (ledger.Foreshadows[i].Id ?? "").Trim();
                    if (id.StartsWith("F", StringComparison.OrdinalIgnoreCase)) {
                        int n;
                        if (int.TryParse(id.Substring(1), out n) && n > max) max = n;
                    }
                }
            }
            return string.Format("F{0:000}", max + 1);
        }

        static string EmptyLabel(string v) {
            return string.IsNullOrWhiteSpace(v) ? "（空）" : v;
        }
    }
}
