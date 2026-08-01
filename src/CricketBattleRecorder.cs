using System;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using GameData.Domains;
using GameData.Domains.Item;
using GameData.Utilities;
using HarmonyLib;

namespace QuquData
{
    /// <summary>一只蛐蛐在某一时刻的快照。</summary>
    internal sealed class CricketSnapshot
    {
        public string Name;
        public int ItemId;
        public int ColorId = -1;
        public int PartId = -1;
        public int Level;
        public bool IsTrash;
        public int MaxHp;
        public int MaxSp;
        public int Hp;
        public int Sp;
        public int Durability;
        public int Vigor;
        public int Strength;
        public int Bite;
        public int Deadliness;
        public int Damage;
        public int Cripple;
        public int Defence;
        public int DamageReduce;
        public int Counter;
        public int WinsCount;
        public int LossesCount;
        public int Spirit;
        public int CricketValue;
        public bool IsSmart;
        public bool IsFail;

        public static CricketSnapshot FromKey(ItemKey key)
        {
            var battler = new CricketBattler(key);
            var s = FromBattler(battler);
            s.Name = CricketBackendExtensions.CalcCricketName(key);
            s.ItemId = key.Id;
            return s;
        }

        public static CricketSnapshot FromBattler(CricketBattler battler)
        {
            CricketData data = battler.CricketData;
            var s = new CricketSnapshot
            {
                Name = null,
                ItemId = battler.Key.Id,
                Level = battler.Level,
                IsTrash = battler.IsTrash,
                MaxHp = battler.MaxHP,
                MaxSp = battler.MaxSP,
                Hp = battler.HP,
                Sp = battler.SP,
                Durability = battler.Durability,
                Vigor = battler.Vigor,
                Strength = battler.Strength,
                Bite = battler.Bite,
                Deadliness = battler.Deadliness,
                Damage = battler.Damage,
                Cripple = battler.Cripple,
                Defence = battler.Defence,
                DamageReduce = battler.DamageReduce,
                Counter = battler.Counter,
                WinsCount = data?.WinsCount ?? 0,
                LossesCount = data?.LossesCount ?? 0,
                Spirit = data?.Spirit ?? 0,
                CricketValue = data?.CricketValue ?? 0,
                IsSmart = data?.IsSmart ?? false,
                IsFail = battler.IsFail,
            };
            ResolveSpeciesIds(battler.Key, out s.ColorId, out s.PartId);
            return s;
        }

        /// <summary>读蛐蛐种类 id（体色 ColorId + 部位 PartId，Config.CricketParts 索引）。读取失败记 -1，不影响记录。</summary>
        internal static void ResolveSpeciesIds(ItemKey key, out int colorId, out int partId)
        {
            colorId = -1;
            partId = -1;
            try
            {
                Cricket cricket = DomainManager.Item.GetElement_Crickets(key.Id);
                if (cricket != null)
                {
                    colorId = cricket.GetColorId();
                    partId = cricket.GetPartId();
                }
            }
            catch (Exception)
            {
                // 临时生成的蛐蛐可能不在存档集合里，记 -1 即可
            }
        }
    }

    /// <summary>记录一场斗蛐蛐并追加到 jsonl 文件。</summary>
    internal static class CricketBattleRecorder
    {
        private static readonly string LogFilePath = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "Mod", "ququ-data", "cricket_battles.jsonl"));

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = false,
            IncludeFields = true, // CricketSnapshot 用的是公共字段，不加不会序列化
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        // 事件模拟战：SetBattlers 时暂存双方初始快照，GetBattleResult 时补全结果
        private static CricketSnapshot _pendingA;
        private static CricketSnapshot _pendingB;
        private static CricketBattler _liveA;
        private static CricketBattler _liveB;

        public static string LogPath => LogFilePath;

        /// <summary>Debug 模式开关（游戏内 Mod 设置界面控制）：开启才写本地 jsonl，HTTP 上报恒发。</summary>
        public static bool DebugMode;

        public static void OnSetBattlers(ItemKey keyA, ItemKey keyB)
        {
            try
            {
                _pendingA = CricketSnapshot.FromKey(keyA);
                _pendingB = CricketSnapshot.FromKey(keyB);
            }
            catch (Exception ex)
            {
                AdaptableLog.Warning($"[ququ-data] OnSetBattlers failed: {ex}", false);
            }
        }

        public static void OnGetBattleResultPrefix()
        {
            // GetBattleResult 返回前会把静态字段置空，必须在 prefix 里拿到战斗中的对象引用
            try
            {
                _liveA = AccessTools
                    .Field(typeof(CricketBattleSimulator), "_cricketBattlerA")
                    .GetValue(null) as CricketBattler;
                _liveB = AccessTools
                    .Field(typeof(CricketBattleSimulator), "_cricketBattlerB")
                    .GetValue(null) as CricketBattler;
            }
            catch (Exception ex)
            {
                AdaptableLog.Warning($"[ququ-data] GetBattleResult prefix failed: {ex}", false);
            }
        }

        public static void OnGetBattleResultPostfix(int result)
        {
            try
            {
                if (_pendingA == null || _pendingB == null)
                    return;

                var record = new
                {
                    Kind = "EventBattle",
                    Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    Result = result, // 0 = 左胜, 1 = 右胜, 其他 = 不战
                    ResultText = result == 0 ? "LeftWin" : result == 1 ? "RightWin" : "NoFight",
                    Left = new { Initial = _pendingA, Final = FinalOf(_liveA) },
                    Right = new { Initial = _pendingB, Final = FinalOf(_liveB) },
                };
                Write(record);
                AdaptableLog.Info(
                    $"[ququ-data] Cricket battle: {_pendingA.Name} vs {_pendingB.Name} -> {record.ResultText}");
            }
            catch (Exception ex)
            {
                AdaptableLog.Warning($"[ququ-data] GetBattleResult postfix failed: {ex}", false);
            }
            finally
            {
                _pendingA = null;
                _pendingB = null;
                _liveA = null;
                _liveB = null;
            }
        }

        public static void OnSettlementWager(ItemDomain instance, bool win, ItemKey[] taiwuCricketKeys, short[] durabilityList)
        {
            try
            {
                int enemyId = Traverse.Create(instance).Field("_cricketBattleEnemyId").GetValue<int>();
                string enemyName = enemyId >= 0
                    ? DomainManager.Character.GetName(enemyId, true)
                    : "(unknown)";

                int count = taiwuCricketKeys?.Length ?? 0;
                var crickets = new object[count];
                for (int i = 0; i < count; i++)
                {
                    CricketSnapshot.ResolveSpeciesIds(taiwuCricketKeys[i], out int colorId, out int partId);
                    crickets[i] = new
                    {
                        Name = CricketBackendExtensions.CalcCricketName(taiwuCricketKeys[i]),
                        ItemId = taiwuCricketKeys[i].Id,
                        ColorId = colorId,
                        PartId = partId,
                        DurabilityAfter = durabilityList != null && i < durabilityList.Length
                            ? (int)durabilityList[i]
                            : -1,
                    };
                }

                var record = new
                {
                    Kind = "WagerBattle",
                    Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    ResultText = win ? "TaiwuWin" : "TaiwuLose",
                    EnemyCharId = enemyId,
                    EnemyName = enemyName,
                    TaiwuCrickets = crickets,
                };
                Write(record);
                AdaptableLog.Info(
                    $"[ququ-data] Cricket wager battle vs {enemyName}: {(win ? "Win" : "Lose")} ({count} crickets)");
            }
            catch (Exception ex)
            {
                AdaptableLog.Warning($"[ququ-data] SettlementCricketWager hook failed: {ex}", false);
            }
        }

        private static object FinalOf(CricketBattler battler)
        {
            if (battler == null)
                return null;
            return new
            {
                battler.HP,
                battler.SP,
                battler.Durability,
                IsFail = battler.IsFail,
            };
        }

        private static void Write(object record)
        {
            string json = JsonSerializer.Serialize(record, JsonOptions);
            if (DebugMode)
            {
                // 本地 jsonl 仅作 debug，由游戏内 Mod 设置的「Debug模式」开关控制
                string dir = Path.GetDirectoryName(LogFilePath);
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                File.AppendAllText(LogFilePath, json + "\n");
            }
            // HTTP 上报不受 DebugMode 影响（失败丢弃不重试）
            BattleUploader.Upload(json);
        }
    }

    /// <summary>事件脚本模拟的斗蛐蛐（促织大会、事件决斗等）：记录双方蛐蛐。</summary>
    [HarmonyPatch(typeof(CricketBattleSimulator), nameof(CricketBattleSimulator.SetBattlers))]
    internal static class SetBattlersPatch
    {
        private static void Postfix(ItemKey battlerAItemKey, ItemKey battlerBItemKey)
        {
            CricketBattleRecorder.OnSetBattlers(battlerAItemKey, battlerBItemKey);
        }
    }

    [HarmonyPatch(typeof(CricketBattleSimulator), nameof(CricketBattleSimulator.GetBattleResult))]
    internal static class GetBattleResultPatch
    {
        private static void Prefix()
        {
            CricketBattleRecorder.OnGetBattleResultPrefix();
        }

        private static void Postfix(int __result)
        {
            CricketBattleRecorder.OnGetBattleResultPostfix(__result);
        }
    }

    /// <summary>玩家与 NPC 的赌注斗蛐蛐结算：记录胜负、双方身份和太吾蛐蛐的赛后耐久。</summary>
    [HarmonyPatch(typeof(ItemDomain), nameof(ItemDomain.SettlementCricketWager))]
    internal static class SettlementCricketWagerPatch
    {
        private static void Prefix(ItemDomain __instance, bool win, ItemKey[] taiwuCricketKeys, short[] durabilityList)
        {
            CricketBattleRecorder.OnSettlementWager(__instance, win, taiwuCricketKeys, durabilityList);
        }
    }
}
