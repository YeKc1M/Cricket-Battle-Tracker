using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using GameData.Combat.Cricket;
using GameData.Common;
using GameData.Domains;
using GameData.Domains.Item;
using GameData.Domains.Mod;
using GameData.Utilities;
using HarmonyLib;

namespace QuquData
{
    /// <summary>
    /// 蛐蛐灵性成长自选：拦截原版「灵性每满100随机成长一项属性」（Cricket.OfflineGrowthBySpirit，private），
    /// 改为把成长记入待选队列（存档 Mod 数据持久化），由前端弹窗让玩家自选后，
    /// 经官方 Mod 通道 ModDomain.CallModMethodWithParam 回到本类的 OnChoose 应用成长。
    /// 队列条目格式：itemId,colorId,partId,名字;...（名字里的 ; , 会被剔除）。
    /// </summary>
    internal static class SpiritGrowthChooser
    {
        /// <summary>存档 Mod 数据里待选队列的 key（isArchive=true，随存档保存）。</summary>
        private const string PendingDataKey = "CricketGrowthPending";

        /// <summary>前端回调用的 Mod 方法名（AddModMethod 注册）。</summary>
        private const string ChooseMethodName = "ChooseCricketGrowth";

        /// <summary>游戏内 Mod 设置「灵性成长自选」开关：关 = 完全走原版随机。</summary>
        public static bool Enabled;

        /// <summary>一次待选成长。</summary>
        private sealed class PendingEntry
        {
            public int ItemId;
            public int ColorId;
            public int PartId;
            public string Name;
        }

        private static readonly List<PendingEntry> _pending = new List<PendingEntry>();
        private static string _modIdStr;

        // 原版的成长通知是 private 方法，反射调用（失败静默，只少一条通知，不影响成长数值）
        private static readonly MethodInfo _notifyProperty =
            AccessTools.Method(typeof(Cricket), "AddGrowthNotification");
        private static readonly MethodInfo _notifyDurability =
            AccessTools.Method(typeof(Cricket), "AddGrowthNotificationDurability");

        /// <summary>Plugin.Initialize 调用：注册前端→后端的「选择成长属性」回调。</summary>
        public static void Register(string modIdStr)
        {
            try
            {
                _modIdStr = modIdStr;
                DomainManager.Mod.AddModMethod(modIdStr, ChooseMethodName,
                    (Action<DataContext, SerializableModData>)OnChoose);
                AdaptableLog.Info("[ququ-data] SpiritGrowthChooser registered.");
            }
            catch (Exception ex)
            {
                AdaptableLog.Warning($"[ququ-data] SpiritGrowthChooser.Register failed: {ex}", false);
            }
        }

        /// <summary>存档加载后读回待选队列（存档 Mod 数据持久化）。</summary>
        public static void LoadFromArchive()
        {
            try
            {
                _pending.Clear();
                if (!DomainManager.Mod.TryGet(_modIdStr, PendingDataKey, true, out string csv))
                {
                    // key 不存在时补一个空串，否则前端轮询 GetString 会在后端抛 KeyNotFound 类异常、回调永不返回
                    try { DomainManager.Mod.OfflineSetString(_modIdStr, PendingDataKey, true, ""); }
                    catch (Exception) { }
                }
                if (csv != null)
                {
                    foreach (string entry in csv.Split(';'))
                    {
                        string[] fields = entry.Split(',');
                        if (fields.Length < 3)
                            continue;
                        if (!int.TryParse(fields[0], out int itemId))
                            continue;
                        int.TryParse(fields[1], out int colorId);
                        int.TryParse(fields[2], out int partId);
                        _pending.Add(new PendingEntry
                        {
                            ItemId = itemId,
                            ColorId = colorId,
                            PartId = partId,
                            Name = fields.Length > 3 ? fields[3] : null,
                        });
                    }
                }
                if (_pending.Count > 0)
                    AdaptableLog.Info($"[ququ-data] SpiritGrowthChooser loaded {_pending.Count} pending growth(s) from archive.");
            }
            catch (Exception ex)
            {
                AdaptableLog.Warning($"[ququ-data] SpiritGrowthChooser.LoadFromArchive failed: {ex}", false);
            }
        }

        /// <summary>离线成长补丁内调用：把一次成长记入待选队列并持久化。返回 false 表示调用方应放行原版随机。</summary>
        public static bool TryDefer(Cricket cricket, DataContext context)
        {
            if (!Enabled)
                return false;
            try
            {
                // 防御性校验：只有太吾背包里的蛐蛐才走自选（目前原版触发路径本来就只有太吾的蛐蛐）
                if (cricket.Owner.OwnerType != ItemOwnerType.CharacterInventory
                    || cricket.Owner.OwnerId != DomainManager.Taiwu.GetTaiwuCharId())
                    return false;

                ItemKey key = cricket.GetItemKey();
                string name = null;
                try { name = key.CalcCricketName(); } catch (Exception) { }
                _pending.Add(new PendingEntry
                {
                    ItemId = key.Id,
                    ColorId = cricket.GetColorId(),
                    PartId = cricket.GetPartId(),
                    Name = Sanitize(name),
                });
                SaveQueue(context);
                return true;
            }
            catch (Exception ex)
            {
                AdaptableLog.Warning($"[ququ-data] SpiritGrowthChooser.TryDefer failed: {ex}", false);
                return false;
            }
        }

        /// <summary>前端选择回调（ModDomain.CallModMethodWithParam → AddModMethod 注册）：应用玩家选定的成长。</summary>
        private static void OnChoose(DataContext context, SerializableModData param)
        {
            try
            {
                if (!param.Get("ItemId", out int itemId) || !param.Get("PropertyIndex", out int propertyIndex))
                    return;
                if (propertyIndex < 0 || propertyIndex > 11)
                    return;

                // 无论蛐蛐是否还在，都先消费掉这条待选并回写队列
                _pending.RemoveAll(e => e.ItemId == itemId);
                SaveQueue(context);

                if (!DomainManager.Item.TryGetElement_Crickets(itemId, out Cricket cricket) || cricket == null)
                    return; // 蛐蛐已死亡/送出，丢弃该次成长

                if (propertyIndex <= 10)
                {
                    // 成长值与原版一致：GlobalConfig.CricketSpiritGrowthProperties = [10,10,1,1,1,5,1,5,5,1,5]
                    var type = (ECricketCombatPropertyType)propertyIndex;
                    CricketSpiritProperty prop = cricket.GetSpiritAddProperties();
                    if (prop.PropertyAddValues == null)
                        prop.PropertyAddValues = new Dictionary<ECricketCombatPropertyType, int>();
                    prop.PropertyAddValues[type] = prop.PropertyAddValues.GetOrDefault(type)
                        + GlobalConfig.Instance.CricketSpiritGrowthProperties[propertyIndex];
                    cricket.SetSpiritAddProperties(prop, context);
                    try { _notifyProperty?.Invoke(cricket, new object[] { type }); } catch (Exception) { }
                }
                else
                {
                    // 11 = 耐久（成长值与原版一致：GlobalConfig.CricketSpiritGrowthDurability = 1）
                    short add = GlobalConfig.Instance.CricketSpiritGrowthDurability;
                    cricket.SetMaxDurability((short)(cricket.GetMaxDurability() + add), context);
                    cricket.SetCurrDurability((short)(cricket.GetCurrDurability() + add), context);
                    try { _notifyDurability?.Invoke(cricket, new object[0]); } catch (Exception) { }
                }
                AdaptableLog.Info($"[ququ-data] SpiritGrowthChooser applied growth: itemId={itemId}, propertyIndex={propertyIndex}");
            }
            catch (Exception ex)
            {
                // 回调绝不能让异常抛回游戏
                AdaptableLog.Warning($"[ququ-data] SpiritGrowthChooser.OnChoose failed: {ex}", false);
            }
        }

        /// <summary>把待选队列序列化为 CSV 写入存档 Mod 数据（前端轮询读取）。</summary>
        private static void SaveQueue(DataContext context)
        {
            try
            {
                var sb = new StringBuilder(64);
                foreach (PendingEntry e in _pending)
                {
                    if (sb.Length > 0)
                        sb.Append(';');
                    sb.Append(e.ItemId).Append(',').Append(e.ColorId).Append(',').Append(e.PartId);
                    if (!string.IsNullOrEmpty(e.Name))
                        sb.Append(',').Append(e.Name);
                }
                DomainManager.Mod.SetString(context, _modIdStr, PendingDataKey, true, sb.ToString());
            }
            catch (Exception ex)
            {
                AdaptableLog.Warning($"[ququ-data] SpiritGrowthChooser.SaveQueue failed: {ex}", false);
            }
        }

        /// <summary>剔除会破坏 CSV 格式的分隔符。</summary>
        private static string Sanitize(string s)
        {
            return string.IsNullOrEmpty(s) ? null : s.Replace(';', ' ').Replace(',', ' ');
        }
    }

    /// <summary>拦截原版灵性随机成长（private 方法）：开关开且是太吾的蛐蛐时，改为记入待选队列。</summary>
    [HarmonyPatch(typeof(Cricket), "OfflineGrowthBySpirit")]
    internal static class CricketOfflineGrowthPatch
    {
        private static bool Prefix(Cricket __instance, DataContext context, ref bool __result)
        {
            try
            {
                if (SpiritGrowthChooser.TryDefer(__instance, context))
                {
                    __result = false; // 原版返回值表示耐久是否变化；推迟成长未动耐久
                    return false;
                }
            }
            catch (Exception ex)
            {
                AdaptableLog.Warning($"[ququ-data] CricketOfflineGrowthPatch failed: {ex}", false);
            }
            return true; // 放行原版随机
        }
    }
}
