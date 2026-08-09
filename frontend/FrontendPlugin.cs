using System;
using System.IO;
using System.Text;
using Game.Views.Cricket.Combat;
using GameData.Combat.Cricket;
using GameData.Domains.Item.Display;
using HarmonyLib;
using TaiwuModdingLib.Core.Plugin;

namespace QuquData.Frontend
{
    [PluginConfig("QuquDataFrontend", "ququ", "0.7.1")]
    public class FrontendPlugin : TaiwuRemakePlugin
    {
        private Harmony _harmony;

        public override void Initialize()
        {
            _harmony = new Harmony("ququ.data.frontend");
            try
            {
                _harmony.PatchAll(typeof(FrontendPlugin).Assembly);
                DebugLog.Log($"[ququ-data] Frontend plugin initialized, patches applied.");
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] PatchAll FAILED: {ex}");
            }
            CricketMatchRecorder.Init();
            SpiritGrowthChooserWindow.ModIdStr = this.ModIdStr;
            ReadDebugModeSetting();
            ReadCatchCountSetting();
            ReadInjuryHighlightSetting();
            ReadChickenAdoptionSetting();
            ReadSpiritGrowthSetting();
        }

        public override void OnModSettingUpdate()
        {
            ReadDebugModeSetting();
            ReadCatchCountSetting();
            ReadInjuryHighlightSetting();
            ReadChickenAdoptionSetting();
            ReadSpiritGrowthSetting();
        }

        /// <summary>读取游戏内 Mod 设置的「Debug模式」开关。GetSetting 行为未实测，每步打日志方便排查。</summary>
        private void ReadDebugModeSetting()
        {
            try
            {
                DebugLog.Log($"[ququ-data] ReadDebugModeSetting: ModIdStr={this.ModIdStr}");
                // 注意 GetSetting 第三参是 ref 而非 out
                bool enabled = false;
                bool ok = ModManager.GetSetting(this.ModIdStr, "DebugMode", ref enabled);
                DebugLog.Log($"[ququ-data] GetSetting(DebugMode) returned {ok}, value={enabled}");
                if (ok)
                    CricketMatchRecorder.DebugMode = enabled;
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] Read DebugMode setting failed: {ex}");
            }
        }

        /// <summary>读取游戏内 Mod 设置的「抓蛐蛐数量显示」开关（默认开），写入 CatchCountQuerier.Enabled。</summary>
        private void ReadCatchCountSetting()
        {
            try
            {
                // 注意 GetSetting 第三参是 ref 而非 out
                bool show = true;
                bool ok = ModManager.GetSetting(this.ModIdStr, "ShowCatchCount", ref show);
                DebugLog.Log($"[ququ-data] GetSetting(ShowCatchCount) returned {ok}, value={show}");
                if (ok)
                    CatchCountQuerier.Enabled = show;
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] Read ShowCatchCount setting failed: {ex}");
            }
        }

        /// <summary>读取游戏内 Mod 设置的「蛰室受伤高亮」开关（默认开），写入 CricketCollectionInjuryHighlight.Enabled；变化时立即重算当前界面染色。</summary>
        private void ReadInjuryHighlightSetting()
        {
            try
            {
                // 注意 GetSetting 第三参是 ref 而非 out
                bool on = true;
                bool ok = ModManager.GetSetting(this.ModIdStr, "HighlightInjuredCricket", ref on);
                DebugLog.Log($"[ququ-data] GetSetting(HighlightInjuredCricket) returned {ok}, value={on}");
                if (ok && on != CricketCollectionInjuryHighlight.Enabled)
                {
                    CricketCollectionInjuryHighlight.Enabled = on;
                    CricketCollectionInjuryHighlight.ReapplyAll();
                }
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] Read HighlightInjuredCricket setting failed: {ex}");
            }
        }

        /// <summary>读取游戏内 Mod 设置的「元鸡领养信息」开关（默认开），写入 ChickenAdoptionTip.Enabled。</summary>
        private void ReadChickenAdoptionSetting()
        {
            try
            {
                // 注意 GetSetting 第三参是 ref 而非 out
                bool show = true;
                bool ok = ModManager.GetSetting(this.ModIdStr, "ShowChickenAdoptInfo", ref show);
                DebugLog.Log($"[ququ-data] GetSetting(ShowChickenAdoptInfo) returned {ok}, value={show}");
                if (ok)
                    ChickenAdoptionTip.Enabled = show;
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] Read ShowChickenAdoptInfo setting failed: {ex}");
            }
        }

        /// <summary>读取游戏内 Mod 设置的「灵性成长自选」开关（默认开），写入 SpiritGrowthChooserWindow.Enabled。</summary>
        private void ReadSpiritGrowthSetting()
        {
            try
            {
                // 注意 GetSetting 第三参是 ref 而非 out
                bool enabled = true;
                bool ok = ModManager.GetSetting(this.ModIdStr, "SpiritGrowthChoice", ref enabled);
                DebugLog.Log($"[ququ-data] GetSetting(SpiritGrowthChoice) returned {ok}, value={enabled}");
                if (ok)
                    SpiritGrowthChooserWindow.Enabled = enabled;
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] Read SpiritGrowthChoice setting failed: {ex}");
            }
        }

        public override void Dispose()
        {
            _harmony?.UnpatchSelf();
        }
    }

    /// <summary>一只蛐蛐在战斗某一时刻的完整状态快照。</summary>
    internal sealed class CricketStateSnapshot
    {
        public long RuntimeId;
        public int Grade;
        public int CoreHp, CoreSp, Vigor, Strength, Bite, Deadliness;
        public int Damage, Cripple, Defense, DamageReduce, Counter;
        public int Hp, Sp, Durability, MaxDurability;
        public string Skill;
        public int InjuryHp, InjurySp, InjuryVigor, InjuryStrength, InjuryBite;
        public bool IsFail, IsDie;

        public static CricketStateSnapshot From(CricketCombatData data)
        {
            CricketCore core = data.Core;
            CricketInjury injury = data.Injury;
            return new CricketStateSnapshot
            {
                RuntimeId = data.RuntimeId,
                Grade = data.Grade,
                CoreHp = core.Hp,
                CoreSp = core.Sp,
                Vigor = core.Vigor,
                Strength = core.Strength,
                Bite = core.Bite,
                Deadliness = core.Deadliness,
                Damage = core.Damage,
                Cripple = core.Cripple,
                Defense = core.Defense,
                DamageReduce = core.DamageReduce,
                Counter = core.Counter,
                Hp = data.Hp,
                Sp = data.Sp,
                Durability = data.Durability,
                MaxDurability = data.MaxDurability,
                Skill = data.Skill.ToString(),
                InjuryHp = injury.Hp,
                InjurySp = injury.Sp,
                InjuryVigor = injury.Vigor,
                InjuryStrength = injury.Strength,
                InjuryBite = injury.Bite,
                IsFail = data.IsFail,
                IsDie = data.IsDie,
            };
        }
    }

    /// <summary>记录每一局（三局两胜中的一局）蛐蛐对战的双方初始/结束状态和胜负。</summary>
    internal static class CricketMatchRecorder
    {
        private static string _logFilePath;

        /// <summary>Debug 模式开关（游戏内 Mod 设置界面控制）：开启才写本地 jsonl，HTTP 上报恒发。</summary>
        public static bool DebugMode;

        // Simulate 执行前后暂存的快照
        private static CricketStateSnapshot _initL, _initR, _finalL, _finalR;
        private static bool? _leftWin;

        public static void Init()
        {
            _logFilePath = ResolveLogPath();
        }

        public static void OnSimulatePrefix(CricketCombatContext context)
        {
            try
            {
                _initL = CricketStateSnapshot.From(context.CricketL);
                _initR = CricketStateSnapshot.From(context.CricketR);
                _finalL = _finalR = null;
                _leftWin = null;
            }
            catch (Exception)
            {
                // 记录失败不影响游戏
            }
        }

        public static void OnSimulatePostfix(CricketCombatContext context)
        {
            try
            {
                _finalL = CricketStateSnapshot.From(context.CricketL);
                _finalR = CricketStateSnapshot.From(context.CricketR);
                foreach (CricketCombatLog log in context.Logs)
                {
                    if (log is CricketCombatLogCombatEnd end)
                        _leftWin = end.Win;
                }
            }
            catch (Exception)
            {
            }
        }

        public static void OnStartCombatPostfix(CricketCombatBlackBoard blackBoard)
        {
            try
            {
                if (_initL == null || _finalL == null)
                    return;

                CricketCombatDisplayData self = blackBoard.SelfCricket;
                CricketCombatDisplayData enemy = blackBoard.EnemyCricket;
                long selfId = self.Data.RuntimeId;

                // CricketCombatContext 构造时左边是 Self，但按 RuntimeId 核对一遍更稳妥
                bool selfIsLeft = _initL.RuntimeId == selfId;
                CricketStateSnapshot selfInit = selfIsLeft ? _initL : _initR;
                CricketStateSnapshot selfFinal = selfIsLeft ? _finalL : _finalR;
                CricketStateSnapshot enemyInit = selfIsLeft ? _initR : _initL;
                CricketStateSnapshot enemyFinal = selfIsLeft ? _finalR : _finalL;

                bool? selfWin = null;
                if (_leftWin.HasValue)
                    selfWin = selfIsLeft == _leftWin.Value;

                // 种类 id（体色 ColorId + 部位 PartId，改名不影响）；读取失败记 -1，不影响记录
                int selfColorId = -1, selfPartId = -1, enemyColorId = -1, enemyPartId = -1;
                try
                {
                    bool selfIsAlly = blackBoard.IsAlly(selfId);
                    ItemDisplayData selfItem = blackBoard.GetCricketItem(selfIsAlly);
                    ItemDisplayData enemyItem = blackBoard.GetCricketItem(!selfIsAlly);
                    if (selfItem != null)
                    {
                        selfColorId = selfItem.CricketColorId;
                        selfPartId = selfItem.CricketPartId;
                    }
                    if (enemyItem != null)
                    {
                        enemyColorId = enemyItem.CricketColorId;
                        enemyPartId = enemyItem.CricketPartId;
                    }
                }
                catch (Exception)
                {
                }

                var sb = new StringBuilder(1024);
                sb.Append("{\"Kind\":\"UiMatch\"");
                AppendJsonField(sb, "Time", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.Append(",\"Match\":").Append(blackBoard.CurrentMatch + 1);
                AppendJsonField(sb, "ResultText", selfWin.HasValue ? (selfWin.Value ? "SelfWin" : "EnemyWin") : "Unknown");
                sb.Append(",\"Self\":{\"Name\":");
                AppendJsonString(sb, self.Name);
                sb.Append(",\"ColorId\":").Append(selfColorId);
                sb.Append(",\"PartId\":").Append(selfPartId);
                sb.Append(",\"Initial\":");
                AppendSnapshot(sb, selfInit);
                sb.Append(",\"Final\":");
                AppendSnapshot(sb, selfFinal);
                sb.Append('}');
                sb.Append(",\"Enemy\":{\"Name\":");
                AppendJsonString(sb, enemy.Name);
                sb.Append(",\"ColorId\":").Append(enemyColorId);
                sb.Append(",\"PartId\":").Append(enemyPartId);
                sb.Append(",\"Initial\":");
                AppendSnapshot(sb, enemyInit);
                sb.Append(",\"Final\":");
                AppendSnapshot(sb, enemyFinal);
                sb.Append('}');
                sb.Append('}');
                string line = sb.ToString();
                if (DebugMode)
                {
                    // 本地 jsonl 仅作 debug，由游戏内 Mod 设置的「Debug模式」开关控制
                    AppendLine(line);
                }
                // HTTP 上报不受 DebugMode 影响（失败丢弃不重试）
                Uploader.Upload(line);
            }
            catch (Exception)
            {
            }
            finally
            {
                _initL = _initR = _finalL = _finalR = null;
                _leftWin = null;
            }
        }

        internal static void AppendSnapshot(StringBuilder sb, CricketStateSnapshot s)
        {
            sb.Append("{\"Grade\":").Append(s.Grade);
            sb.Append(",\"Hp\":\"").Append(s.Hp).Append('/').Append(s.CoreHp).Append('"');
            sb.Append(",\"Sp\":\"").Append(s.Sp).Append('/').Append(s.CoreSp).Append('"');
            sb.Append(",\"Durability\":\"").Append(s.Durability).Append('/').Append(s.MaxDurability).Append('"');
            sb.Append(",\"Vigor\":").Append(s.Vigor);
            sb.Append(",\"Strength\":").Append(s.Strength);
            sb.Append(",\"Bite\":").Append(s.Bite);
            sb.Append(",\"Deadliness\":").Append(s.Deadliness);
            sb.Append(",\"Damage\":").Append(s.Damage);
            sb.Append(",\"Cripple\":").Append(s.Cripple);
            sb.Append(",\"Defense\":").Append(s.Defense);
            sb.Append(",\"DamageReduce\":").Append(s.DamageReduce);
            sb.Append(",\"Counter\":").Append(s.Counter);
            sb.Append(",\"Skill\":");
            AppendJsonString(sb, s.Skill);
            sb.Append(",\"Injury\":{\"Hp\":").Append(s.InjuryHp)
                .Append(",\"Sp\":").Append(s.InjurySp)
                .Append(",\"Vigor\":").Append(s.InjuryVigor)
                .Append(",\"Strength\":").Append(s.InjuryStrength)
                .Append(",\"Bite\":").Append(s.InjuryBite).Append('}');
            sb.Append(",\"IsFail\":").Append(s.IsFail ? "true" : "false");
            sb.Append(",\"IsDie\":").Append(s.IsDie ? "true" : "false");
            sb.Append('}');
        }

        private static void AppendJsonField(StringBuilder sb, string key, string value)
        {
            sb.Append(",\"").Append(key).Append("\":");
            AppendJsonString(sb, value);
        }

        internal static void AppendJsonString(StringBuilder sb, string value)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }
            sb.Append('"');
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ')
                            sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        private static string ResolveLogPath()
        {
            // 从前端程序集目录向上找游戏根目录下的 Mod/ququ-data
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 5 && dir != null; i++, dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "Mod", "ququ-data");
                if (Directory.Exists(candidate))
                    return Path.Combine(candidate, "cricket_battles.jsonl");
            }
            return Path.Combine(AppContext.BaseDirectory, "cricket_battles.jsonl");
        }

        private static void AppendLine(string line)
        {
            try
            {
                string dir = Path.GetDirectoryName(_logFilePath);
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                using (var stream = new FileStream(_logFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                    writer.WriteLine(line);
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>战斗模拟前：双方蛐蛐的初始状态。</summary>
    [HarmonyPatch(typeof(CricketCombatContext), nameof(CricketCombatContext.Simulate))]
    internal static class CricketSimulatePatch
    {
        private static void Prefix(CricketCombatContext __instance)
        {
            CricketMatchRecorder.OnSimulatePrefix(__instance);
        }

        private static void Postfix(CricketCombatContext __instance)
        {
            CricketMatchRecorder.OnSimulatePostfix(__instance);
        }
    }

    /// <summary>每一局开始时（模拟刚跑完）：把双方名字、归属和快照合并成一条记录。</summary>
    [HarmonyPatch(typeof(CricketCombatBlackBoard), nameof(CricketCombatBlackBoard.StartCombat))]
    internal static class CricketStartCombatPatch
    {
        private static void Postfix(CricketCombatBlackBoard __instance)
        {
            CricketMatchRecorder.OnStartCombatPostfix(__instance);
        }
    }
}
