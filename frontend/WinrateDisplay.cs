using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Reflection;
using Game.Components.ListStyleGeneralScroll.Item;
using Game.Views.Cricket;
using Game.Views.Cricket.Combat;
using GameData.Domains.Item.Display;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace QuquData.Frontend
{
    /// <summary>
    /// 按种类 id 对向 ququ-server 查询历史胜率（GET /api/winrate），带缓存。
    /// 查询异步进行，失败静默（服务器不可达时保持"查询中"，10 秒后重试）。
    /// 查询成功（含"无数据"）的结果缓存 60 秒，过期后重新查询，保证新打完的局能及时反映到界面。
    /// </summary>
    internal static class WinrateQuerier
    {
        /// <summary>单条缓存：Completed 后 HasData/Rate/Total 有效（60 秒过期）；失败后隔一段时间重试。</summary>
        private sealed class Entry
        {
            public bool Completed;
            public bool HasData;
            public float Rate;
            public int Total;
            public bool InFlight;
            public DateTime NextRetryUtc;
            public DateTime ExpireUtc;
        }

        private static readonly object _gate = new object();
        private static readonly Dictionary<(int sc, int sp, int ec, int ep), Entry> _entries =
            new Dictionary<(int sc, int sp, int ec, int ep), Entry>();

        private static readonly HttpClient Client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(3),
        };

        /// <summary>并发上限：同时进行的胜率 HTTP 请求最多 10 个，多出的排队等待。</summary>
        private static readonly System.Threading.SemaphoreSlim Throttle =
            new System.Threading.SemaphoreSlim(10);

        /// <summary>查询胜率。返回 0=查询中，1=有数据（rate 有效，0~1；total 为总场次），2=无历史数据。</summary>
        public static int Query(int selfColor, int selfPart, int enemyColor, int enemyPart,
            out float rate, out int total)
        {
            rate = 0f;
            total = 0;
            var key = (selfColor, selfPart, enemyColor, enemyPart);
            lock (_gate)
            {
                if (!_entries.TryGetValue(key, out Entry entry))
                {
                    entry = new Entry();
                    _entries[key] = entry;
                }
                if (entry.Completed)
                {
                    if (DateTime.UtcNow < entry.ExpireUtc)
                    {
                        if (entry.HasData)
                        {
                            rate = entry.Rate;
                            total = entry.Total;
                            return 1;
                        }
                        return 2;
                    }
                    // 缓存过期：重置后重新查询，避免"无数据"永久粘住
                    entry.Completed = false;
                }
                if (!entry.InFlight && DateTime.UtcNow >= entry.NextRetryUtc)
                {
                    entry.InFlight = true;
                    _ = FetchAsync(key, entry);
                }
                return 0;
            }
        }

        private static async System.Threading.Tasks.Task FetchAsync(
            (int sc, int sp, int ec, int ep) key, Entry entry)
        {
            bool ok = false, hasData = false;
            float rate = 0f;
            int total = 0;
            await Throttle.WaitAsync().ConfigureAwait(false);
            try
            {
                string url = $"{Uploader.ServerUrl}/api/winrate" +
                    $"?selfColor={key.sc}&selfPart={key.sp}&enemyColor={key.ec}&enemyPart={key.ep}";
                string body = await Client.GetStringAsync(url).ConfigureAwait(false);
                ok = TryParseWinRate(body, out hasData, out rate, out total);
                if (!ok)
                    DebugLog.Log($"[ququ-data] Winrate parse failed: {url} -> {body}");
            }
            catch (Exception ex)
            {
                // 服务器不可达等：不缓存，稍后重试
                DebugLog.Log($"[ququ-data] Winrate request failed ({key}): {ex.Message}");
            }
            finally
            {
                Throttle.Release();
            }
            lock (_gate)
            {
                entry.InFlight = false;
                if (ok)
                {
                    entry.Completed = true;
                    entry.HasData = hasData;
                    entry.Rate = rate;
                    entry.Total = total;
                    entry.ExpireUtc = DateTime.UtcNow.AddSeconds(60);
                }
                else
                {
                    entry.NextRetryUtc = DateTime.UtcNow.AddSeconds(10);
                }
            }
        }

        /// <summary>解析扁平 JSON 响应里的 "winRate":0.5 或 "winRate":null，以及 "total":N。</summary>
        private static bool TryParseWinRate(string json, out bool hasData, out float rate, out int total)
        {
            hasData = false;
            rate = 0f;
            total = 0;
            const string key = "\"winRate\":";
            int i = json?.IndexOf(key, StringComparison.Ordinal) ?? -1;
            if (i < 0)
                return false;
            i += key.Length;
            while (i < json.Length && json[i] == ' ')
                i++;
            if (i + 4 <= json.Length && json.Substring(i, 4) == "null")
                return true; // total=0，无历史数据
            int j = i;
            while (j < json.Length && (char.IsDigit(json[j]) || json[j] == '.' || json[j] == '-'
                || json[j] == '+' || json[j] == 'e' || json[j] == 'E'))
                j++;
            if (j == i)
                return false;
            if (!float.TryParse(json.Substring(i, j - i), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out rate))
                return false;
            hasData = true;
            TryParseIntField(json, "\"total\":", out total);
            return true;
        }

        /// <summary>解析扁平 JSON 里的整数字段（如 "total":8），失败保持 0。</summary>
        private static bool TryParseIntField(string json, string key, out int value)
        {
            value = 0;
            int i = json.IndexOf(key, StringComparison.Ordinal);
            if (i < 0)
                return false;
            i += key.Length;
            while (i < json.Length && json[i] == ' ')
                i++;
            int j = i;
            while (j < json.Length && (char.IsDigit(json[j]) || json[j] == '-'))
                j++;
            if (j == i)
                return false;
            return int.TryParse(json.Substring(i, j - i), out value);
        }
    }

    /// <summary>
    /// 当前促织选择面板的上下文：正在给第几个罐子选蛐蛐（0=先锋 1=大将 2=主帅，-1=面板未开）。
    /// 敌方第 N 只蛐蛐从 CricketCombatKit.Board.EnemyCrickets（按出战顺序）取。
    /// </summary>
    internal static class WinrateContext
    {
        public static int CurrentJarIndex = -1;

        public static bool TryGetEnemySpecies(out int colorId, out int partId)
        {
            colorId = 0;
            partId = 0;
            try
            {
                if (CurrentJarIndex < 0)
                    return false;
                IReadOnlyList<ItemDisplayData> enemies = CricketCombatKit.Board?.EnemyCrickets;
                if (enemies == null || CurrentJarIndex >= enemies.Count)
                    return false;
                ItemDisplayData enemy = enemies[CurrentJarIndex];
                if (enemy == null)
                    return false;
                colorId = enemy.CricketColorId;
                partId = enemy.CricketPartId;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 打开/切换促织选择面板时，对背包所有可选蛐蛐（Board.TaiwuAllowCrickets，与面板数据源一致）
        /// 并发预取对当前敌方蛐蛐的胜率，格子渲染时即可直接命中缓存。
        /// 相同种类 id 对由 WinrateQuerier 自动去重，重复调用无副作用。
        /// </summary>
        public static void PrefetchWinrates()
        {
            try
            {
                if (!TryGetEnemySpecies(out int ec, out int ep))
                {
                    DebugLog.Log($"[ququ-data] Prefetch skipped: no enemy for jar {CurrentJarIndex}.");
                    return;
                }
                IReadOnlyDictionary<int, ItemDisplayData> allow = CricketCombatKit.Board?.TaiwuAllowCrickets;
                if (allow == null)
                {
                    DebugLog.Log("[ququ-data] Prefetch skipped: TaiwuAllowCrickets is null.");
                    return;
                }
                int fired = 0;
                foreach (KeyValuePair<int, ItemDisplayData> pair in allow)
                {
                    ItemDisplayData data = pair.Value;
                    if (data == null || data.RealKey.ItemType != 11) // 11 = 蛐蛐
                        continue;
                    WinrateQuerier.Query(data.CricketColorId, data.CricketPartId, ec, ep,
                        out _, out _);
                    fired++;
                }
                DebugLog.Log($"[ququ-data] Prefetch jar={CurrentJarIndex} enemy=({ec},{ep}): {fired}/{allow.Count} crickets queried.");
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] Prefetch FAILED: {ex}");
            }
        }
    }

    /// <summary>
    /// 挂在促织选择窗口每个格子上的胜率显示组件：
    /// 在蛐蛐名字后追加对当前敌方蛐蛐的历史胜率（如 " 62%" / " 无数据"）。
    /// 格子被滚动复用时由 Bind 重新绑定，不会串数据。
    /// </summary>
    internal sealed class WinrateBadge : MonoBehaviour
    {
        private const int CricketItemType = 11; // 游戏代码里蛐蛐的物品类型

        // RowItemMain.textName 是私有字段，反射读一次缓存 FieldInfo
        private static readonly FieldInfo TextNameField = typeof(RowItemMain).GetField(
            "textName", BindingFlags.NonPublic | BindingFlags.Instance);

        private RowItemMain _row;
        private int _selfColor, _selfPart;
        private string _baseName;
        private string _appliedSuffix = "\0"; // 初始化为不可能的字符，保证首次必刷新
        private bool _valid;
        private static bool _bindLogged;

        public void Bind(RowItemMain row, ItemDisplayData data)
        {
            try
            {
                _valid = false;
                if (row == null || data == null || data.RealKey.ItemType != CricketItemType
                    || TextNameField == null)
                    return;
                string baseName = (TextNameField.GetValue(row) as TextMeshProUGUI)?.text;
                if (baseName == null)
                    return;
                _row = row;
                _selfColor = data.CricketColorId;
                _selfPart = data.CricketPartId;
                _baseName = baseName;
                _appliedSuffix = "\0"; // 强制下一帧重算并写入
                _valid = true;
                if (!_bindLogged)
                {
                    _bindLogged = true;
                    DebugLog.Log($"[ququ-data] WinrateBadge first bind ok: cricket=({_selfColor},{_selfPart}).");
                }
            }
            catch (Exception ex)
            {
                _valid = false;
                if (!_bindLogged)
                {
                    _bindLogged = true;
                    DebugLog.Log($"[ququ-data] WinrateBadge bind FAILED: {ex}");
                }
            }
        }

        private void Update()
        {
            if (!_valid || _row == null)
                return;
            string suffix = ComputeSuffix();
            if (suffix == _appliedSuffix)
                return;
            _appliedSuffix = suffix;
            try
            {
                _row.SetName(_baseName + suffix);
            }
            catch (Exception)
            {
                _valid = false;
            }
        }

        private string ComputeSuffix()
        {
            if (!WinrateContext.TryGetEnemySpecies(out int ec, out int ep))
                return "";
            int state = WinrateQuerier.Query(_selfColor, _selfPart, ec, ep, out float rate, out int total);
            if (state == 0)
                return ""; // 查询中不加后缀
            if (state == 2)
                return " <color=#AAAAAA>无数据</color>";
            int pct = (int)(rate * 100f + 0.5f);
            string color = rate >= 0.5f ? "#6FD86F" : "#FF6F6F";
            return $" <color={color}>{pct}%({total})</color>";
        }
    }

    /// <summary>点促织罐（打开/切换促织选择面板）：记录正在选第几个罐子，并并发预取所有可选蛐蛐的胜率。</summary>
    [HarmonyPatch(typeof(ViewCricketCombat), "OnClickJar")]
    internal static class OnClickJarPatch
    {
        private static void Postfix(int jarIndex)
        {
            try
            {
                WinrateContext.CurrentJarIndex = jarIndex;
                WinrateContext.PrefetchWinrates();
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] OnClickJar postfix FAILED: {ex}");
            }
        }
    }

    /// <summary>关闭促织选择面板：清除罐子上下文，胜率不再显示。</summary>
    [HarmonyPatch(typeof(ViewCricketCombat), "HideSelectItemPanel")]
    internal static class HideSelectItemPanelPatch
    {
        private static void Postfix()
        {
            try
            {
                WinrateContext.CurrentJarIndex = -1;
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>卡片模式（简略）格子渲染后：绑定胜率显示。</summary>
    [HarmonyPatch(typeof(CricketCombatSelectableCardItem), nameof(CricketCombatSelectableCardItem.Set))]
    internal static class SelectableCardItemSetPatch
    {
        private static void Postfix(CricketCombatSelectableCardItem __instance, RowItemMain rowItemMain)
        {
            try
            {
                if (!(rowItemMain?.Data is ItemDisplayData data))
                    return;
                WinrateBadge badge = __instance.GetComponent<WinrateBadge>();
                if (badge == null)
                    badge = __instance.gameObject.AddComponent<WinrateBadge>();
                badge.Bind(rowItemMain, data);
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>列表模式（详细）格子渲染后：绑定胜率显示。</summary>
    [HarmonyPatch(typeof(CricketCombatSelectItemCell), nameof(CricketCombatSelectItemCell.SetData))]
    internal static class SelectItemCellSetDataPatch
    {
        private static void Postfix(CricketCombatSelectItemCell __instance, object data)
        {
            try
            {
                if (!(data is ItemDisplayData item))
                    return;
                RowItemMain row = __instance.GetComponentInChildren<RowItemMain>();
                if (row == null)
                    return;
                WinrateBadge badge = __instance.GetComponent<WinrateBadge>();
                if (badge == null)
                    badge = __instance.gameObject.AddComponent<WinrateBadge>();
                badge.Bind(row, item);
            }
            catch (Exception)
            {
            }
        }
    }
}
