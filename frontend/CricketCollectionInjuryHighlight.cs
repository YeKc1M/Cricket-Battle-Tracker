using System;
using System.Reflection;
using Game.Views.Building;
using GameData.Domains.Item.Display;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace QuquData.Frontend
{
    /// <summary>
    /// 蛰室（ViewCricketCollection）右侧选择蛐蛐列表的受伤高亮：受伤蛐蛐的名称文字染红。
    /// 受伤 = 耐久未满（Durability &lt; MaxDurability）或属性带伤（CricketData.Injuries 任一项 &gt; 0，正数=受伤）。
    /// 格子数据 ITradeableContent 接口上直接带 Durability/MaxDurability/CricketData，无需异步请求。
    /// 列表滚动复用每次必走 SetData，染色/恢复原色两个分支都写即无复用残留。
    /// 显示受游戏内 Mod 设置「蛰室受伤高亮」开关控制（Enabled，默认开），切换后 ReapplyAll 立即重算当前界面。
    /// </summary>
    internal static class CricketCollectionInjuryHighlight
    {
        /// <summary>游戏内 Mod 设置「蛰室受伤高亮」开关（默认开）：关闭时全部恢复原色。</summary>
        public static bool Enabled = true;

        private const int CricketItemType = 11; // 游戏代码里蛐蛐的物品类型
        private static readonly Color InjuredColor = new Color(1f, 0.35f, 0.3f); // 受伤名称红

        // CricketCollectionFirstCell.label 是 [SerializeField] private，反射取一次缓存
        private static readonly FieldInfo LabelField = typeof(CricketCollectionFirstCell).GetField(
            "label", BindingFlags.NonPublic | BindingFlags.Instance);

        /// <summary>开关切换后调用：对当前界面上所有已缓存格子按最新开关与数据重算染色，无需等列表刷新。</summary>
        public static void ReapplyAll()
        {
            try
            {
                foreach (CricketCollectionFirstCell cell in UnityEngine.Object.FindObjectsOfType<CricketCollectionFirstCell>())
                {
                    if (cell == null)
                        continue;
                    InjuryTintCache cache = cell.GetComponent<InjuryTintCache>();
                    if (cache == null || !cache.HasOriginal)
                        continue;
                    TextMeshProUGUI label = GetLabel(cell);
                    if (label != null)
                        ApplyTint(label, cache, cache.LastItem);
                }
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] InjuryHighlight ReapplyAll FAILED: {ex}");
            }
        }

        internal static TextMeshProUGUI GetLabel(CricketCollectionFirstCell cell)
        {
            if (LabelField != null && LabelField.GetValue(cell) is TextMeshProUGUI label)
                return label;
            return cell.GetComponentInChildren<TextMeshProUGUI>(); // 反射兜底（字段改名等情况）
        }

        /// <summary>染色主逻辑：开关开且受伤 → 红；否则恢复原色（两个分支都写，防滚动复用残留）。</summary>
        internal static void ApplyTint(TextMeshProUGUI label, InjuryTintCache cache, ITradeableContent item)
        {
            if (Enabled && IsInjured(item))
                label.color = InjuredColor;
            else
                label.color = cache.OriginalColor;
        }

        private static bool IsInjured(ITradeableContent item)
        {
            if (item == null || item.Key.ItemType != CricketItemType)
                return false; // 罐子 tab 复用同一格子类，只判蛐蛐
            if (item.Durability < item.MaxDurability)
                return true; // 耐久未满
            short[] injuries = item.CricketData?.Injuries; // 长度为 0 时会反序列化成 null
            if (injuries != null)
            {
                foreach (short injury in injuries)
                {
                    if (injury > 0)
                        return true; // 属性带伤（正数=受伤）
                }
            }
            return false;
        }
    }

    /// <summary>挂在蛰室选择列表格子上的缓存：记录名称文字原色与最近一次的数据，供染色恢复与开关切换重算用。</summary>
    internal sealed class InjuryTintCache : MonoBehaviour
    {
        public bool HasOriginal;
        public Color OriginalColor;
        public ITradeableContent LastItem;
    }

    /// <summary>蛰室选择列表格子渲染后：给受伤蛐蛐的名称染色。滚动复用每次必走 SetData，天然跟随所有刷新时机。</summary>
    [HarmonyPatch(typeof(CricketCollectionFirstCell), "SetData")]
    internal static class CricketCollectionCellPatch
    {
        private static void Postfix(CricketCollectionFirstCell __instance, CricketCollectionFirstCellData data)
        {
            try
            {
                TextMeshProUGUI label = CricketCollectionInjuryHighlight.GetLabel(__instance);
                if (label == null)
                    return;
                InjuryTintCache cache = __instance.GetComponent<InjuryTintCache>();
                if (cache == null)
                    cache = __instance.gameObject.AddComponent<InjuryTintCache>();
                if (!cache.HasOriginal)
                {
                    // 首次见到该格子时记录原色（postfix 在染色前执行，此时必为原色）
                    cache.OriginalColor = label.color;
                    cache.HasOriginal = true;
                }
                cache.LastItem = data?.ItemData;
                CricketCollectionInjuryHighlight.ApplyTint(label, cache, cache.LastItem);
            }
            catch (Exception)
            {
                // 染色失败静默，绝不影响游戏
            }
        }
    }
}
