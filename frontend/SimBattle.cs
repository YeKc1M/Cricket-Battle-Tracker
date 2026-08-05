using System;
using System.Collections.Generic;
using System.Text;
using Config;
using FrameWork;
using Game.Views;
using Game.Views.Cricket;
using Game.Views.Cricket.Combat;
using GameData.Combat.Cricket;
using GameData.Domains.Character;
using GameData.Domains.Character.Display;
using GameData.Domains.Item;
using GameData.Domains.Item.Display;
using GameData.Domains.Map;
using GameData.Domains.Taiwu;
using GameData.Domains.Taiwu.Display;
using GameData.Serializer;
using GameData.Utilities;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace QuquData.Frontend
{
    /// <summary>模拟对战用的独立随机桥：基于 System.Random，不污染 Unity 全局随机流。</summary>
    internal sealed class SimRandomBridge : ICricketExternalBridge
    {
        private readonly System.Random _random = new System.Random();

        public bool CheckPercentProb(int percentProb)
        {
            return _random.Next(100) < percentProb;
        }

        public int Next(int maxValue)
        {
            return maxValue <= 0 ? 0 : _random.Next(maxValue);
        }
    }

    /// <summary>一个出战槽位的选择状态：背包真实蛐蛐（含伤势/灵性加成）或品种模板（满状态）。</summary>
    internal sealed class SimCricketSelector
    {
        /// <summary>true=背包，false=品种模板。</summary>
        public bool UseInventory;

        /// <summary>背包蛐蛐的 ItemKey.Id（UseInventory=true 时有效，-1=未选）。</summary>
        public int InventoryItemId = -1;

        /// <summary>模板体色 id（促织王为王自身的 CricketParts id 1~21，呆物为 0）。</summary>
        public short ColorId = 109;

        /// <summary>模板部位 id（促织王/真色/呆物为 0）。</summary>
        public short PartId = 1;

        public SimCricketSelector Clone()
        {
            return new SimCricketSelector
            {
                UseInventory = UseInventory,
                InventoryItemId = InventoryItemId,
                ColorId = ColorId,
                PartId = PartId,
            };
        }
    }

    /// <summary>
    /// 模板品种的体色选项：促织王（Type=King，占 colorId 槽位、partId=0）、呆物（0）、真色（Type=RealColor）、普通体色（Type=Cyan~White）。
    /// 部位选项随体色联动：促织王/真色/呆物→无部位，普通体色→部位列表。
    /// </summary>
    internal static class SimSpeciesList
    {
        public sealed class Option
        {
            public short Id;
            public string Label;
        }

        public static readonly List<Option> Colors = new List<Option>();
        public static readonly List<Option> Parts = new List<Option>();
        public static readonly List<Option> NoPart = new List<Option>();

        private static bool _built;

        /// <summary>从 Config.CricketParts 构建可选品种清单（首次开窗时调用，失败静默）。</summary>
        public static void EnsureBuilt()
        {
            if (_built)
                return;
            _built = true;
            try
            {
                NoPart.Add(new Option { Id = 0, Label = "无" });
                foreach (CricketPartsItem item in CricketParts.Instance)
                {
                    if (item == null)
                        continue;
                    switch (item.Type)
                    {
                        case ECricketPartsType.Trash:
                            Colors.Add(new Option { Id = item.TemplateId, Label = $"呆物·{item.Name}" });
                            break;
                        case ECricketPartsType.RealColor:
                            Colors.Add(new Option { Id = item.TemplateId, Label = $"真色·{item.Name}" });
                            break;
                        case ECricketPartsType.King:
                            // 促织王的品种键是 (王id, 0)：王条目直接占用 colorId 槽位（真实战斗样本已证实）
                            Colors.Add(new Option { Id = item.TemplateId, Label = $"促织王·{item.Name}" });
                            break;
                        case ECricketPartsType.Parts:
                            Parts.Add(new Option { Id = item.TemplateId, Label = item.Name });
                            break;
                        default:
                            // Cyan/Yellow/Purple/Red/Black/White：普通体色
                            if (item.Type >= ECricketPartsType.Cyan && item.Type <= ECricketPartsType.White)
                                Colors.Add(new Option { Id = item.TemplateId, Label = item.Name });
                            break;
                    }
                }
                DebugLog.Log($"[ququ-data] SimBattle species list: colors={Colors.Count}, parts={Parts.Count}.");
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] SimBattle build species list FAILED: {ex}");
            }
        }

        /// <summary>当前体色选中项对应的部位选项列表（促织王/真色/呆物无部位）。</summary>
        public static List<Option> PartsFor(short colorId)
        {
            if (colorId <= 0)
                return NoPart;
            try
            {
                CricketPartsItem item = CricketParts.Instance[colorId];
                if (item == null)
                    return NoPart;
                switch (item.Type)
                {
                    case ECricketPartsType.King:
                    case ECricketPartsType.Trash:
                    case ECricketPartsType.RealColor:
                        return NoPart;
                    default:
                        return Parts;
                }
            }
            catch (Exception)
            {
                return NoPart;
            }
        }
    }

    /// <summary>
    /// 模拟对战执行器：异步拉背包蛐蛐列表，构造 CricketCombatData，分批跑 N 场模拟，
    /// 每场生成一条 Kind="SimBattle" 记录经 Uploader 上报（逐场 fire-and-forget，与 UiMatch 一致）。
    /// </summary>
    internal static class SimBattleRunner
    {
        // 背包数据缓存（两段异步回调填充：背包物品列表 + 批量 CricketData）
        public static bool InventoryLoading;
        public static string InventoryStatus = "未加载";
        private static Dictionary<int, ItemDisplayData> _allowCrickets;
        private static Dictionary<int, CricketData> _allCricketData;
        private static readonly List<KeyValuePair<int, ItemDisplayData>> _inventoryList =
            new List<KeyValuePair<int, ItemDisplayData>>();

        // 批量模拟状态
        public static bool Running;
        public static int Total, Done, SelfWins;
        public static string LastResult = "";
        public static string RunError = "";
        private static string _batchId;
        private static SimCricketSelector _selfSel, _enemySel;
        private static readonly SimRandomBridge _bridge = new SimRandomBridge();

        public static IReadOnlyList<KeyValuePair<int, ItemDisplayData>> InventoryList => _inventoryList;

        /// <summary>取缓存的背包蛐蛐 CricketData（伤势/灵性），供演示会话合并进 Board。</summary>
        public static bool TryGetCachedCricketData(int itemId, out CricketData data)
        {
            data = null;
            return _allCricketData != null && _allCricketData.TryGetValue(itemId, out data);
        }

        /// <summary>背包蛐蛐缓存是否已加载完成（演示会话的前置条件）。</summary>
        public static bool InventoryReady => !InventoryLoading && _allowCrickets != null;

        /// <summary>取缓存的背包蛐蛐（物品显示数据 + 伤势/灵性映射），供演示会话本地构造太吾显示数据。</summary>
        public static bool TryGetCachedInventory(out Dictionary<int, ItemDisplayData> allowCrickets,
            out Dictionary<int, CricketData> allCricketData)
        {
            allowCrickets = _allowCrickets;
            allCricketData = _allCricketData;
            return _allowCrickets != null;
        }

        // 第二段异步（批量拉 CricketData）暂存的物品键，与回调返回的 List<CricketData> 按下标一一对应
        private static List<ItemKey> _pendingCricketKeys;
        private static DateTime _inventoryRequestUtc;

        /// <summary>
        /// 异步拉取背包蛐蛐列表（进入页面或点「刷新背包」时触发）。
        /// 走角色菜单同款安全路径（TaiwuDomain.GetCricketCombatTaiwuDisplayData 在未载入存档时
        /// 后端 _taiwuChar 为 null 会直接 NRE 崩掉 GameData.exe，不能调）：
        /// 先 GetCharacterItemsDisplayData 拉背包物品，再 GetCricketDataList 批量拉伤势/灵性。
        /// </summary>
        public static void RefreshInventory()
        {
            if (InventoryLoading)
                return;
            try
            {
                int taiwuCharId = SingletonObject.getInstance<BasicGameData>().TaiwuCharId;
                if (taiwuCharId < 0)
                {
                    InventoryStatus = "请先载入存档";
                    return;
                }
                InventoryLoading = true;
                InventoryStatus = "加载中…";
                _inventoryRequestUtc = DateTime.UtcNow;
                CharacterDomainMethod.AsyncCall.GetCharacterItemsDisplayData(null, taiwuCharId, OnInventoryItemsData);
            }
            catch (Exception ex)
            {
                InventoryLoading = false;
                InventoryStatus = "加载失败";
                DebugLog.Log($"[ququ-data] SimBattle refresh inventory FAILED: {ex}");
            }
        }

        /// <summary>第一段回调：背包物品里滤出蛐蛐，再批量拉每只的 CricketData。</summary>
        private static void OnInventoryItemsData(int offset, RawDataPool pool)
        {
            try
            {
                CharacterItemsDisplayData data = null;
                Serializer.Deserialize(pool, offset, ref data);
                if (data?.InventoryItems == null)
                {
                    // 未载入存档时后端返回 null（GetCharacterItemsDisplayData 对无效 charId 直接 return null）
                    InventoryStatus = "未载入存档或读取失败";
                    InventoryLoading = false;
                    return;
                }
                var crickets = new Dictionary<int, ItemDisplayData>();
                var keys = new List<ItemKey>();
                foreach (ItemDisplayData item in data.InventoryItems)
                {
                    if (item == null || item.RealKey.ItemType != 11) // 11 = 蛐蛐
                        continue;
                    crickets[item.Key.Id] = item;
                    keys.Add(item.Key);
                }
                _allowCrickets = crickets;
                if (keys.Count == 0)
                {
                    _allCricketData = null;
                    _pendingCricketKeys = null;
                    FinishInventoryLoad();
                    return;
                }
                _pendingCricketKeys = keys;
                _inventoryRequestUtc = DateTime.UtcNow;
                ItemDomainMethod.AsyncCall.GetCricketDataList(null, keys, OnCricketDataList);
            }
            catch (Exception ex)
            {
                InventoryStatus = "解析失败";
                InventoryLoading = false;
                DebugLog.Log($"[ququ-data] SimBattle parse inventory items FAILED: {ex}");
            }
        }

        /// <summary>第二段回调：List<CricketData> 与请求时的 keys 按下标对应，合并后完成加载。</summary>
        private static void OnCricketDataList(int offset, RawDataPool pool)
        {
            try
            {
                List<CricketData> list = null;
                Serializer.Deserialize(pool, offset, ref list);
                var map = new Dictionary<int, CricketData>();
                if (list != null && _pendingCricketKeys != null)
                {
                    for (int i = 0; i < list.Count && i < _pendingCricketKeys.Count; i++)
                    {
                        if (list[i] != null)
                            map[_pendingCricketKeys[i].Id] = list[i];
                    }
                }
                _allCricketData = map;
                _pendingCricketKeys = null;
                FinishInventoryLoad();
            }
            catch (Exception ex)
            {
                InventoryStatus = "解析失败";
                InventoryLoading = false;
                DebugLog.Log($"[ququ-data] SimBattle parse cricket data FAILED: {ex}");
            }
        }

        private static void FinishInventoryLoad()
        {
            _inventoryList.Clear();
            if (_allowCrickets != null)
            {
                foreach (KeyValuePair<int, ItemDisplayData> pair in _allowCrickets)
                    _inventoryList.Add(pair);
            }
            InventoryStatus = $"共 {_inventoryList.Count} 只";
            InventoryLoading = false;
            DebugLog.Log($"[ququ-data] SimBattle inventory loaded: {_inventoryList.Count} crickets.");
        }

        /// <summary>后端异常断开时回调永不返回：窗口每帧调用，超时解除"加载中"避免界面卡死。</summary>
        public static void CheckInventoryTimeout()
        {
            if (InventoryLoading && (DateTime.UtcNow - _inventoryRequestUtc).TotalSeconds > 10)
            {
                InventoryLoading = false;
                InventoryStatus = "加载超时（后端无响应）";
                DebugLog.Log("[ququ-data] SimBattle inventory load timeout.");
            }
        }

        /// <summary>由背包蛐蛐构造战斗数据，照抄 CricketCombatDisplayData ctor 的做法（含伤势/灵性加成/当前耐久）。</summary>
        private static bool TryBuildFromInventory(int itemId, out CricketCombatData data,
            out string name, out short colorId, out short partId, out string error)
        {
            data = null;
            name = null;
            colorId = -1;
            partId = -1;
            error = null;
            ItemDisplayData displayData = null;
            if (_allowCrickets == null || !_allowCrickets.TryGetValue(itemId, out displayData) || displayData == null)
            {
                error = "背包蛐蛐不存在（请先刷新背包）";
                return false;
            }
            CricketCore core = CricketCoreUtils.BuildCricketBaseProperty(displayData);
            CricketData cricketData = null;
            if (_allCricketData != null)
                _allCricketData.TryGetValue(displayData.Key.Id, out cricketData);
            if (cricketData != null)
                core += (CricketCore)cricketData.SpiritAddProperties;
            colorId = displayData.CricketColorId;
            partId = displayData.CricketPartId;
            ECricketCombatSkillType skill = ResolveSkill(partId, colorId);
            data = new CricketCombatData(colorId == 0, core, skill, displayData.Durability, displayData.MaxDurability);
            if (cricketData != null)
            {
                data.Injury = cricketData;
                data.Sp = data.MaxSp;
                data.Hp = data.MaxHp;
            }
            name = CricketCombatKit.GetCricketName(displayData); // 与真实 UiMatch 记录一致：名称带品级 <color> 标签
            return true;
        }

        /// <summary>由品种模板构造战斗数据：满状态、无伤势/灵性，耐久按游戏生成公式的基础值。</summary>
        private static bool TryBuildFromTemplate(short colorId, short partId, out CricketCombatData data,
            out string name, out string error)
        {
            data = null;
            name = null;
            error = null;
            CricketPartsItem colorItem = CricketParts.Instance[colorId];
            CricketPartsItem partItem = partId > 0 ? CricketParts.Instance[partId] : null;
            if (colorItem == null || (partId > 0 && partItem == null))
            {
                error = $"无效的品种组合 ({colorId},{partId})";
                return false;
            }
            CricketCore core = colorItem;
            if (partItem != null)
                core += (CricketCore)partItem;
            ECricketCombatSkillType skill = ResolveSkill(partId, colorId);
            int durability = CalcTemplateDurability(colorId, partId, core);
            data = new CricketCombatData(colorId == 0, core, skill, (short)durability, (short)durability);
            data.Hp = data.MaxHp;
            data.Sp = data.MaxSp;
            name = CricketCombineHelper.CalcCricketName((colorId, partId))
                .SetGradeColor((colorId: colorId, partId: partId).CalcCricketGrade()); // 对齐真实记录的品级 <color> 标签
            return true;
        }

        /// <summary>促织技能：照抄 CricketCombatDisplayData.ResolveOriginalSkill（-1=无技能）。</summary>
        private static ECricketCombatSkillType ResolveSkill(short partId, short colorId)
        {
            try
            {
                if (!CricketPolymorphHelper.IsCricketPolymorphEnabled)
                    return ECricketCombatSkillType.None;
                int skill = CricketPolymorphHelper.FindCricketSkill(partId, colorId);
                return skill >= 0 ? (ECricketCombatSkillType)skill : ECricketCombatSkillType.None;
            }
            catch (Exception)
            {
                return ECricketCombatSkillType.None;
            }
        }

        /// <summary>
        /// 模板耐久：游戏生成促织时 MaxDurability = (品级+1 + 总耐力/20) * 随机65%~135%（ItemDomain Cricket.Initialize），
        /// 模板取去掉随机因子的基础值。品级规则照抄 Cricket.CalcGrade（促织王/真色 partId=0，即为其自身条目的 Level）。
        /// </summary>
        private static int CalcTemplateDurability(short colorId, short partId, CricketCore core)
        {
            int grade = 0;
            if (colorId >= 0)
            {
                grade = CricketParts.Instance[colorId]?.Level ?? 0;
                if (partId > 0)
                    grade = Math.Max(CricketParts.Instance[partId]?.Level ?? 0, grade);
            }
            return Math.Max(grade + 1 + core.Hp / 20, 1);
        }

        public static bool TryBuildCombatData(SimCricketSelector sel, out CricketCombatData data,
            out string name, out short colorId, out short partId, out string error)
        {
            if (sel.UseInventory)
                return TryBuildFromInventory(sel.InventoryItemId, out data, out name, out colorId, out partId, out error);
            bool ok = TryBuildFromTemplate(sel.ColorId, sel.PartId, out data, out name, out error);
            colorId = ok ? sel.ColorId : (short)-1;
            partId = ok ? sel.PartId : (short)-1;
            return ok;
        }

        /// <summary>开始一批模拟；开跑前先把双方各构造一次验证选择有效。</summary>
        public static bool Start(int count, SimCricketSelector self, SimCricketSelector enemy)
        {
            RunError = "";
            if (!TryBuildCombatData(self, out _, out _, out _, out _, out string err1))
            {
                RunError = "我方：" + err1;
                return false;
            }
            if (!TryBuildCombatData(enemy, out _, out _, out _, out _, out string err2))
            {
                RunError = "对方：" + err2;
                return false;
            }
            _selfSel = self.Clone();
            _enemySel = enemy.Clone();
            Total = count;
            Done = 0;
            SelfWins = 0;
            LastResult = "";
            _batchId = Guid.NewGuid().ToString();
            Running = true;
            DebugLog.Log($"[ququ-data] SimBattle batch started: {_batchId}, count={count}.");
            return true;
        }

        public static void Cancel()
        {
            Running = false;
            DebugLog.Log($"[ququ-data] SimBattle batch cancelled: {_batchId}, done={Done}/{Total}.");
        }

        /// <summary>每帧跑一批（由窗口 Update 驱动），避免 N 场同步循环卡帧。</summary>
        public static void RunBatch(int batchSize)
        {
            if (!Running)
                return;
            try
            {
                for (int i = 0; i < batchSize && Done < Total; i++)
                    RunOne();
                if (Done >= Total)
                {
                    Running = false;
                    DebugLog.Log($"[ququ-data] SimBattle batch finished: {_batchId}, selfWin={SelfWins}/{Total}.");
                }
            }
            catch (Exception ex)
            {
                Running = false;
                RunError = "模拟中断：" + ex.Message;
                DebugLog.Log($"[ququ-data] SimBattle batch FAILED: {ex}");
            }
        }

        /// <summary>跑一场：重新构造双方 CricketCombatData 和 CricketCombatContext，Simulate 得上报一条记录。</summary>
        private static void RunOne()
        {
            string err1 = null, err2 = null;
            if (!TryBuildCombatData(_selfSel, out CricketCombatData selfData, out string selfName,
                    out short selfColor, out short selfPart, out err1)
                || !TryBuildCombatData(_enemySel, out CricketCombatData enemyData, out string enemyName,
                    out short enemyColor, out short enemyPart, out err2))
            {
                throw new InvalidOperationException(err1 ?? err2 ?? "构造战斗数据失败");
            }
            // 我方在左；Simulate 返回值=左胜。context 构造时内部复制双方 data，
            // 因此 selfData/enemyData 保持入场状态（作 Snapshot），context.CricketL/R 是结束状态（作 Final）
            var context = new CricketCombatContext(selfData, enemyData, false, _bridge);
            CricketStateSnapshot selfSnap = CricketStateSnapshot.From(selfData);
            CricketStateSnapshot enemySnap = CricketStateSnapshot.From(enemyData);
            bool selfWin = context.Simulate();
            Done++;
            if (selfWin)
                SelfWins++;
            LastResult = selfWin ? "我方胜" : "对方胜";
            Uploader.Upload(BuildRecord(selfWin, selfName, selfColor, selfPart, selfSnap,
                context.CricketL, enemyName, enemyColor, enemyPart, enemySnap, context.CricketR));
        }

        private static string BuildRecord(bool selfWin, string selfName, short selfColor, short selfPart,
            CricketStateSnapshot selfSnap, CricketCombatData selfFinal,
            string enemyName, short enemyColor, short enemyPart,
            CricketStateSnapshot enemySnap, CricketCombatData enemyFinal)
        {
            var sb = new StringBuilder(1024);
            sb.Append("{\"Kind\":\"SimBattle\"");
            AppendJsonField(sb, "Time", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            AppendJsonField(sb, "BatchId", _batchId);
            sb.Append(",\"BattleIndex\":").Append(Done);
            sb.Append(",\"BattleCount\":").Append(Total);
            AppendJsonField(sb, "ResultText", selfWin ? "SelfWin" : "EnemyWin");
            AppendSide(sb, "Self", selfName, selfColor, selfPart, _selfSel.UseInventory, selfSnap);
            AppendSide(sb, "Enemy", enemyName, enemyColor, enemyPart, _enemySel.UseInventory, enemySnap);
            sb.Append(",\"Final\":{");
            AppendFinal(sb, "Self", selfFinal);
            AppendFinal(sb, "Enemy", enemyFinal);
            sb.Append("}}");
            return sb.ToString();
        }

        private static void AppendSide(StringBuilder sb, string key, string name, short colorId, short partId,
            bool useInventory, CricketStateSnapshot snapshot)
        {
            sb.Append(",\"").Append(key).Append("\":{\"Name\":");
            CricketMatchRecorder.AppendJsonString(sb, name);
            sb.Append(",\"ColorId\":").Append(colorId);
            sb.Append(",\"PartId\":").Append(partId);
            AppendJsonField(sb, "Source", useInventory ? "Inventory" : "Template");
            sb.Append(",\"Snapshot\":");
            CricketMatchRecorder.AppendSnapshot(sb, snapshot);
            sb.Append('}');
        }

        private static void AppendFinal(StringBuilder sb, string key, CricketCombatData data)
        {
            if (sb[sb.Length - 1] != '{')
                sb.Append(',');
            sb.Append('"').Append(key).Append("\":{\"Hp\":").Append(data.Hp);
            sb.Append(",\"Sp\":").Append(data.Sp);
            sb.Append(",\"Durability\":").Append(data.Durability);
            sb.Append(",\"IsFail\":").Append(data.IsFail ? "true" : "false");
            sb.Append('}');
        }

        private static void AppendJsonField(StringBuilder sb, string key, string value)
        {
            sb.Append(",\"").Append(key).Append("\":");
            CricketMatchRecorder.AppendJsonString(sb, value);
        }
    }

    /// <summary>
    /// 「观看对战动画」演示会话：用游戏原版斗蛐蛐战斗界面（三局两胜）演出窗口选定的对阵。
    /// 双方蛐蛐各伪造 3 只 ItemDisplayData（fakeId 从 1e9 自增，后端不存在：
    /// AddCricketInjury/SetCricketRecord/GetCricketData 对不存在 id 全部静默 no-op，绝不使用真实物品 id）。
    /// 两个必踩的坑：
    /// 1) 存档预设会在数据就绪后覆盖 Board.SelfCrickets——必须等 AllowSelectCricket==true 后再注入；
    /// 2) 原版 RequestData 里的 GetCricketCombatTaiwuDisplayData 后端调用必须完全跳过：传伪造 id 会让
    ///    后端把 null CricketData Add 进字典、序列化响应时 NRE；传空列表更糟——空 List 经 RawDataPool
    ///    序列化往返在后端变 null，方法内 foreach 直接 NRE。两条路都崩 GameData.exe，故演示期间由
    ///    SimViewTaiwuDisplayDataPatch 跳过该调用，本地用背包缓存构造太吾显示数据喂入（FeedTaiwuDisplayData）。
    /// Active 期间：UiMatch 录制补丁照常工作（演示与真实对战同引擎同随机源，每局产出标准 UiMatch 记录上报）、
    /// DoSettlement 补丁跳过原版结算（伪造 id 会让后端 SettlementCricketWager NRE/转移赌注）。
    /// </summary>
    internal static class SimViewSession
    {
        /// <summary>演示会话标记：所有补丁守卫都查它，真实游玩完全不受影响。</summary>
        public static bool Active;

        /// <summary>演示结束后的结果文本（写回窗口结果显示区），null=无。</summary>
        public static string ResultText;

        /// <summary>会话状态/错误提示（窗口显示）。</summary>
        public static string StatusText = "";

        private const int FirstFakeId = 1000000000;
        private static int _nextFakeId = FirstFakeId;

        private static bool _requestingNpc;
        private static bool _injected;
        private static bool _cricketDataReady;
        private static DateTime _npcRequestUtc;
        private static ItemDisplayData[] _selfFakes;
        private static ItemDisplayData[] _enemyFakes;
        // 背包来源蛐蛐的真实 CricketData（伤势/灵性），Inject 时按伪造 id 合并进 Board.AllCricketData
        private static CricketData _selfCricketData;
        private static CricketData _enemyCricketData;

        /// <summary>校验选择并启动演示会话（先异步找演示对手 NPC，找到才打开战斗界面）。</summary>
        public static bool Start(SimCricketSelector self, SimCricketSelector enemy)
        {
            StatusText = "";
            ResultText = null;
            if (Active)
            {
                StatusText = "演示进行中";
                return false;
            }
            if (!SimBattleRunner.TryBuildCombatData(self, out CricketCombatData selfData, out _,
                    out short selfColor, out short selfPart, out string err1))
            {
                StatusText = "我方：" + err1;
                return false;
            }
            if (!SimBattleRunner.TryBuildCombatData(enemy, out CricketCombatData enemyData, out _,
                    out short enemyColor, out short enemyPart, out string err2))
            {
                StatusText = "对方：" + err2;
                return false;
            }
            try
            {
                if (UIManager.Instance.IsElementActive(UIElement.CricketCombat))
                {
                    StatusText = "战斗界面已打开，无法演示";
                    return false;
                }
                int taiwuCharId = SingletonObject.getInstance<BasicGameData>().TaiwuCharId;
                MapBlockData block = taiwuCharId >= 0
                    ? SingletonObject.getInstance<WorldMapModel>().CurrentBlockData
                    : null;
                if (block == null)
                {
                    StatusText = "请先载入存档";
                    return false;
                }
                // 演示期间 GetCricketCombatTaiwuDisplayData 被补丁跳过，太吾显示数据全靠本地背包缓存构造
                if (!SimBattleRunner.InventoryReady)
                {
                    StatusText = SimBattleRunner.InventoryLoading ? "背包蛐蛐加载中，请稍候再试" : "请先在模拟页刷新背包蛐蛐";
                    return false;
                }
                // 同一对阵各复制 3 只，打三局两胜
                _selfFakes = new[]
                {
                    MakeFakeCricket(selfColor, selfPart, selfData),
                    MakeFakeCricket(selfColor, selfPart, selfData),
                    MakeFakeCricket(selfColor, selfPart, selfData),
                };
                _enemyFakes = new[]
                {
                    MakeFakeCricket(enemyColor, enemyPart, enemyData),
                    MakeFakeCricket(enemyColor, enemyPart, enemyData),
                    MakeFakeCricket(enemyColor, enemyPart, enemyData),
                };
                // 背包来源的蛐蛐带上真实 CricketData（伤势/灵性），Inject 时按伪造 id 合并进 Board
                _selfCricketData = null;
                _enemyCricketData = null;
                if (self.UseInventory)
                    SimBattleRunner.TryGetCachedCricketData(self.InventoryItemId, out _selfCricketData);
                if (enemy.UseInventory)
                    SimBattleRunner.TryGetCachedCricketData(enemy.InventoryItemId, out _enemyCricketData);
                Active = true;
                _injected = false;
                _cricketDataReady = false;
                _requestingNpc = true;
                _npcRequestUtc = DateTime.UtcNow;
                StatusText = "正在寻找演示对手…";
                MapDomainMethod.AsyncCall.RequestMapBlockCharacterList(null, block, OnMapCharacters);
                DebugLog.Log("[ququ-data] SimView session started, requesting map characters.");
                return true;
            }
            catch (Exception ex)
            {
                Reset();
                StatusText = "演示打开失败";
                DebugLog.Log($"[ququ-data] SimView start FAILED: {ex}");
                return false;
            }
        }

        /// <summary>伪造一只蛐蛐：Key 用后端不存在的 fakeId，种类/耐久从选择来源复制。</summary>
        private static ItemDisplayData MakeFakeCricket(short colorId, short partId, CricketCombatData data)
        {
            return new ItemDisplayData
            {
                Key = new ItemKey(11, 0, CalcCricketItemTemplateId(colorId, partId), _nextFakeId++),
                SpecialArg = (colorId << 16) | (partId & 0xFFFF),
                Durability = (short)data.Durability,
                MaxDurability = (short)data.MaxDurability,
                CricketData = new CricketData { NameId = -1 },
            };
        }

        /// <summary>促织物品模板 id = 品级 0~8（照抄 Cricket.CalcGrade/Initialize 的规则）。</summary>
        private static short CalcCricketItemTemplateId(short colorId, short partId)
        {
            int grade = 0;
            if (colorId >= 0)
            {
                grade = CricketParts.Instance[colorId]?.Level ?? 0;
                if (partId > 0)
                    grade = Math.Max(CricketParts.Instance[partId]?.Level ?? 0, grade);
            }
            return (short)grade;
        }

        /// <summary>地图角色列表回调：取第一个非太吾的存活 NPC 做演示对手（气泡台词/头像需要真实角色数据）。</summary>
        private static void OnMapCharacters(int offset, RawDataPool pool)
        {
            try
            {
                MapBlockCharacterList list = null;
                Serializer.Deserialize(pool, offset, ref list);
                int taiwuCharId = SingletonObject.getInstance<BasicGameData>().TaiwuCharId;
                int npcId = PickNpc(list?.NormalCharacters, taiwuCharId);
                if (npcId < 0)
                    npcId = PickNpc(list?.SpecialCharacters, taiwuCharId);
                if (npcId < 0)
                {
                    Reset();
                    StatusText = "附近没有可用 NPC 做演示对手";
                    DebugLog.Log("[ququ-data] SimView aborted: no npc on current map block.");
                    return;
                }
                OpenCombatUi(npcId);
            }
            catch (Exception ex)
            {
                Reset();
                StatusText = "寻找演示对手失败";
                DebugLog.Log($"[ququ-data] SimView pick npc FAILED: {ex}");
            }
        }

        private static int PickNpc(List<CharacterDisplayData> chars, int taiwuCharId)
        {
            if (chars != null)
            {
                foreach (CharacterDisplayData c in chars)
                {
                    if (c != null && c.CharacterId != taiwuCharId)
                        return c.CharacterId;
                }
            }
            return -1;
        }

        private static void OpenCombatUi(int enemyCharId)
        {
            _requestingNpc = false;
            var enemyWager = new CricketWagerData
            {
                Wager = Wager.Invalid,
                Crickets = new List<ItemDisplayData>(_enemyFakes),
                MinWagerValue = 0,
                PreRandomizedShowCricketIndex = byte.MaxValue, // 三只敌方蛐蛐全部可见
            };
            ArgumentBox args = EasyPool.Get<ArgumentBox>();
            args.Set("EnemyId", enemyCharId);
            args.Set("SelfWager", Wager.Invalid);
            args.Set("EnemyWagerData", enemyWager);
            UIElement.CricketCombat.SetOnInitArgs(args);
            UIManager.Instance.ShowUI(UIElement.CricketCombat);
            StatusText = "演示中…（三局两胜）";
            DebugLog.Log($"[ququ-data] SimView combat ui opened, enemyChar={enemyCharId}.");
        }

        /// <summary>窗口每帧轮询：数据就绪后一次性注入伪造蛐蛐并自动开始战斗；处理超时与意外关闭。</summary>
        public static void Tick()
        {
            if (!Active)
                return;
            try
            {
                if (_requestingNpc)
                {
                    if ((DateTime.UtcNow - _npcRequestUtc).TotalSeconds > 10)
                    {
                        Reset();
                        StatusText = "寻找演示对手超时（后端无响应）";
                    }
                    return;
                }
                if (!UIManager.Instance.IsElementActive(UIElement.CricketCombat))
                {
                    // 界面被意外关闭（用户强退等）：直接结束会话
                    Reset();
                    StatusText = "演示已中断";
                    return;
                }
                if (_injected)
                    return;
                CricketCombatBlackBoard board = CricketCombatKit.Board;
                if (board == null || !board.AllowSelectCricket)
                    return; // 存档预设还没回写完（它会覆盖 SelfCrickets，必须等它）
                if (!_cricketDataReady)
                    return; // 太吾显示数据还没喂入（FeedTaiwuDisplayData 置位）
                Inject(board);
            }
            catch (Exception ex)
            {
                Reset();
                StatusText = "演示中断";
                DebugLog.Log($"[ququ-data] SimView tick FAILED: {ex}");
            }
        }

        /// <summary>FeedTaiwuDisplayData 调用：标记太吾显示数据已就绪。</summary>
        public static void MarkCricketDataReady()
        {
            _cricketDataReady = true;
        }

        /// <summary>
        /// GetCricketCombatTaiwuDisplayData 补丁调用（在原 RequestData 流程内、Board._handler 已赋值）：
        /// 不发后端，用背包缓存 + 伪造蛐蛐本地构造太吾显示数据喂给 Board，再走原版的数据就绪流程
        /// （照 HandlerGetCricketData 的顺序：赋 _taiwuDisplayData → 刷新预设状态 → 发 CricketDataReady 事件）。
        /// </summary>
        public static void FeedTaiwuDisplayData()
        {
            CricketCombatBlackBoard board = CricketCombatKit.Board;
            if (board == null)
                throw new InvalidOperationException("战斗 Board 未就绪");
            var displayData = new CricketCombatTaiwuDisplayData();
            if (SimBattleRunner.TryGetCachedInventory(out Dictionary<int, ItemDisplayData> allowCrickets,
                    out Dictionary<int, CricketData> cricketDataMap))
            {
                foreach (KeyValuePair<int, ItemDisplayData> kv in allowCrickets)
                    displayData.TaiwuAllowCrickets[kv.Key] = kv.Value;
                if (cricketDataMap != null)
                {
                    foreach (KeyValuePair<int, CricketData> kv in cricketDataMap)
                        displayData.AllCricketData[kv.Key] = kv.Value;
                }
            }
            // 演示双方伪造蛐蛐按 fakeId 并入（背包来源带真实伤势/灵性）；
            // 模板来源不并入——CricketCombatDisplayData ctor 用 TryGetValue 容错缺 key，
            // 但绝不能塞 null value（ctor 里 value.SpiritAddProperties 会 NRE）
            MergeCricketData(displayData.AllCricketData, _selfFakes, _selfCricketData);
            MergeCricketData(displayData.AllCricketData, _enemyFakes, _enemyCricketData);
            var boardTrav = Traverse.Create(board);
            boardTrav.Field("_taiwuDisplayData").SetValue(displayData);
            boardTrav.Method("RefreshTaiwuAllowCricketPresetState").GetValue();
            boardTrav.Field("_handler").GetValue<ICricketCombatHandler>()
                ?.OnEvent(ECricketCombatGlobalEventType.CricketDataReady);
            MarkCricketDataReady();
        }

        /// <summary>数据就绪后：注入我方 3 只伪造蛐蛐，自动开始战斗（伪造蛐蛐的 CricketData 已在喂入时并入 Board）。</summary>
        private static void Inject(CricketCombatBlackBoard board)
        {
            board.SelfCrickets.Clear();
            foreach (ItemDisplayData fake in _selfFakes)
                board.SelfCrickets.Add(fake);
            ViewCricketCombat view = UnityEngine.Object.FindObjectOfType<ViewCricketCombat>();
            if (view == null)
                throw new InvalidOperationException("找不到战斗界面实例");
            ((ICricketCombatHandler)view).OnEvent(ECricketCombatGlobalEventType.SelfCricketChanged, null);
            Traverse.Create(view).Method("OnClickStartCombat").GetValue();
            _injected = true;
            DebugLog.Log("[ququ-data] SimView crickets injected, combat started.");
        }

        private static void MergeCricketData(Dictionary<int, CricketData> allData,
            ItemDisplayData[] fakes, CricketData data)
        {
            if (data == null || fakes == null)
                return;
            foreach (ItemDisplayData fake in fakes)
                allData[fake.Key.Id] = data;
        }

        /// <summary>DoSettlement 补丁调用：读三局两胜结果写回窗口，关战斗界面，结束会话。</summary>
        public static void OnSettlement(bool win)
        {
            try
            {
                CricketCombatBlackBoard board = CricketCombatKit.Board;
                int wins = board?.MatchWinCount ?? 0;
                int loses = board?.MatchLoseCount ?? 0;
                ResultText = $"动画演示结果：我方 {wins}:{loses}" + (win ? "（胜）" : "（负）");
                UIManager.Instance.HideUI(UIElement.CricketCombat);
                DebugLog.Log($"[ququ-data] SimView session finished: {ResultText}");
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] SimView settlement FAILED: {ex}");
            }
            finally
            {
                Reset();
            }
        }

        private static void Reset()
        {
            Active = false;
            _requestingNpc = false;
            _injected = false;
            _cricketDataReady = false;
            _selfFakes = null;
            _enemyFakes = null;
            _selfCricketData = null;
            _enemyCricketData = null;
        }
    }

    /// <summary>演示会话的三局两胜结算：跳过原版结算（伪造 id 会让后端 NRE/转移赌注），自行收尾。</summary>
    [HarmonyPatch(typeof(ViewCricketCombat), nameof(ViewCricketCombat.DoSettlement))]
    internal static class SimViewDoSettlementPatch
    {
        private static bool Prefix(bool win)
        {
            if (!SimViewSession.Active)
                return true;
            try
            {
                SimViewSession.OnSettlement(win);
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] SimView DoSettlement prefix FAILED: {ex}");
            }
            return false;
        }
    }

    /// <summary>
    /// 演示会话：完全跳过 GetCricketCombatTaiwuDisplayData 的后端调用，改由前端本地造数据喂入。
    /// 伪造敌方 id 会让后端把 null CricketData 塞进字典、序列化响应时 NRE；空列表经 RawDataPool
    /// 往返在后端变 null、方法内 foreach 又 NRE——两条路都崩 GameData.exe，只能不发后端。
    /// </summary>
    [HarmonyPatch(typeof(TaiwuDomainMethod.AsyncCall), nameof(TaiwuDomainMethod.AsyncCall.GetCricketCombatTaiwuDisplayData))]
    internal static class SimViewTaiwuDisplayDataPatch
    {
        private static bool Prefix()
        {
            if (!SimViewSession.Active)
                return true;
            try
            {
                SimViewSession.FeedTaiwuDisplayData();
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] SimView feed taiwu display data FAILED: {ex}");
            }
            return false;
        }
    }

    /// <summary>
    /// 模拟对战窗口（IMGUI）：F11 开关。两个出战选择区（背包/品种模板）+ 次数输入 + 开始/取消 + 进度统计。
    /// 宿主 GameObject 由主菜单初始化补丁一次性创建并 DontDestroyOnLoad。
    /// </summary>
    internal sealed class SimBattleWindow : MonoBehaviour
    {
        private const int BatchPerFrame = 50; // 每帧最多跑的场数
        private const int MaxCount = 10000;

        private static SimBattleWindow _instance;
        private static bool _visible;

        private readonly SimCricketSelector _selfSel = new SimCricketSelector { UseInventory = true };
        private readonly SimCricketSelector _enemySel = new SimCricketSelector();
        private Rect _windowRect = new Rect(80f, 60f, 780f, 560f);
        private Vector2 _selfListScroll, _selfSubScroll, _enemyListScroll, _enemySubScroll;
        private string _countText = "10";
        private bool _initialized;
        private GameObject _blockerGo;      // 窗口区域下方的透明 uGUI 阻挡面板（防点击穿透）
        private RectTransform _blockerRect;

        /// <summary>创建窗口宿主（一次性 guard 由调用方保证，重复调用安全）。</summary>
        public static void EnsureCreated()
        {
            if (_instance != null)
                return;
            var go = new GameObject("QuquSimBattle");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<SimBattleWindow>();
            _instance.CreateBlocker();
        }

        /// <summary>GUI 缩放系数：以 720p 为基准 1 倍，按屏幕高度放大，上限 2 倍（低分辨率不缩小）。</summary>
        private static float ComputeGuiScale()
        {
            float scale = Screen.height / 720f;
            return Mathf.Clamp(scale, 1f, 2f);
        }

        /// <summary>
        /// 创建一个盖在游戏所有 UI 之上（sortOrder 最高）的全透明 Image，只垫在窗口矩形区域下方：
        /// 点窗口时射线先命中它，游戏按钮收不到点击；窗口外与关闭窗口后游戏 UI 一切照常
        /// （「观看对战动画」的原版界面操作不受影响，故不能做全屏模态阻挡）。
        /// </summary>
        private void CreateBlocker()
        {
            try
            {
                _blockerGo = new GameObject("QuquSimBattleClickBlocker", typeof(Canvas),
                    typeof(GraphicRaycaster), typeof(Image));
                DontDestroyOnLoad(_blockerGo);
                Canvas canvas = _blockerGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 32767;
                Image image = _blockerGo.GetComponent<Image>();
                image.color = new Color(0f, 0f, 0f, 0f); // 不可见但 raycastTarget 仍接收射线
                image.raycastTarget = true;
                _blockerRect = _blockerGo.GetComponent<RectTransform>();
                _blockerRect.anchorMin = new Vector2(0f, 1f); // 左上锚点，与 IMGUI 坐标同向
                _blockerRect.anchorMax = new Vector2(0f, 1f);
                _blockerRect.pivot = new Vector2(0f, 1f);
                _blockerGo.SetActive(false);
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] SimBattle click blocker create FAILED: {ex}");
            }
        }

        /// <summary>每帧把阻挡面板同步到窗口当前屏幕像素矩形（窗口可拖动、分辨率可变）。</summary>
        private void SyncBlocker()
        {
            if (_blockerGo == null)
                return;
            if (_blockerGo.activeSelf != _visible)
                _blockerGo.SetActive(_visible);
            if (!_visible)
                return;
            float scale = ComputeGuiScale();
            _blockerRect.sizeDelta = new Vector2(_windowRect.width * scale, _windowRect.height * scale);
            // IMGUI 原点在左上、y 向下；uGUI anchoredPosition 的 y 需翻转
            _blockerRect.anchoredPosition = new Vector2(_windowRect.x * scale, -_windowRect.y * scale);
        }

        private void Update()
        {
            try
            {
                if (Input.GetKeyDown(KeyCode.F11))
                    _visible = !_visible;
                SyncBlocker();
                if (SimBattleRunner.Running)
                    SimBattleRunner.RunBatch(BatchPerFrame);
                SimBattleRunner.CheckInventoryTimeout();
                SimViewSession.Tick();
            }
            catch (Exception)
            {
            }
        }

        private void OnGUI()
        {
            if (!_visible)
                return;
            Matrix4x4 oldMatrix = GUI.matrix;
            try
            {
                LazyInit();
                float scale = ComputeGuiScale();
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
                _windowRect = GUI.Window(20461, _windowRect, DrawWindow, "促织模拟对战 [ququ-data] F11 关闭");
                // 放大后窗口可能拖出屏幕，按缩放后的可视范围 clamp 位置
                _windowRect.x = Mathf.Clamp(_windowRect.x, 0f, Mathf.Max(0f, Screen.width / scale - _windowRect.width));
                _windowRect.y = Mathf.Clamp(_windowRect.y, 0f, Mathf.Max(0f, Screen.height / scale - _windowRect.height));
            }
            catch (Exception)
            {
            }
            finally
            {
                GUI.matrix = oldMatrix;
            }
        }

        private void LazyInit()
        {
            if (_initialized)
                return;
            _initialized = true;
            SimSpeciesList.EnsureBuilt();
            SimBattleRunner.RefreshInventory();
        }

        private void DrawWindow(int windowId)
        {
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical(GUILayout.Width(370f));
            DrawSelector("我方", _selfSel, ref _selfListScroll, ref _selfSubScroll);
            GUILayout.EndVertical();
            GUILayout.BeginVertical(GUILayout.Width(370f));
            DrawSelector("对方", _enemySel, ref _enemyListScroll, ref _enemySubScroll);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            GUILayout.Label("次数:", GUILayout.Width(36f));
            _countText = GUILayout.TextField(_countText, GUILayout.Width(70f));
            if (!SimBattleRunner.Running)
            {
                if (GUILayout.Button("开始模拟", GUILayout.Width(90f)))
                    TryStart();
            }
            else if (GUILayout.Button("取消", GUILayout.Width(90f)))
            {
                SimBattleRunner.Cancel();
            }
            if (GUILayout.Button("刷新背包", GUILayout.Width(90f)))
                SimBattleRunner.RefreshInventory();
            if (SimViewSession.Active)
            {
                GUILayout.Label(SimViewSession.StatusText);
            }
            else if (GUILayout.Button("观看对战动画", GUILayout.Width(100f)))
            {
                TryStartView();
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // 进度与结果区
            if (SimBattleRunner.RunError.Length > 0)
                GUILayout.Label("<color=#FF6F6F>" + SimBattleRunner.RunError + "</color>");
            else if (SimBattleRunner.Total > 0)
            {
                string state = SimBattleRunner.Running ? "进行中" : "已完成";
                float rate = SimBattleRunner.Done > 0 ? 100f * SimBattleRunner.SelfWins / SimBattleRunner.Done : 0f;
                GUILayout.Label($"{state} {SimBattleRunner.Done}/{SimBattleRunner.Total}　" +
                    $"我方胜 {SimBattleRunner.SelfWins}（{rate:F1}%）　最近一场：{SimBattleRunner.LastResult}");
            }
            // 演示会话状态与结果
            if (!SimViewSession.Active && SimViewSession.StatusText.Length > 0)
                GUILayout.Label("<color=#FF6F6F>" + SimViewSession.StatusText + "</color>");
            if (SimViewSession.ResultText != null)
                GUILayout.Label(SimViewSession.ResultText);
            GUI.DragWindow();
        }

        /// <summary>观看对战动画：校验双方选择有效后启动演示会话（原版界面三局两胜演出）。</summary>
        private void TryStartView()
        {
            try
            {
                SimViewSession.Start(_selfSel, _enemySel);
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] SimView start FAILED: {ex}");
            }
        }

        private void TryStart()
        {
            try
            {
                if (!int.TryParse(_countText, out int count))
                    count = 10;
                count = Math.Max(1, Math.Min(MaxCount, count));
                _countText = count.ToString();
                SimBattleRunner.Start(count, _selfSel, _enemySel);
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] SimBattle start FAILED: {ex}");
            }
        }

        /// <summary>一个出战选择区：来源切换 + 滚动列表 + 选中项关键属性。</summary>
        private void DrawSelector(string title, SimCricketSelector sel, ref Vector2 listScroll, ref Vector2 subScroll)
        {
            GUILayout.Label($"<b>{title}</b>");
            int source = GUILayout.Toolbar(sel.UseInventory ? 0 : 1, new[] { "背包蛐蛐", "品种模板" });
            sel.UseInventory = source == 0;
            if (sel.UseInventory)
                DrawInventoryList(sel, ref listScroll);
            else
                DrawTemplateLists(sel, ref listScroll, ref subScroll);
            GUILayout.Label(Describe(sel));
        }

        private void DrawInventoryList(SimCricketSelector sel, ref Vector2 scroll)
        {
            GUILayout.Label("背包：" + SimBattleRunner.InventoryStatus);
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(330f));
            IReadOnlyList<KeyValuePair<int, ItemDisplayData>> list = SimBattleRunner.InventoryList;
            for (int i = 0; i < list.Count; i++)
            {
                ItemDisplayData item = list[i].Value;
                string label;
                try
                {
                    label = $"{item.CalcCricketName()}　耐久 {item.Durability}/{item.MaxDurability}";
                }
                catch (Exception)
                {
                    label = $"#{list[i].Key}";
                }
                bool selected = sel.InventoryItemId == list[i].Key;
                if (GUILayout.Toggle(selected, label, "Button") && !selected)
                    sel.InventoryItemId = list[i].Key;
            }
            GUILayout.EndScrollView();
        }

        private void DrawTemplateLists(SimCricketSelector sel, ref Vector2 colorScroll, ref Vector2 partScroll)
        {
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical(GUILayout.Width(160f));
            GUILayout.Label("体色/王");
            colorScroll = GUILayout.BeginScrollView(colorScroll, GUILayout.Height(300f));
            DrawOptionList(SimSpeciesList.Colors, sel.ColorId, delegate(short id) { sel.ColorId = id; FixupPart(sel); });
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
            GUILayout.BeginVertical(GUILayout.Width(190f));
            GUILayout.Label("部位");
            List<SimSpeciesList.Option> parts = SimSpeciesList.PartsFor(sel.ColorId);
            partScroll = GUILayout.BeginScrollView(partScroll, GUILayout.Height(300f));
            DrawOptionList(parts, sel.PartId, delegate(short id) { sel.PartId = id; });
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }

        private static void DrawOptionList(List<SimSpeciesList.Option> options, short currentId, Action<short> onSelect)
        {
            for (int i = 0; i < options.Count; i++)
            {
                bool selected = options[i].Id == currentId;
                if (GUILayout.Toggle(selected, options[i].Label, "Button") && !selected)
                    onSelect(options[i].Id);
            }
        }

        /// <summary>切换体色后，若当前部位不在新列表里则重置为列表第一项。</summary>
        private static void FixupPart(SimCricketSelector sel)
        {
            List<SimSpeciesList.Option> parts = SimSpeciesList.PartsFor(sel.ColorId);
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i].Id == sel.PartId)
                    return;
            }
            sel.PartId = parts.Count > 0 ? parts[0].Id : (short)0;
        }

        /// <summary>选中项的关键属性（名字/耐久/三维/技能），构造失败时显示原因。</summary>
        private static string Describe(SimCricketSelector sel)
        {
            try
            {
                if (!SimBattleRunner.TryBuildCombatData(sel, out CricketCombatData data,
                        out string name, out _, out _, out string error))
                    return "<color=#FF6F6F>未选择：" + (error ?? "无效") + "</color>";
                CricketCore core = data.Core;
                return $"{name}　品级{data.Grade}　耐{core.Hp} 斗{core.Sp} 耐久{data.Durability}/{data.MaxDurability}\n" +
                    $"气势{core.Vigor} 角力{core.Strength} 牙钳{core.Bite}　技能 {data.Skill}";
            }
            catch (Exception)
            {
                return "";
            }
        }
    }

    /// <summary>主菜单界面初始化后：一次性创建模拟对战窗口宿主（主菜单是游戏启动后必然存在的界面）。</summary>
    [HarmonyPatch(typeof(ViewMainMenu), nameof(ViewMainMenu.OnInit))]
    internal static class MainMenuSimWindowPatch
    {
        private static bool _created;

        private static void Postfix()
        {
            if (_created)
                return;
            _created = true;
            try
            {
                SimBattleWindow.EnsureCreated();
                DebugLog.Log("[ququ-data] SimBattle window host created.");
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] SimBattle window host create FAILED: {ex}");
            }
        }
    }
}
