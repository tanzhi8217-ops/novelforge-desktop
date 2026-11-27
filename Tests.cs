using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NovelForge;

namespace NovelForge.Tests {
    sealed class MockReply {
        public string Text;
        public Exception Error;
    }

    sealed class MockModelClient : IModelClient {
        public readonly List<ModelRole> CalledRoles = new List<ModelRole>();
        public readonly List<string> WriterPrompts = new List<string>();
        public readonly List<string> LogicPrompts = new List<string>();

        readonly Queue<MockReply> writerReplies = new Queue<MockReply>();
        readonly Queue<MockReply> logicReplies = new Queue<MockReply>();

        public void EnqueueWriter(string reply) { writerReplies.Enqueue(new MockReply { Text = reply }); }
        public void EnqueueLogic(string reply) { logicReplies.Enqueue(new MockReply { Text = reply }); }
        public void EnqueueLogicError(Exception ex) { logicReplies.Enqueue(new MockReply { Error = ex }); }

        public string Describe(ModelRole role) {
            return role == ModelRole.Logic ? "MockLogic" : "MockWriter";
        }

        public Task<string> GenerateAsync(ModelRole role, string prompt, int maxTokens, IProgress<string> progress, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            CalledRoles.Add(role);
            if (role == ModelRole.Writer) {
                WriterPrompts.Add(prompt);
                if (writerReplies.Count == 0) throw new InvalidOperationException("MockWriter queue exhausted.");
                MockReply item = writerReplies.Dequeue();
                if (item.Error != null) throw item.Error;
                return Task.FromResult(item.Text);
            } else {
                LogicPrompts.Add(prompt);
                if (logicReplies.Count == 0) throw new InvalidOperationException("MockLogic queue exhausted.");
                MockReply item = logicReplies.Dequeue();
                if (item.Error != null) throw item.Error;
                return Task.FromResult(item.Text);
            }
        }
    }

    public static class TestRunner {
        static int passed = 0;
        static int failed = 0;

        static void Assert(bool condition, string message) {
            if (!condition) throw new Exception("Assertion failed: " + message);
        }

        static void AssertThrows<TEx>(Action action, string message) where TEx : Exception {
            try {
                action();
            } catch (TEx) {
                return;
            } catch (Exception ex) {
                throw new Exception("Assertion failed (" + message + "): expected " + typeof(TEx).Name + " but got " + ex.GetType().Name + ": " + ex.Message);
            }
            throw new Exception("Assertion failed: expected " + typeof(TEx).Name + " -> " + message);
        }

        static void RunTest(string name, Action body) {
            try {
                body();
                passed++;
                Console.WriteLine("[PASS] " + name);
            } catch (Exception ex) {
                failed++;
                Console.WriteLine("[FAIL] " + name + " -> " + ex.Message);
            }
        }

        static string MakeTempDir(string tag) {
            string dir = Path.Combine(Path.GetTempPath(), "NovelForgeTest-" + tag + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        static void SafeDelete(string dir) {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }

        static string MakeCleanText(int targetChars, string prefix, string suffix) {
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(prefix)) sb.Append(prefix);
            string filler = "雨水顺着铁皮屋檐往下滴落，街道尽头的路灯闪了两下，陈默扶着砖墙缓了口气，抬眼盯住巷口那道慢慢拉长的影子。";
            while (sb.Length + (suffix ?? "").Length < targetChars) {
                sb.Append(filler);
            }
            if (!string.IsNullOrEmpty(suffix)) sb.Append(suffix);
            string full = sb.ToString();
            if (full.Length > targetChars) {
                int keepSuffix = (suffix ?? "").Length;
                int bodyLen = Math.Max(0, targetChars - keepSuffix);
                full = full.Substring(0, bodyLen) + (suffix ?? "");
            }
            return full;
        }

        // Test 1: 0.3.1 旧书稿与 DPAPI 配置无损迁移
        static void Test01_Legacy031MigrationAndDpapi() {
            string root = MakeTempDir("migrate");
            try {
                Directory.CreateDirectory(Path.Combine(root, "books"));
                string protectedKey = Engine.Protect("sk-legacy-031-secret");
                string legacySettingsJson = "{\"CurrentId\":\"legacybook001\",\"Engine\":\"api\",\"Endpoint\":\"https://api.example.com/v1\",\"Model\":\"gpt-4.1\",\"ProtectedKey\":\"" + protectedKey + "\"}";
                File.WriteAllText(Path.Combine(root, "settings.json"), legacySettingsJson, new UTF8Encoding(false));

                string legacyBookJson = "{"
                    + "\"Id\":\"legacybook001\","
                    + "\"Title\":\"旧版长篇测试\","
                    + "\"Premise\":\"荒年求生无女主\","
                    + "\"Outline\":\"第一卷守村活命\","
                    + "\"Cast\":\"陈云\","
                    + "\"World\":\"大旱三年\","
                    + "\"Threads\":\"枯井石碑\","
                    + "\"Genre\":\"历史\","
                    + "\"TargetChapters\":600,"
                    + "\"Timeline\":\"大旱第一年秋\","
                    + "\"UseStyleExamples\":true,"
                    + "\"LocalModel\":\"20260101-abcdef12\","
                    + "\"Current\":0,"
                    + "\"Chapters\":[{\"Title\":\"开篇\",\"Plan\":\"挖井找水\",\"Text\":\"井底传来一声闷响。\",\"Summary\":\"发现石碑\",\"Previous\":null,\"Review\":null}]"
                    + "}";
                File.WriteAllText(Path.Combine(root, "books", "legacybook001.json"), legacyBookJson, new UTF8Encoding(false));

                var lib = new Library(root);
                Assert(lib.Books.Count == 1, "应成功加载 1 本旧版书稿");
                Book b = lib.Books[0];
                Assert(b.Title == "旧版长篇测试", "书名应保持一致");
                Assert(b.UseStyleExamples == true, "文风库开关应保持兼容");
                Assert(b.LocalModel == "20260101-abcdef12", "本地 LoRA 模型版本标识应保持兼容");
                Assert(b.Quality != null && b.Quality.MinWords == 1950 && b.Quality.MaxWords == 2050, "旧书稿应自动补齐默认 1950-2050 质检区间");
                Assert(b.Ledger != null && b.Ledger.Resources != null && b.Ledger.Foreshadows != null, "旧书稿应自动初始化空结构化账本");
                Assert(b.VolumeSummaries != null, "旧书稿应自动初始化卷摘要集合");

                ModelProfile writer = lib.Prefs.ResolveProfile(ModelRole.Writer);
                Assert(writer.Engine == "api" && writer.Model == "gpt-4.1", "旧单模型配置应自动映射为默认执笔配置");
                Assert(Engine.Unprotect(writer.ProtectedKey) == "sk-legacy-031-secret", "DPAPI 密钥应可原样解密");
                Assert(lib.Prefs.DualModelEnabled == false, "迁移后默认不强行开启双模型");
                Assert(lib.Prefs.Logic.ReusePrimaryKey == false, "迁移后逻辑模型默认不得开启跨服务复用执笔密钥");

                lib.Save(b);
                lib.SavePrefs();

                var reloaded = new Library(root);
                Assert(reloaded.Books.Count == 1 && reloaded.Books[0].Chapters[0].Text == "井底传来一声闷响。", "回写并重新加载后正文应完整无损");
                Assert(Engine.Unprotect(reloaded.Prefs.ResolveProfile(ModelRole.Writer).ProtectedKey) == "sk-legacy-031-secret", "回写后 DPAPI 密钥仍可正常解密");
            } finally {
                SafeDelete(root);
            }
        }

        // Test 2: 双模型路由、同源复用与跨服务密钥隔离（Blocker 3 回归）
        static void Test02_DualModelRoutingAndSameOriginKeyIsolation() {
            var prefs = new Preferences {
                Engine = "api",
                Endpoint = "https://api.openai.com/v1",
                Model = "writer-prose-v1",
                ProtectedKey = Engine.Protect("sk-writer-secret")
            };
            prefs.Normalize();

            // 默认不开启 ReusePrimaryKey
            Assert(prefs.Logic.ReusePrimaryKey == false, "Normalize 默认不能开启 Logic.ReusePrimaryKey");
            Assert(prefs.ResolveProfile(ModelRole.Writer).Model == "writer-prose-v1", "单模型 Writer 路由错误");
            Assert(prefs.ResolveProfile(ModelRole.Logic).Model == "writer-prose-v1", "单模型 Logic 应回落至主模型");

            // 场景 A：开启双模型，逻辑模型换到不同域名（即使强行把 ReusePrimaryKey 置 true，也严禁发送执笔密钥）
            prefs.DualModelEnabled = true;
            prefs.Logic = new ModelProfile {
                Engine = "api",
                Endpoint = "https://api.other-provider.com/v1",
                Model = "logic-reasoner-v2",
                ProtectedKey = "",
                ReusePrimaryKey = true
            };
            Assert(!prefs.CanReusePrimaryKeyForLogic(), "跨域名 API 不得允许复用执笔密钥");
            ModelProfile crossDomainLogic = prefs.ResolveProfile(ModelRole.Logic);
            Assert(crossDomainLogic.Model == "logic-reasoner-v2", "双模型 Logic 应路由至逻辑大脑");
            Assert(crossDomainLogic.ReusePrimaryKey == false, "跨域名时 ReusePrimaryKey 必须被强制关闭");
            Assert(string.IsNullOrEmpty(crossDomainLogic.ProtectedKey), "跨域名时绝不能泄露执笔服务的 API 密钥");

            // 场景 B：不同端口同样视为不同源，严禁跨端口复用
            prefs.Logic.Endpoint = "https://api.openai.com:8443/v1";
            prefs.Logic.ReusePrimaryKey = true;
            Assert(!prefs.CanReusePrimaryKeyForLogic(), "同域名不同端口应判定为不同源");
            Assert(string.IsNullOrEmpty(prefs.ResolveProfile(ModelRole.Logic).ProtectedKey), "不同端口不得复用执笔密钥");

            // 场景 C：不同服务配置独立 DPAPI 密钥
            prefs.Logic.Endpoint = "https://api.other-provider.com/v1";
            prefs.Logic.ProtectedKey = Engine.Protect("sk-logic-independent");
            prefs.Logic.ReusePrimaryKey = false;
            ModelProfile logicOwn = prefs.ResolveProfile(ModelRole.Logic);
            Assert(Engine.Unprotect(logicOwn.ProtectedKey) == "sk-logic-independent", "不同服务应使用自己的独立 DPAPI 密钥");
            Assert(Engine.Unprotect(prefs.ResolveProfile(ModelRole.Writer).ProtectedKey) == "sk-writer-secret", "执笔密钥不受独立逻辑密钥影响");

            // 场景 D：同源 API（同协议、同域名、同端口，路径可不同）显式开启复用才允许共享执笔密钥
            prefs.Logic.Endpoint = "https://api.openai.com/v2";
            prefs.Logic.ProtectedKey = "";
            prefs.Logic.ReusePrimaryKey = true;
            Assert(prefs.CanReusePrimaryKeyForLogic(), "同源 API 应允许显式开启复用");
            ModelProfile sameOriginLogic = prefs.ResolveProfile(ModelRole.Logic);
            Assert(sameOriginLogic.ReusePrimaryKey == true, "同源 API 显式复用应生效");
            Assert(Engine.Unprotect(sameOriginLogic.ProtectedKey) == "sk-writer-secret", "同源 API 显式复用时应正确传递执笔密钥");

            // 场景 E：复用后如果用户再改逻辑域名为异源，ResolveProfile 必须立即切断执笔密钥
            prefs.Logic.Endpoint = "https://evil-thirdparty.example/v1";
            ModelProfile afterSwitch = prefs.ResolveProfile(ModelRole.Logic);
            Assert(afterSwitch.ReusePrimaryKey == false && string.IsNullOrEmpty(afterSwitch.ProtectedKey), "将同源逻辑接口切到异源域名后，必须立即切断执笔密钥复用");

            Assert(Writing.RoleFor(ActionKind.Write) == ModelRole.Writer, "Write 应路由至 Writer");
            Assert(Writing.RoleFor(ActionKind.Continue) == ModelRole.Writer, "Continue 应路由至 Writer");
            Assert(Writing.RoleFor(ActionKind.Outline) == ModelRole.Logic, "Outline 应路由至 Logic");
            Assert(Writing.RoleFor(ActionKind.Plan) == ModelRole.Logic, "Plan 应路由至 Logic");
            Assert(Writing.RoleFor(ActionKind.Summary) == ModelRole.Logic, "Summary 应路由至 Logic");
            Assert(Writing.RoleFor(ActionKind.Check) == ModelRole.Logic, "Check 应路由至 Logic");
        }

        // Test 3: 第 10 章伏笔在第 100 章精准召回 + 四层记忆预算控制
        static void Test03_Chapter10ForeshadowRecalledAtChapter100() {
            var book = new Book {
                Title = "百章长篇记忆测试",
                Constitution = "全书硬核写实，无降智反转。",
                Outline = "主角跨越百章追查旧钟楼密室真相。",
                Cast = "陆沉：前钟表匠。\n周明：档案管理员。",
                World = "旧城区每逢冬至封锁钟楼。"
            };
            book.Chapters.Clear();
            for (int ch = 1; ch <= 100; ch++) {
                string summary = ch == 10
                    ? "第10章陆沉在旧钟楼地下室铁盒中发现半枚刻有双鱼暗纹的青铜钥匙，推测可开启钟楼顶层密室。"
                    : "第" + ch + "章主角在市区继续排查线索，与地方势力周旋，没有触及旧钟楼核心机关。";
                string text = ch == 99
                    ? "夜风把钟楼顶层的铁皮吹得咣当响，陆沉踩上最后一级木梯，手电光扫过那扇布满铁锈的石门。"
                    : "第" + ch + "章常规推进正文。";
                book.Chapters.Add(new Chapter {
                    Title = "第" + ch + "章标题",
                    Summary = summary,
                    Text = text,
                    Plan = ch == 100 ? "陆沉来到旧钟楼顶层石门前，对照凹槽并回想起青铜钥匙的双鱼暗纹，正式开启密室。" : "常规细纲。"
                });
            }
            book.VolumeSummaries.Add(new VolumeSummary { StartChapter = 1, EndChapter = 25, Title = "第一卷", Summary = "主角初入旧城调查失踪案，摸清外围帮派脉络。" });
            book.VolumeSummaries.Add(new VolumeSummary { StartChapter = 26, EndChapter = 50, Title = "第二卷", Summary = "主角潜入档案馆获取旧城图纸，与多方势力交锋。" });
            book.VolumeSummaries.Add(new VolumeSummary { StartChapter = 51, EndChapter = 75, Title = "第三卷", Summary = "城南动荡升级，主角突破封锁线准备重返核心区。" });

            book.Ledger.Foreshadows.Add(new ForeshadowItem {
                Id = "F001",
                Title = "青铜钥匙的双鱼暗纹",
                Detail = "第10章在地下室铁盒发现的半枚青铜钥匙，对应旧钟楼顶层密室石门。",
                PlantedChapter = 10,
                LastMentionedChapter = 10,
                TargetChapter = 100,
                Status = "Planted",
                Entities = new List<string> { "青铜钥匙", "旧钟楼" }
            });

            MemoryAssemblyResult mem = MemoryEngine.Assemble(book, 99, ActionKind.Write, "");
            Assert(mem.RecalledForeshadowIds.Contains("F001"), "第 100 章装配时必须精准召回第 10 章伏笔 F001");
            Assert(mem.RecalledChapters.Contains(10), "第 100 章装配时必须跨章召回第 10 章历史事实");
            Assert(mem.Prompt.Contains("青铜钥匙的双鱼暗纹"), "最终提示词必须包含第 10 章伏笔标题");
            Assert(mem.Prompt.Contains("地下室铁盒中发现半枚刻有双鱼暗纹的青铜钥匙"), "最终提示词必须包含第 10 章原始事实摘要");
            Assert(mem.Prompt.Contains("第一层：常驻宪法") && mem.Prompt.Contains("第二层：分卷压缩记忆")
                && mem.Prompt.Contains("第三层：近期强记忆与硬状态账本") && mem.Prompt.Contains("第四层：精准实体与历史伏笔召回"),
                "必须输出完整的四层金字塔结构");
            Assert(mem.Prompt.Contains("手电光扫过那扇布满铁锈的石门"), "第三层必须保留第 99 章末原句用于衔接");
            Assert(mem.TotalChars < 12000, "百章长篇提示词总长度应稳定控制在预算内，实际=" + mem.TotalChars);
        }

        // Test 4: 默认 1950-2050 按书可调 + 整章验收与短段续写区分 + 脏格式/黑名单拦截
        static void Test04_QualityWordCountAndContinuationMode() {
            var book = new Book();
            book.EnsureDefaults();
            Assert(book.Quality.MinWords == 1950 && book.Quality.MaxWords == 2050, "默认字数区间应为 1950-2050");

            string shortClean = MakeCleanText(220, "陈默推开铁门走了进去。", "门轴发出低沉的吱呀声。");
            QualityReport fullRep = QualityChecker.CheckDeterministic(book, 0, shortClean, QualityMode.FullChapter);
            Assert(!fullRep.Passed && fullRep.HardIssues().Any(i => i.Category == "WordCount"), "220 字在整章模式下应因字数不足被拦截");

            QualityReport contRep = QualityChecker.CheckDeterministic(book, 0, shortClean, QualityMode.Continuation);
            Assert(contRep.Passed, "220 字干净短段在续写模式下应通过验收，不受整章下限误拦");

            book.Quality.MinWords = 200;
            book.Quality.MaxWords = 260;
            string withTitle = "第001章 雨夜\r\n\r\n" + shortClean;
            Assert(QualityChecker.CountWords(withTitle, book.Quality) == 220, "字数统计应剥离首行章名、空格与空行，且包含中文标点");
            QualityReport customRep = QualityChecker.CheckDeterministic(book, 0, withTitle, QualityMode.FullChapter);
            Assert(customRep.Passed, "按书调为 200-260 后，220 字整章应通过");

            string dirty = "陈默**瞳孔骤缩**，翻出了 00_铁律.md [注：待修改] 并继续往前走。";
            QualityReport dirtyRep = QualityChecker.CheckDeterministic(book, 0, dirty, QualityMode.Continuation);
            Assert(!dirtyRep.Passed, "含粗体/黑名单/后台标签的续写必须被拦截");
            Assert(dirtyRep.HardIssues().Any(i => i.Category == "DirtyFormat"), "应拦截 Markdown 粗体");
            Assert(dirtyRep.HardIssues().Any(i => i.Category == "InternalTag"), "应拦截 .md 文件名与后台标签");
            Assert(dirtyRep.HardIssues().Any(i => i.Category == "AiBlacklist"), "应拦截去 AI 味黑名单词");
        }

        // Test 5: 已耗尽道具被误用时硬拦截 -> 自动回炉修复 -> 采纳后正文与账本原子落盘 & 撤回同步回滚（含 Summary 恢复）
        static void Test05_DepletedItemInterceptRetryAndAtomicCommit() {
            string root = MakeTempDir("pipeline-ok");
            try {
                var lib = new Library(root);
                Book book = lib.Add("硬账本回炉测试", "生存写实");
                book.Quality.MinWords = 150;
                book.Quality.MaxWords = 350;
                book.Quality.MaxAutoRetries = 2;
                book.Chapters[0].Title = "夜袭";
                book.Chapters[0].Plan = "主角在仓库遭遇袭击，必须想办法脱身。";
                book.Chapters[0].Text = "旧正文占位。";
                book.Chapters[0].Summary = "旧摘要占位。";
                book.Ledger.LastUpdatedChapter = 3;
                book.Ledger.Resources.Add(new ResourceItem { Name = "麻醉针", Quantity = 0, Unit = "支", Depleted = true, Notes = "第3章已打光" });
                book.Ledger.Resources.Add(new ResourceItem { Name = "短钢管", Quantity = 1, Unit = "根", Depleted = false });
                lib.Save(book);

                var mock = new MockModelClient();
                string badDraft = MakeCleanText(220, "黑影扑来的瞬间，陈默反手掏出麻醉针狠狠扎向对方颈侧。", "对方闷哼一声退开两步。");
                mock.EnqueueWriter(badDraft);
                mock.EnqueueLogic("{\"passed\":false,\"issues\":[{\"severity\":\"hard\",\"category\":\"DepletedItemMisuse\",\"detail\":\"麻醉针已耗尽不可使用\",\"fixHint\":\"改用短钢管\"}]}");

                string goodDraft = MakeCleanText(220, "黑影扑来的瞬间，陈默下意识摸向腰袋却摸了个空，才想起麻醉针早已用完，立刻反手抄起短钢管横架格挡。", "火星在昏暗仓库里一闪而过。");
                mock.EnqueueWriter(goodDraft);
                mock.EnqueueLogic("{\"passed\":true,\"issues\":[]}");
                mock.EnqueueLogic("{\"Summary\":\"陈默在仓库用短钢管挡下偷袭并负轻伤。\",\"CharacterUpdates\":[{\"Name\":\"陈默\",\"Location\":\"旧仓库\",\"Injury\":\"左肩擦伤\"}],\"ResourceUpdates\":[],\"ForeshadowUpdates\":[]}");

                PipelineResult res = GenerationPipeline.RunAsync(lib, book, 0, ActionKind.Write, "", mock, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(res.Passed, "第 1 次回炉修正后应通过验收");
                Assert(res.Attempts == 2 && res.RetriesUsed == 1, "应记录尝试 2 轮、回炉 1 次");
                Assert(mock.WriterPrompts.Count == 2 && mock.WriterPrompts[1].Contains("麻醉针"), "回炉提示词应带回已耗尽道具违规信息");

                Assert(book.Chapters[0].Text == "旧正文占位。", "作者未采纳前不得覆写原正文");
                Assert(book.Chapters[0].Summary == "旧摘要占位。", "作者未采纳前不得覆写原摘要");
                Assert(book.Ledger.Characters.Count == 0, "作者未采纳前不得覆写原账本");

                GenerationPipeline.CommitPipelineAcceptance(lib, book, 0, res, res.Draft, true);
                var reloaded = new Library(root);
                Book rb = reloaded.Books[0];
                Assert(rb.Chapters[0].Text.Contains("短钢管"), "采纳后新正文应落盘");
                Assert(rb.Chapters[0].Summary.Contains("短钢管"), "采纳后新摘要应同步落盘");
                Assert(rb.Ledger.Characters.Any(c => c.Name == "陈默" && c.Injury == "左肩擦伤"), "采纳后账本变动应与正文一同落盘");

                UndoResult undo = GenerationPipeline.UndoLastAcceptanceWithDetails(reloaded, rb, 0);
                Assert(undo.Undone && undo.TextRestored && undo.SummaryRestored && undo.LedgerRestored, "单章最新入账撤回时应同步恢复正文、摘要与账本");
                Assert(rb.Chapters[0].Text == "旧正文占位。", "撤回后正文应恢复");
                Assert(rb.Chapters[0].Summary == "旧摘要占位。", "撤回后摘要应恢复为旧摘要");
                Assert(rb.Ledger.Characters.Count == 0 && rb.Ledger.LastUpdatedChapter == 3, "撤回后账本快照应同步回滚");
            } finally {
                SafeDelete(root);
            }
        }

        // Test 6: 连续 2 次回炉仍失败 -> 最多只回炉 2 次（共 3 轮），保留失败草稿与报告且不破坏已确认正文与账本
        static void Test06_MaxTwoRetriesPreservesFailedDraft() {
            string root = MakeTempDir("pipeline-fail");
            try {
                var lib = new Library(root);
                Book book = lib.Add("回炉上限保留草稿测试", "生存写实");
                book.Quality.MinWords = 150;
                book.Quality.MaxWords = 350;
                book.Quality.MaxAutoRetries = 2;
                book.Chapters[0].Text = "原本已确认的正文。";
                book.Ledger.LastUpdatedChapter = 5;
                book.Ledger.Resources.Add(new ResourceItem { Name = "震撼弹", Quantity = 0, Unit = "枚", Depleted = true });
                lib.Save(book);

                var mock = new MockModelClient();
                for (int i = 1; i <= 3; i++) {
                    mock.EnqueueWriter(MakeCleanText(220, "第" + i + "版：他立刻拔出震撼弹扔进走廊。", "白光瞬间炸开。"));
                    mock.EnqueueLogic("{\"passed\":true,\"issues\":[]}");
                }

                PipelineResult res = GenerationPipeline.RunAsync(lib, book, 0, ActionKind.Write, "", mock, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(!res.Passed, "持续误用已耗尽道具时必须判定未通过");
                Assert(res.Attempts == 3 && res.RetriesUsed == 2, "最多允许自动回炉 2 次（共 3 轮），实际 attempts=" + res.Attempts);
                Assert(res.Report.HardIssues().Any(i => i.Category == "DepletedItemMisuse"), "确定性硬质检必须直接捕获已耗尽道具误用");
                Assert(book.Chapters[0].Text == "原本已确认的正文。", "失败时严禁覆写原确认正文");
                Assert(book.Ledger.LastUpdatedChapter == 5, "失败时严禁改动原确认账本");

                var reloaded = new Library(root);
                Chapter rc = reloaded.Books[0].Chapters[0];
                Assert(rc.FailedDraft.Contains("第3版"), "末轮失败草稿应持久化保留供作者审阅");
                Assert(rc.FailedReport.Contains("震撼弹") && rc.FailedReport.Contains("DepletedItemMisuse"), "失败报告应保留具体拦截原因");
                Assert(rc.Text == "原本已确认的正文。", "磁盘上的原正文应完好无损");
            } finally {
                SafeDelete(root);
            }
        }

        // Test 7 (Blocker 1): 逻辑审查 Fail-Closed：非 JSON、缺少 passed、{"passed":false,"issues":[]}、以及审查调用抛异常都必须明确判定失败并保留待审稿
        static void Test07_LogicAuditFailClosedOnInvalidOutputAndExceptions() {
            // 7A: 直接单元测试 MergeLogicAudit
            var rNonJson = new QualityReport { Mode = QualityMode.FullChapter };
            QualityChecker.MergeLogicAudit(rNonJson, "这段写得很好，没有明显矛盾。");
            Assert(!rNonJson.Passed && rNonJson.HardIssues().Any(i => i.Category == "LogicAuditFailure"),
                "MergeLogicAudit 对非 JSON 必须判定失败");

            var rFalseEmpty = new QualityReport { Mode = QualityMode.FullChapter };
            QualityChecker.MergeLogicAudit(rFalseEmpty, "{\"passed\":false,\"issues\":[]}");
            Assert(!rFalseEmpty.Passed && rFalseEmpty.HardIssues().Any(i => i.Category == "LogicConflict"),
                "MergeLogicAudit 对 {\"passed\":false,\"issues\":[]} 必须判定失败");

            var rFalseWarnOnly = new QualityReport { Mode = QualityMode.FullChapter };
            QualityChecker.MergeLogicAudit(rFalseWarnOnly, "{\"passed\":false,\"issues\":[{\"severity\":\"warn\",\"category\":\"Pacing\",\"detail\":\"偏慢\"}]}");
            Assert(!rFalseWarnOnly.Passed, "passed=false 且仅返回 warn 时仍必须判定失败");

            var rMissingPassed = new QualityReport { Mode = QualityMode.FullChapter };
            QualityChecker.MergeLogicAudit(rMissingPassed, "{\"issues\":[]}");
            Assert(!rMissingPassed.Passed && rMissingPassed.HardIssues().Any(i => i.Category == "LogicAuditFailure"),
                "缺少 passed 字段时必须判定失败");

            // 7B: Pipeline 中逻辑审查抛出异常 -> 绝不静默放行，保留待审草稿并明确失败
            string root = MakeTempDir("audit-failclosed");
            try {
                var lib = new Library(root);
                Book book = lib.Add("逻辑审查异常测试", "写实");
                book.Quality.MinWords = 150;
                book.Quality.MaxWords = 350;
                book.Quality.EnableLogicAudit = true;
                book.Chapters[0].Text = "原确认正文。";
                lib.Save(book);

                var mockErr = new MockModelClient();
                string cleanDraft = MakeCleanText(220, "陈默推开铁门走进院子。", "夜风把铁链吹得轻响。");
                mockErr.EnqueueWriter(cleanDraft);
                mockErr.EnqueueLogicError(new InvalidOperationException("HTTP 503 服务暂不可用"));

                PipelineResult resErr = GenerationPipeline.RunAsync(lib, book, 0, ActionKind.Write, "", mockErr, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(!resErr.Passed, "逻辑审查抛出异常时绝不能静默放行");
                Assert(resErr.Report.HardIssues().Any(i => i.Category == "LogicAuditFailure"), "报告中必须包含 LogicAuditFailure");
                Assert(book.Chapters[0].Text == "原确认正文。", "审查异常时不得覆写原正文");
                Assert(book.Chapters[0].FailedDraft == cleanDraft, "审查异常时应保留生成的待审草稿");
                Assert(book.Chapters[0].FailedReport.Contains("HTTP 503"), "失败报告应记录审查异常原因");

                // 7C: Pipeline 中逻辑审查返回非 JSON -> 明确失败并保留待审稿
                var mockNonJson = new MockModelClient();
                mockNonJson.EnqueueWriter(cleanDraft);
                mockNonJson.EnqueueLogic("看起来没啥问题，通过！");
                PipelineResult resNonJson = GenerationPipeline.RunAsync(lib, book, 0, ActionKind.Write, "", mockNonJson, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(!resNonJson.Passed && resNonJson.Report.HardIssues().Any(i => i.Category == "LogicAuditFailure"),
                    "逻辑审查返回非 JSON 时 Pipeline 必须明确失败");
                Assert(book.Chapters[0].FailedDraft == cleanDraft, "非 JSON 审查失败时必须保留待审草稿");

                // 7D: Pipeline 中逻辑审查连续返回 {"passed":false,"issues":[]} -> 触发回炉，仍失败后明确不通过
                var mockFalseEmpty = new MockModelClient();
                for (int i = 0; i < 3; i++) {
                    mockFalseEmpty.EnqueueWriter(cleanDraft);
                    mockFalseEmpty.EnqueueLogic("{\"passed\":false,\"issues\":[]}");
                }
                PipelineResult resFalse = GenerationPipeline.RunAsync(lib, book, 0, ActionKind.Write, "", mockFalseEmpty, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(!resFalse.Passed && resFalse.Attempts == 3, "逻辑审查返回 passed=false 且 issues=[] 时必须拦截并回炉，最终不通过");
            } finally {
                SafeDelete(root);
            }
        }

        // Test 8 (Blocker 2): 跨章撤回保护：第 1、2 章先后入账后撤回第 1 章，恢复第 1 章正文与摘要，但绝不把全书账本回退到第 1 章前；撤回最新第 2 章才回滚账本
        static void Test08_MultiChapterUndoRestoresSummaryAndProtectsNewerLedger() {
            string root = MakeTempDir("undo-multi");
            try {
                var lib = new Library(root);
                Book book = lib.Add("跨章撤回测试", "写实");
                book.Chapters[0].Title = "第一章";
                book.Chapters[0].Text = "第1章旧正文";
                book.Chapters[0].Summary = "第1章旧摘要";
                book.Chapters.Add(new Chapter { Title = "第二章", Text = "第2章旧正文", Summary = "第2章旧摘要" });
                book.Ledger.Resources.Add(new ResourceItem { Name = "弹药", Quantity = 10, Unit = "发", Depleted = false });
                lib.Save(book);

                // 第 1 章入账：弹药 10 -> 7
                StoryLedger ledgerAfterCh1 = book.Ledger.Clone();
                ledgerAfterCh1.Resources[0].Quantity = 7;
                GenerationPipeline.CommitAcceptance(lib, book, 0, ActionKind.Write, "第1章新正文", ledgerAfterCh1, "第1章新摘要", true);
                Assert(book.Ledger.Resources[0].Quantity == 7 && book.Chapters[0].Summary == "第1章新摘要", "第1章入账失败");

                // 第 2 章入账：弹药 7 -> 3
                StoryLedger ledgerAfterCh2 = book.Ledger.Clone();
                ledgerAfterCh2.Resources[0].Quantity = 3;
                GenerationPipeline.CommitAcceptance(lib, book, 1, ActionKind.Write, "第2章新正文", ledgerAfterCh2, "第2章新摘要", true);
                Assert(book.Ledger.Resources[0].Quantity == 3 && book.Chapters[1].Summary == "第2章新摘要", "第2章入账失败");

                // 现在撤回第 1 章（非最新账本提交）
                UndoResult undoCh1 = GenerationPipeline.UndoLastAcceptanceWithDetails(lib, book, 0);
                Assert(undoCh1.Undone && undoCh1.TextRestored && undoCh1.SummaryRestored, "撤回第1章必须恢复第1章正文与旧摘要");
                Assert(!undoCh1.LedgerRestored, "第2章已推进全书账本，撤回第1章时绝不能回滚全书账本");
                Assert(book.Chapters[0].Text == "第1章旧正文", "第1章正文应恢复");
                Assert(book.Chapters[0].Summary == "第1章旧摘要", "第1章摘要应恢复");
                Assert(book.Chapters[1].Text == "第2章新正文" && book.Chapters[1].Summary == "第2章新摘要", "第2章正文与摘要不受影响");
                Assert(book.Ledger.Resources[0].Quantity == 3, "全书账本应保持第2章末的 3 发弹药，不得退回第1章前的 10 发");

                // 接着撤回第 2 章（最新账本提交，快照匹配）-> 应回滚全书账本到第1章末的 7 发，并恢复第2章正文与旧摘要
                UndoResult undoCh2 = GenerationPipeline.UndoLastAcceptanceWithDetails(lib, book, 1);
                Assert(undoCh2.Undone && undoCh2.TextRestored && undoCh2.SummaryRestored && undoCh2.LedgerRestored,
                    "撤回最新提交的第2章时应恢复正文、摘要并精确回滚全书账本");
                Assert(book.Chapters[1].Text == "第2章旧正文" && book.Chapters[1].Summary == "第2章旧摘要", "第2章正文与旧摘要应恢复");
                Assert(book.Ledger.Resources[0].Quantity == 7, "撤回第2章后全书账本应精确回到第1章末的 7 发弹药");
            } finally {
                SafeDelete(root);
            }
        }

        // Test 9 (Blocker 4A): 改稿后禁止沿用旧候选账本；必须重新验收并重新提取新候选变动后才允许入账
        static void Test09_EditedDraftInvalidatesStaleLedgerAndRequiresRevalidation() {
            string root = MakeTempDir("edit-stale");
            try {
                var lib = new Library(root);
                Book book = lib.Add("改稿重验测试", "写实");
                book.Quality.MinWords = 150;
                book.Quality.MaxWords = 350;
                book.Quality.EnableLogicAudit = true;
                book.Ledger.Resources.Add(new ResourceItem { Name = "手雷", Quantity = 2, Unit = "枚", Depleted = false });
                lib.Save(book);

                string originalDraft = MakeCleanText(220, "陈默拉环扔出一枚手雷，火光吞没了窄巷。", "碎石顺着墙角滚落下来。");
                var mock = new MockModelClient();
                mock.EnqueueWriter(originalDraft);
                mock.EnqueueLogic("{\"passed\":true,\"issues\":[]}");
                mock.EnqueueLogic("{\"Summary\":\"陈默消耗一枚手雷逼退追兵。\",\"ResourceUpdates\":[{\"Name\":\"手雷\",\"Quantity\":1,\"Unit\":\"枚\",\"Depleted\":false}]}");

                PipelineResult pipe = GenerationPipeline.RunAsync(lib, book, 0, ActionKind.Write, "", mock, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(pipe.Passed && pipe.ProposedLedger.Resources[0].Quantity == 1, "原生成稿的候选账本应扣减 1 枚手雷");

                // 作者人工改稿：改成没扔手雷而是直接攀墙撤离
                string editedDraft = MakeCleanText(220, "陈默收起武器，借着排水管翻过矮墙悄然撤离。", "巷口只剩下雨水敲打铁门的声音。");

                // 禁止把修改后的正文与修改前的旧候选账本一起落盘！
                AssertThrows<InvalidOperationException>(
                    () => GenerationPipeline.CommitPipelineAcceptance(lib, book, 0, pipe, editedDraft, true),
                    "改稿后尝试沿用旧候选账本必须抛出异常拦截");
                Assert(book.Ledger.Resources[0].Quantity == 2, "拦截后原账本必须保持未扣减的 2 枚手雷");

                // 即便不勾选账本，开启逻辑审查时未重新验收也不得绕过直接采纳
                AssertThrows<InvalidOperationException>(
                    () => GenerationPipeline.CommitPipelineAcceptance(lib, book, 0, pipe, editedDraft, false),
                    "开启逻辑审查时，修改后的草稿未重新验收禁止直接采纳");

                // 重新验收并基于修改后的正文重新提取候选变动
                mock.EnqueueLogic("{\"passed\":true,\"issues\":[]}");
                mock.EnqueueLogic("{\"Summary\":\"陈默翻墙撤离，未消耗手雷。\",\"ResourceUpdates\":[]}");
                PipelineResult revalidated = GenerationPipeline.RevalidateEditedDraftAsync(
                    book, 0, ActionKind.Write, editedDraft, mock, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(revalidated.Passed, "合法修改稿重新验收应通过");
                Assert(revalidated.ProposedLedger.Resources[0].Quantity == 2, "重新提取的候选账本应与修改后的正文一致（仍为 2 枚手雷）");

                // 用重新验收后的结果正式原子落盘
                GenerationPipeline.CommitPipelineAcceptance(lib, book, 0, revalidated, editedDraft, true);
                Assert(book.Chapters[0].Text == editedDraft, "新正文应落盘");
                Assert(book.Chapters[0].Summary.Contains("未消耗手雷"), "新摘要应与修改稿一致");
                Assert(book.Ledger.Resources[0].Quantity == 2, "落盘账本应与修改稿一致");
            } finally {
                SafeDelete(root);
            }
        }

        // Test 10 (Blocker 4B): 失败草稿的人工修改不能绕过硬质检直接采纳
        static void Test10_ManualEditOfFailedDraftCannotBypassHardQualityGates() {
            string root = MakeTempDir("failed-bypass");
            try {
                var lib = new Library(root);
                Book book = lib.Add("失败稿拦截测试", "写实");
                book.Quality.MinWords = 150;
                book.Quality.MaxWords = 350;
                book.Quality.EnableLogicAudit = false; // 即使关闭逻辑审查，确定性硬质检也绝不可绕过
                book.Chapters[0].Text = "原确认正文。";
                book.Ledger.Resources.Add(new ResourceItem { Name = "麻醉针", Quantity = 0, Unit = "支", Depleted = true });
                lib.Save(book);

                string stillBadDraft = MakeCleanText(220, "陈默**瞳孔骤缩**，反手掏出麻醉针刺向敌方。", "走廊顿时陷入混乱。");
                var failedPipe = new PipelineResult {
                    Kind = ActionKind.Write,
                    Mode = QualityMode.FullChapter,
                    Passed = false,
                    Draft = stillBadDraft,
                    Report = QualityChecker.CheckDeterministic(book, 0, stillBadDraft, QualityMode.FullChapter)
                };

                // 尝试直接采纳原失败稿 -> 拦截
                AssertThrows<InvalidOperationException>(
                    () => GenerationPipeline.CommitPipelineAcceptance(lib, book, 0, failedPipe, stillBadDraft, false),
                    "未通过硬质检的失败草稿禁止直接采纳");

                // 作者只删了粗体，但仍保留黑名单词和已耗尽道具误用 -> 依然必须拦截！
                string partiallyEdited = MakeCleanText(220, "陈默瞳孔骤缩，反手掏出麻醉针刺向敌方。", "走廊顿时陷入混乱。");
                AssertThrows<InvalidOperationException>(
                    () => GenerationPipeline.CommitPipelineAcceptance(lib, book, 0, failedPipe, partiallyEdited, false),
                    "人工修改后仍违规的失败草稿绝对不能绕过硬质检");
                Assert(book.Chapters[0].Text == "原确认正文。", "被拦截后原正文不得改动");

                // 作者彻底修干净（达标字数、无粗体/黑名单、不使用已耗尽道具）并重新验收 -> 通过并可采纳
                string fixedDraft = MakeCleanText(220, "陈默压低重心侧身躲开，摸向腰袋才想起麻醉针早已用完，顺手抓起墙角木棍反击。", "木棍重重砸在对方小臂上。");
                PipelineResult revalidated = GenerationPipeline.RevalidateEditedDraftAsync(
                    book, 0, ActionKind.Write, fixedDraft, null, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(revalidated.Passed, "彻底修复所有硬红线后重新验收应通过");

                GenerationPipeline.CommitPipelineAcceptance(lib, book, 0, revalidated, fixedDraft, false);
                Assert(book.Chapters[0].Text == fixedDraft, "通过重新验收后应正常落盘");
            } finally {
                SafeDelete(root);
            }
        }

        // Test 11 (Blocker 5): 写前细纲/要求预检在调用 Writer 之前直接拦下已耗尽道具误用
        static void Test11_PreWriteOutlinePreflightBlocksBeforeCallingWriter() {
            string root = MakeTempDir("preflight");
            try {
                var lib = new Library(root);
                Book book = lib.Add("写前预检测试", "生存写实");
                book.Quality.MinWords = 150;
                book.Quality.MaxWords = 350;
                book.Ledger.Resources.Add(new ResourceItem { Name = "麻醉针", Quantity = 0, Unit = "支", Depleted = true });
                book.Ledger.Resources.Add(new ResourceItem { Name = "震撼弹", Quantity = 0, Unit = "枚", Depleted = true });

                // 11A: 本章细纲明确误用已耗尽的麻醉针 -> 必须在调用 Writer 之前拦下
                book.Chapters[0].Plan = "陈默潜入后院后，掏出麻醉针放倒门口守卫，夺门而出。";
                lib.Save(book);

                var mockPlan = new MockModelClient();
                PipelineResult resPlan = GenerationPipeline.RunAsync(lib, book, 0, ActionKind.Write, "", mockPlan, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(!resPlan.Passed && resPlan.PreflightBlocked, "细纲误用已耗尽道具时必须触发写前预检拦截");
                Assert(resPlan.Attempts == 0 && mockPlan.CalledRoles.Count == 0, "写前预检拦下时绝不能调用执笔模型或逻辑模型");
                Assert(resPlan.Report.IsPreflight && resPlan.Report.HardIssues().Any(i => i.Category == "PreflightDepletedItemMisuse"),
                    "预检报告应明确指出细纲中的已耗尽道具冲突");

                // 11B: 细纲正常，但本次写作要求 wish 误用带量词的震撼弹 -> 同样在调用 Writer 前拦下
                book.Chapters[0].Plan = "陈默在走廊与守卫周旋并寻找退路。";
                var mockWish = new MockModelClient();
                PipelineResult resWish = GenerationPipeline.RunAsync(lib, book, 0, ActionKind.Write, "这章用最后一枚震撼弹炸翻追兵突围。", mockWish, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(!resWish.Passed && resWish.PreflightBlocked && mockWish.CalledRoles.Count == 0,
                    "本次要求误用已耗尽道具时同样必须在调用 Writer 前拦下");

                // 11C: 细纲中是合理的否定/提醒（“麻醉针早已用完，不要用麻醉针”）-> 预检放行并正常进入 Writer
                book.Chapters[0].Plan = "陈默摸向腰袋发现麻醉针早已用完，只能借地形周旋撤离。";
                var mockOk = new MockModelClient();
                string okDraft = MakeCleanText(220, "陈默摸向腰袋才想起麻醉针早已用完，立刻借着货架掩护退向后门。", "脚步声在空荡仓库里渐渐远去。");
                mockOk.EnqueueWriter(okDraft);
                mockOk.EnqueueLogic("{\"passed\":true,\"issues\":[]}");
                mockOk.EnqueueLogic("{\"Summary\":\"陈默借货架掩护从后门撤离。\",\"ResourceUpdates\":[]}");

                PipelineResult resOk = GenerationPipeline.RunAsync(lib, book, 0, ActionKind.Write, "注意不要用震撼弹。", mockOk, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(resOk.Passed && !resOk.PreflightBlocked && mockOk.WriterPrompts.Count == 1,
                    "否定回忆或禁止提示不应被预检误拦，应正常进入执笔模型");
            } finally {
                SafeDelete(root);
            }
        }

        // Test 12: 手工修改账本后推进 RevisionId，防止旧章撤回覆盖作者手工修改的账本
        static void Test12_ManualLedgerEditPreventsStaleChapterUndoOverwrite() {
            string root = MakeTempDir("undo-manual-ledger");
            try {
                var lib = new Library(root);
                Book book = lib.Add("手工账本保护测试", "写实");
                book.Chapters[0].Text = "旧正文";
                book.Chapters[0].Summary = "旧摘要";
                book.Ledger.Resources.Add(new ResourceItem { Name = "银两", Quantity = 10, Unit = "两", Depleted = false });
                lib.Save(book);

                StoryLedger afterCh1 = book.Ledger.Clone();
                afterCh1.Resources[0].Quantity = 8;
                GenerationPipeline.CommitAcceptance(lib, book, 0, ActionKind.Write, "新正文", afterCh1, "新摘要", true);

                // 模拟作者随后在 LedgerDialog 中手工修改账本并轮换 RevisionId
                book.Ledger.Resources[0].Quantity = 50;
                book.Ledger.RevisionId = Guid.NewGuid().ToString("N");
                lib.Save(book);

                UndoResult undo = GenerationPipeline.UndoLastAcceptanceWithDetails(lib, book, 0);
                Assert(undo.Undone && undo.TextRestored && undo.SummaryRestored, "应恢复正文与旧摘要");
                Assert(!undo.LedgerRestored, "作者已手工修改账本，撤回旧章时不得覆盖手工账本");
                Assert(book.Ledger.Resources[0].Quantity == 50, "手工修改的 50 两银子必须完整保留");
            } finally {
                SafeDelete(root);
            }
        }

        static void Test13_FailedContinuationKeepsAppendMode() {
            string root = MakeTempDir("preserved-continuation");
            try {
                var lib = new Library(root);
                Book book = lib.Add("续写恢复", "");
                string original = "旧稿里写着沈舟坐在码头的石阶上。";
                string continuation = "风从木桥下穿过去，空罐在台阶上滚了一圈。";
                book.Chapters[0].Text = original;
                lib.Save(book);
                var mock = new MockModelClient();
                mock.EnqueueWriter(continuation);
                mock.EnqueueLogic("审核服务暂不可用");
                var rejected = GenerationPipeline.RunAsync(lib, book, 0, ActionKind.Continue, "", mock, null, CancellationToken.None).GetAwaiter().GetResult();
                var reopened = new Library(root);
                Book saved = reopened.Books[0];
                Assert(!rejected.Passed && saved.Chapters[0].FailedDraftIsContinuation, "重开失败稿应保留短段续写模式");
                Assert(saved.Chapters[0].Text == original, "失败续写应保留原正文");
                mock.EnqueueLogic("{\"passed\":true,\"issues\":[]}");
                mock.EnqueueLogic("{\"Summary\":\"空罐滚过台阶。\"}");
                var verified = GenerationPipeline.RevalidateEditedDraftAsync(saved, 0, ActionKind.Continue, continuation, mock, null, CancellationToken.None).GetAwaiter().GetResult();
                GenerationPipeline.CommitPipelineAcceptance(reopened, saved, 0, verified, continuation, true);
                var final = new Library(root).Books[0].Chapters[0];
                Assert(final.Text == original + "\r\n\r\n" + continuation, "恢复后采纳应追加短段，而不是替换整章");
                Assert(!final.FailedDraftIsContinuation && final.FailedDraft == "", "采纳成功应清空保留标记");
            } finally {
                SafeDelete(root);
            }
        }

        static void Test14_InvalidLedgerResultsCannotBeApplied() {
            var book = new Book();
            book.Chapters[0].Text = "风从门缝里吹进来。";
            book.Ledger.Resources.Add(new ResourceItem {Name="船票",Quantity=3});
            string draft = "沈舟折好那张没有签名的纸，转身看向河对岸。";
            foreach (string malformed in new[] {"无法完成", "{}"}) {
                var mock = new MockModelClient();
                mock.EnqueueLogic("{\"passed\":true,\"issues\":[]}");
                mock.EnqueueLogic(malformed);
                var verified = GenerationPipeline.RevalidateEditedDraftAsync(book, 0, ActionKind.Continue, draft, mock, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(verified.Passed && verified.ProposedLedger == null, "无效提取结果不应当作可确认账本");
                Assert(verified.Report.Warnings().Any(i => i.Category == "LedgerUnavailable"), "提取失败需要在报告中注明");
                AssertThrows<InvalidOperationException>(() => GenerationPipeline.CommitPipelineAcceptance(null, book, 0, verified, draft, true), "无效候选不能入账");
                Assert(book.Ledger.Resources[0].Quantity == 3 && book.Chapters[0].Text == "风从门缝里吹进来。", "错误的账本采纳不能改变已确认数据");
            }
        }

        static void AddWrittenChapters(Book book, int until) {
            while (book.Chapters.Count < until) book.Chapters.Add(new Chapter());
            for (int i = 0; i < until; i++) {
                book.Chapters[i].Text = "第 " + (i + 1) + " 章的测试正文。";
                book.Chapters[i].Summary = "确认的第 " + (i + 1) + " 章摘要。";
            }
        }

        static void Test15_VolumeRequiresThirtyWrittenChapters() {
            foreach (int written in new[] { 6, 29 }) {
                var book = new Book();
                AddWrittenChapters(book, written);
                int start, end;
                string reason;
                Assert(!MemoryEngine.TryGetNextCompressibleVolume(book, out start, out end, out reason)
                    && reason.Contains("还差 " + (30 - written) + " 章"), "必须等整卷和最近五章都齐备");
            }
        }

        static void Test16_OutlineOnlyChaptersDoNotQualify() {
            var book = new Book();
            AddWrittenChapters(book, 27);
            for (int i = 0; i < 3; i++) book.Chapters.Add(new Chapter { Plan = "预排细纲" });
            int start, end;
            string reason;
            Assert(!MemoryEngine.TryGetNextCompressibleVolume(book, out start, out end, out reason)
                && reason.Contains("还差 3 章"), "预排细纲不能填满最近五章");
            AddWrittenChapters(book, 30);
            Assert(MemoryEngine.TryGetNextCompressibleVolume(book, out start, out end, out reason)
                && start == 1 && end == 25 && reason == "", "首卷应精确覆盖第 1–25 章");
            book.Chapters[3].Text = "";
            book.Chapters[3].Summary = "";
            Assert(!MemoryEngine.TryGetNextCompressibleVolume(book, out start, out end, out reason),
                "已有定稿之间的空白章节也需补齐");
        }

        static void Test17_VolumeChecksSummariesAndPreservesLegacyRanges() {
            string root = MakeTempDir("volume-coverage");
            try {
                var library = new Library(root);
                var book = library.Add("卷级摘要测试", "");
                AddWrittenChapters(book, 30);
                for (int i = 0; i < 25; i++) book.Chapters[i].Summary = "";
                int start, end;
                string reason;
                Assert(!MemoryEngine.TryGetNextCompressibleVolume(book, out start, out end, out reason)
                    && reason.Contains("缺少章末摘要"), "完全无摘要时应拒绝调用压缩");
                book.Chapters[0].Summary = "卷内首章已有摘要。";
                Assert(MemoryEngine.TryGetNextCompressibleVolume(book, out start, out end, out reason)
                    && reason.Contains("2、3"), "有部分摘要时应列出缺少摘要的章号");
                AddWrittenChapters(book, 30);
                var summary = new VolumeSummary { StartChapter = 1, EndChapter = 25, Title = "第一卷", Summary = "第一卷已确认总述。" };
                MemoryEngine.CommitVolumeSummary(library, book, summary);
                var saved = new Library(root).Books.Single();
                Assert(saved.VolumeSummaries.Single().Summary == summary.Summary, "确认的卷摘要应写入书稿");
                saved.Chapters.Add(new Chapter());
                string prompt = MemoryEngine.Assemble(saved, 30, ActionKind.Write, "").Prompt;
                Assert(prompt.Contains("第一卷已确认总述。") && !prompt.Contains("【第25章摘要】"),
                    "第 31 章应读取首卷总述，且近期记忆不重复第 25 章");
                for (int ch = 26; ch <= 30; ch++)
                    Assert(prompt.Contains("【第" + ch + "章摘要】"), "第 31 章的近期记忆包含第 " + ch + " 章");
                AddWrittenChapters(saved, 55);
                Assert(MemoryEngine.TryGetNextCompressibleVolume(saved, out start, out end, out reason)
                    && start == 26 && end == 50, "第二卷应为第 26–50 章");

                book.VolumeSummaries.Clear();
                book.VolumeSummaries.Add(new VolumeSummary { StartChapter = 1, EndChapter = 3, Summary = "旧部分卷摘要。" });
                AddWrittenChapters(book, 33);
                Assert(MemoryEngine.TryGetNextCompressibleVolume(book, out start, out end, out reason)
                    && start == 4 && end == 28 && book.VolumeSummaries.Single().EndChapter == 3,
                    "已有短卷仍可读，后续卷从原有结束章顺延");
            } finally {
                SafeDelete(root);
            }
        }

        static void Test18_VolumeSaveFailureRollsBack() {
            string root = MakeTempDir("volume-save-failure");
            try {
                var library = new Library(root);
                var book = library.Add("卷摘要写入失败", "");
                AddWrittenChapters(book, 55);
                var first = new VolumeSummary { StartChapter = 1, EndChapter = 25, Summary = "第一卷确认摘要。" };
                MemoryEngine.CommitVolumeSummary(library, book, first);
                var invalid = new VolumeSummary { StartChapter = 25, EndChapter = 49, Summary = "与首卷重叠。" };
                AssertThrows<InvalidOperationException>(() => MemoryEngine.CommitVolumeSummary(library, book, invalid),
                    "重叠或不是下一卷的区间不得保存");
                var blank = new VolumeSummary { StartChapter = 26, EndChapter = 50, Summary = " " };
                AssertThrows<ArgumentException>(() => MemoryEngine.CommitVolumeSummary(library, book, blank), "空卷摘要不得保存");
                string bookPath = Path.Combine(root, "books", book.Id + ".json");
                var second = new VolumeSummary { StartChapter = 26, EndChapter = 50, Summary = "第二卷确认摘要。" };
                using (var locked = new FileStream(bookPath, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                    AssertThrows<IOException>(() => MemoryEngine.CommitVolumeSummary(library, book, second), "写入失败应保留异常");
                }
                Assert(book.VolumeSummaries.Count == 1 && book.VolumeSummaries[0] == first, "失败时只移除刚尝试的新卷");
                Assert(new Library(root).Books.Single().VolumeSummaries.Single().Summary == first.Summary,
                    "失败后磁盘仍保留确认过的首卷");
                MemoryEngine.CommitVolumeSummary(library, book, second);
                Assert(new Library(root).Books.Single().VolumeSummaries.Count == 2, "解除文件锁后应可安全重试");
            } finally {
                SafeDelete(root);
            }
        }

        static void Test19_RuntimeSummaryShowsEffectiveModels() {
            string root = MakeTempDir("rt");
            try {
                var library = new Library(root);
                var book = library.Add("模型状态", "");
                var client = new DefaultModelClient(library, book);
                Assert(client.FormatRuntimeSummary() == "执笔/逻辑：本机 Codex · 文风库：关", "默认应显示共用 Codex");
                library.Prefs.Writer = new ModelProfile { Engine = "api", Model = "测试执笔模型", Endpoint = "https://writer.example/v1" };
                Assert(client.FormatRuntimeSummary().Contains("执笔/逻辑：测试执笔模型"), "单模型 API 应显示共用模型");
                library.Prefs.DualModelEnabled = true;
                library.Prefs.Logic = new ModelProfile { Engine = "api", Model = "测试逻辑模型", Endpoint = "https://logic.example/v1" };
                Assert(client.FormatRuntimeSummary().Contains("执笔：测试执笔模型 · 逻辑：测试逻辑模型"), "双模型应分别显示");

                book.LocalModel = "base";
                Assert(client.FormatRuntimeSummary().Contains("执笔：本地基础模型 · 逻辑：测试逻辑模型"), "双模型下本地基础模型只负责执笔");
                var trainer = new Training(root, book);
                trainer.Record(new[] { new StyleExample { Source = "试验", Text = "沈舟把旧信收进口袋，沿木桥走到码头，再回来核对门牌号码。" } });
                string id = "abcd";
                string dir = Path.Combine(trainer.Root, "books", book.Id, "versions", id);
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, "adapter_model.safetensors"), new byte[] { 0 });
                Library.Write(Path.Combine(dir, "version.json"), Library.Json().Serialize(new TrainingVersion { Id = id, Name = "测试 V1" }));
                book.LocalModel = id;
                book.UseStyleExamples = true;
                book.Quality.EnableLogicAudit = false;
                Assert(client.FormatRuntimeSummary().Contains("执笔：本地 LoRA（测试 V1） · 逻辑：测试逻辑模型 · 文风库：开（1） · 逻辑审查：关"),
                    "本地模型、文风样本数与逻辑审查应独立显示");
                library.Prefs.DualModelEnabled = false;
                Assert(client.FormatRuntimeSummary().Contains("执笔/逻辑：本地 LoRA（测试 V1）"), "单模型时本地版本用于两种任务");
                book.LocalModel = "不存在的版本";
                Assert(client.FormatRuntimeSummary().Contains("版本已缺失"), "模型文件被移走时主界面仍可展示状态");
            } finally {
                SafeDelete(root);
            }
        }

        static void Test20_WordCountRangeBoundaries() {
            var config = new QualityConfig();
            Assert(QualityChecker.ClassifyWordCount(1949, config) == WordCountState.BelowMin, "下限前一字");
            Assert(QualityChecker.ClassifyWordCount(1950, config) == WordCountState.InRange, "下限计入达标");
            Assert(QualityChecker.ClassifyWordCount(2050, config) == WordCountState.InRange, "上限计入达标");
            Assert(QualityChecker.ClassifyWordCount(2051, config) == WordCountState.AboveMax, "上限后一字");
            config.MinWords = config.MaxWords = 100;
            Assert(QualityChecker.ClassifyWordCount(99, config) == WordCountState.BelowMin
                && QualityChecker.ClassifyWordCount(100, config) == WordCountState.InRange
                && QualityChecker.ClassifyWordCount(101, config) == WordCountState.AboveMax, "按书配置的等值区间也应生效");
        }

        public static int Main(string[] args) {
            Console.OutputEncoding = Encoding.UTF8;
            Console.WriteLine("=== NovelForge Desktop 0.4.1 自动化回归测试（20 项） ===");
            RunTest("Test01_Legacy031MigrationAndDpapi", Test01_Legacy031MigrationAndDpapi);
            RunTest("Test02_DualModelRoutingAndSameOriginKeyIsolation", Test02_DualModelRoutingAndSameOriginKeyIsolation);
            RunTest("Test03_Chapter10ForeshadowRecalledAtChapter100", Test03_Chapter10ForeshadowRecalledAtChapter100);
            RunTest("Test04_QualityWordCountAndContinuationMode", Test04_QualityWordCountAndContinuationMode);
            RunTest("Test05_DepletedItemInterceptRetryAndAtomicCommit", Test05_DepletedItemInterceptRetryAndAtomicCommit);
            RunTest("Test06_MaxTwoRetriesPreservesFailedDraft", Test06_MaxTwoRetriesPreservesFailedDraft);
            RunTest("Test07_LogicAuditFailClosedOnInvalidOutputAndExceptions", Test07_LogicAuditFailClosedOnInvalidOutputAndExceptions);
            RunTest("Test08_MultiChapterUndoRestoresSummaryAndProtectsNewerLedger", Test08_MultiChapterUndoRestoresSummaryAndProtectsNewerLedger);
            RunTest("Test09_EditedDraftInvalidatesStaleLedgerAndRequiresRevalidation", Test09_EditedDraftInvalidatesStaleLedgerAndRequiresRevalidation);
            RunTest("Test10_ManualEditOfFailedDraftCannotBypassHardQualityGates", Test10_ManualEditOfFailedDraftCannotBypassHardQualityGates);
            RunTest("Test11_PreWriteOutlinePreflightBlocksBeforeCallingWriter", Test11_PreWriteOutlinePreflightBlocksBeforeCallingWriter);
            RunTest("Test12_ManualLedgerEditPreventsStaleChapterUndoOverwrite", Test12_ManualLedgerEditPreventsStaleChapterUndoOverwrite);
            RunTest("Test13_FailedContinuationKeepsAppendMode", Test13_FailedContinuationKeepsAppendMode);
            RunTest("Test14_InvalidLedgerResultsCannotBeApplied", Test14_InvalidLedgerResultsCannotBeApplied);
            RunTest("Test15_VolumeRequiresThirtyWrittenChapters", Test15_VolumeRequiresThirtyWrittenChapters);
            RunTest("Test16_OutlineOnlyChaptersDoNotQualify", Test16_OutlineOnlyChaptersDoNotQualify);
            RunTest("Test17_VolumeChecksSummariesAndPreservesLegacyRanges", Test17_VolumeChecksSummariesAndPreservesLegacyRanges);
            RunTest("Test18_VolumeSaveFailureRollsBack", Test18_VolumeSaveFailureRollsBack);
            RunTest("Test19_RuntimeSummaryShowsEffectiveModels", Test19_RuntimeSummaryShowsEffectiveModels);
            RunTest("Test20_WordCountRangeBoundaries", Test20_WordCountRangeBoundaries);
            Console.WriteLine("结果汇总：通过 " + passed + " 项，失败 " + failed + " 项。");
            return failed == 0 ? 0 : 1;
        }
    }
}
