using System;
using System.Collections.Generic;
using System.Reflection;
using FrameWork;
using GameData.Domains.Building;
using GameData.Domains.Building.Display;
using GameData.Domains.Character;
using GameData.Domains.Character.Display;
using GameData.Domains.Item;
using GameData.Domains.Item.Display;
using GameData.Serializer;
using GameData.Utilities;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace QuquData.Frontend
{
    /// <summary>
    /// 抓蛐蛐页面持有数量统计：背包存活蛐蛐 + 蛰室（太吾村陈列促织）存活蛐蛐，
    /// 按种类 id（体色 ColorId + 部位 PartId）聚合。两路异步并发拉取，到齐后 DataVersion 自增，
    /// 栏位上的 CatchPlaceCountBadge 检测到版本变化即刷新文本。失败静默，回调不返回有 10 秒超时复位。
    /// </summary>
    internal static class CatchCountQuerier
    {
        private const int CricketItemType = 11; // 游戏代码里蛐蛐的物品类型
        private const double RequestTimeoutSeconds = 10; // 后端断开时回调永不返回，超时复位 Loading

        /// <summary>数据版本号：每次两路数据到齐合并后 +1，badge 据此判断需要重算文本。</summary>
        public static int DataVersion;

        /// <summary>游戏内 Mod 设置「抓蛐蛐数量显示」开关（默认开）：关闭时不显示数量、也不发起数据请求。</summary>
        public static bool Enabled = true;

        private static readonly Dictionary<(short color, short part), int> Counts =
            new Dictionary<(short color, short part), int>();

        private static bool _loading;
        private static int _pendingLegs;      // 一次 Refresh 有两条异步链（背包/蛰室），都回来才算完成
        private static DateTime _requestUtc;
        private static readonly Dictionary<(short color, short part), int> _invCounts =
            new Dictionary<(short color, short part), int>();
        private static readonly Dictionary<(short color, short part), int> _roomCounts =
            new Dictionary<(short color, short part), int>();

        public static int GetCount(short color, short part)
        {
            return Counts.TryGetValue((color, part), out int n) ? n : 0;
        }

        /// <summary>打开抓蛐蛐页面 / 抓取结束时调用：并发拉背包与蛰室数据。加载中（未超时）或开关关闭时直接忽略。</summary>
        public static void Refresh()
        {
            try
            {
                if (!Enabled)
                    return; // 设置开关关闭：不发起任何数据请求
                if (_loading)
                {
                    if ((DateTime.UtcNow - _requestUtc).TotalSeconds < RequestTimeoutSeconds)
                        return;
                    _loading = false; // 超时复位，允许重新发起
                    DebugLog.Log("[ququ-data] CatchCount refresh timeout, reset loading state.");
                }
                int taiwuCharId = SingletonObject.getInstance<BasicGameData>().TaiwuCharId;
                if (taiwuCharId < 0)
                    return; // 未载入存档
                _loading = true;
                _pendingLegs = 2;
                _requestUtc = DateTime.UtcNow;
                try
                {
                    CharacterDomainMethod.AsyncCall.GetCharacterItemsDisplayData(null, taiwuCharId, OnInventoryItemsData);
                }
                catch (Exception ex)
                {
                    DebugLog.Log($"[ququ-data] CatchCount request inventory FAILED: {ex}");
                    FinishLeg();
                }
                try
                {
                    BuildingDomainMethod.AsyncCall.GetCricketCollectionDisplayData(null, OnCollectionData);
                }
                catch (Exception ex)
                {
                    DebugLog.Log($"[ququ-data] CatchCount request collection FAILED: {ex}");
                    FinishLeg();
                }
            }
            catch (Exception ex)
            {
                _loading = false;
                DebugLog.Log($"[ququ-data] CatchCount refresh FAILED: {ex}");
            }
        }

        /// <summary>背包第一段回调：滤出蛐蛐，再批量拉每只的 CricketData（判死活用）。</summary>
        private static void OnInventoryItemsData(int offset, RawDataPool pool)
        {
            try
            {
                CharacterItemsDisplayData data = null;
                Serializer.Deserialize(pool, offset, ref data);
                _invCounts.Clear();
                if (data?.InventoryItems == null)
                {
                    FinishLeg();
                    return;
                }
                var crickets = new Dictionary<int, ItemDisplayData>();
                var keys = new List<ItemKey>();
                foreach (ItemDisplayData item in data.InventoryItems)
                {
                    if (item == null || item.RealKey.ItemType != CricketItemType)
                        continue;
                    crickets[item.Key.Id] = item;
                    keys.Add(item.Key);
                }
                if (keys.Count == 0)
                {
                    FinishLeg();
                    return;
                }
                // 第二段需要按 keys 下标对应 CricketData，暂存后发起批量请求
                _pendingInvKeys = keys;
                _pendingInvItems = crickets;
                ItemDomainMethod.AsyncCall.GetCricketDataList(null, keys, OnCricketDataList);
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] CatchCount parse inventory FAILED: {ex}");
                FinishLeg();
            }
        }

        private static List<ItemKey> _pendingInvKeys;
        private static Dictionary<int, ItemDisplayData> _pendingInvItems;

        /// <summary>背包第二段回调：List&lt;CricketData&gt; 与 keys 按下标对应，存活（非寿终）才计数。</summary>
        private static void OnCricketDataList(int offset, RawDataPool pool)
        {
            try
            {
                List<CricketData> list = null;
                Serializer.Deserialize(pool, offset, ref list);
                if (list != null && _pendingInvKeys != null && _pendingInvItems != null)
                {
                    for (int i = 0; i < list.Count && i < _pendingInvKeys.Count; i++)
                    {
                        CricketData cricket = list[i];
                        if (cricket == null || cricket.NaturalDeath)
                            continue; // 死蛐蛐不计数
                        ItemDisplayData item = _pendingInvItems[_pendingInvKeys[i].Id];
                        AddCount(_invCounts, item.CricketColorId, item.CricketPartId);
                    }
                }
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] CatchCount parse cricket data FAILED: {ex}");
            }
            finally
            {
                _pendingInvKeys = null;
                _pendingInvItems = null;
                FinishLeg();
            }
        }

        /// <summary>蛰室回调：CollectionCrickets 是陈列蛐蛐，AliveCrickets 是游戏官方的 itemId→是否存活。</summary>
        private static void OnCollectionData(int offset, RawDataPool pool)
        {
            try
            {
                CricketCollectionDisplayData data = null;
                Serializer.Deserialize(pool, offset, ref data);
                _roomCounts.Clear();
                if (data?.CollectionCrickets != null)
                {
                    foreach (ItemDisplayData item in data.CollectionCrickets)
                    {
                        if (item == null)
                            continue;
                        bool alive = data.AliveCrickets != null
                            && data.AliveCrickets.TryGetValue(item.Key.Id, out bool a) && a;
                        if (!alive)
                            continue; // 蛰室里的死蛐蛐不计数
                        AddCount(_roomCounts, item.CricketColorId, item.CricketPartId);
                    }
                }
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] CatchCount parse collection FAILED: {ex}");
            }
            finally
            {
                FinishLeg();
            }
        }

        private static void AddCount(Dictionary<(short color, short part), int> map, short color, short part)
        {
            map.TryGetValue((color, part), out int n);
            map[(color, part)] = n + 1;
        }

        /// <summary>一条异步链完成：两条都到齐后合并计数、版本号 +1，badge 下一帧刷新。</summary>
        private static void FinishLeg()
        {
            _pendingLegs--;
            if (_pendingLegs > 0)
                return;
            _loading = false;
            Counts.Clear();
            foreach (KeyValuePair<(short color, short part), int> pair in _invCounts)
                Counts[pair.Key] = pair.Value;
            foreach (KeyValuePair<(short color, short part), int> pair in _roomCounts)
            {
                Counts.TryGetValue(pair.Key, out int n);
                Counts[pair.Key] = n + pair.Value;
            }
            DataVersion++;
        }
    }

    /// <summary>
    /// 挂在抓蛐蛐页面每个捕捉栏位上的数量标签：栏位矩形右上角内侧新建一行 TextMeshProUGUI
    /// （右对齐、带黑色描边；品级标签在草丛上方、品种全名在中央，这个位置不会被其他 UI 挡住），
    /// 显示「种类名×N」（N = 背包存活 + 蛰室存活；0 只显示灰色）。
    /// 种类 id 每次重算时从 CricketPlaceInfo 引用现读（许愿蛐蛐等中途换种类也能跟上）；
    /// 种类名走 CricketCombineHelper.CalcCricketName((colorId, partId)) 元组重载
    /// （注意：三参重载的 nameId 是物品模板 id，传 0 会恒返回模板 0 的名字）。
    /// 字体从 ViewCatchCricket.cricketNameText 借（自建 TMP 没有中文字体会显示方块）。
    /// 显示受游戏内 Mod 设置「抓蛐蛐数量显示」开关控制（CatchCountQuerier.Enabled）：关闭时隐藏标签。
    /// </summary>
    internal sealed class CatchPlaceCountBadge : MonoBehaviour
    {
        private object _placeInfo;
        private FieldInfo _colorIdField, _partIdField;
        private TextMeshProUGUI _text;
        private int _appliedVersion = -1;
        private string _appliedText;
        private bool _valid;

        public void Bind(object placeInfo, FieldInfo colorIdField, FieldInfo partIdField, TMP_FontAsset font)
        {
            try
            {
                _placeInfo = placeInfo;
                _colorIdField = colorIdField;
                _partIdField = partIdField;
                if (_text == null)
                    CreateText(font);
                _valid = _text != null;
                _appliedVersion = -1; // 强制下一帧重算
                if (!CatchCountQuerier.Enabled)
                    _text.gameObject.SetActive(false); // 开关关闭：创建即隐藏，避免闪一下数量
            }
            catch (Exception ex)
            {
                _valid = false;
                DebugLog.Log($"[ququ-data] CatchPlaceCountBadge bind FAILED: {ex}");
            }
        }

        private void CreateText(TMP_FontAsset font)
        {
            var go = new GameObject("QuquCountBadge", typeof(RectTransform));
            go.transform.SetParent(transform, false);
            var rt = (RectTransform)go.transform;
            // 栏位矩形右上角内侧：品级标签在草丛上方、品种全名在中央（都是别的 UI），这个位置不会被挡
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-4f, -4f);
            rt.sizeDelta = new Vector2(220f, 26f);
            _text = go.AddComponent<TextMeshProUGUI>();
            if (font != null)
                _text.font = font;
            _text.fontSize = 18f;
            _text.alignment = TextAlignmentOptions.TopRight; // 右对齐，长名字向左延展
            _text.raycastTarget = false; // 不挡栏位点击
            // 黑色描边，保证压在彩色草丛美术上可读
            var outline = go.AddComponent<UnityEngine.UI.Outline>();
            outline.effectColor = Color.black;
            outline.effectDistance = new Vector2(1f, -1f);
        }

        private void Update()
        {
            if (!_valid || _text == null || _placeInfo == null)
                return;
            if (!CatchCountQuerier.Enabled)
            {
                // 设置开关关闭：隐藏标签，不显示数量
                if (_text.gameObject.activeSelf)
                    _text.gameObject.SetActive(false);
                return;
            }
            if (!_text.gameObject.activeSelf)
            {
                // 开关刚从关切回开：恢复显示并强制重算，同时拉一次最新数据
                _text.gameObject.SetActive(true);
                _appliedVersion = -1;
                CatchCountQuerier.Refresh();
            }
            if (_appliedVersion == CatchCountQuerier.DataVersion)
                return;
            try
            {
                short colorId = (short)_colorIdField.GetValue(_placeInfo);
                short partId = (short)_partIdField.GetValue(_placeInfo);
                string speciesName = CricketCombineHelper.CalcCricketName((colorId, partId));
                if (string.IsNullOrEmpty(speciesName))
                    speciesName = $"{colorId}/{partId}";
                int n = CatchCountQuerier.GetCount(colorId, partId);
                string text = $"{speciesName}×{n}";
                _appliedVersion = CatchCountQuerier.DataVersion;
                if (text == _appliedText)
                    return;
                _appliedText = text;
                _text.text = text;
                _text.color = n > 0
                    ? new Color(0.62f, 0.95f, 0.62f) // 有存活：亮绿
                    : new Color(0.6f, 0.6f, 0.6f);  // 没有：灰
            }
            catch (Exception)
            {
                // 单次重算失败下一帧再试（不改 _appliedVersion）
            }
        }
    }

    /// <summary>栏位创建后：给每个捕捉栏位挂数量标签（私有嵌套类型 CricketPlaceInfo 走反射，缓存 FieldInfo）。</summary>
    [HarmonyPatch(typeof(ViewCatchCricket), "InitCatchPlace")]
    internal static class CatchPlaceInitPatch
    {
        private static readonly FieldInfo PlaceListField = typeof(ViewCatchCricket).GetField(
            "_catchPlaceList", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo NameTextField = typeof(ViewCatchCricket).GetField(
            "cricketNameText", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static FieldInfo _colorIdField, _partIdField, _placeViewField;
        private static bool _logged;

        private static void Postfix(ViewCatchCricket __instance)
        {
            try
            {
                if (PlaceListField == null)
                    return;
                if (!(PlaceListField.GetValue(__instance) is Array places))
                    return;
                TMP_FontAsset font = null;
                if (NameTextField != null && NameTextField.GetValue(__instance) is TextMeshProUGUI nameText)
                    font = nameText.font;
                foreach (object info in places)
                {
                    if (info == null)
                        continue;
                    Type t = info.GetType();
                    if (_colorIdField == null)
                    {
                        _colorIdField = t.GetField("CricketColorId");
                        _partIdField = t.GetField("CricketPartsId");
                        _placeViewField = t.GetField("PlaceView");
                    }
                    if (_colorIdField == null || _partIdField == null || _placeViewField == null)
                        return;
                    if (!(_placeViewField.GetValue(info) is Component placeView))
                        continue;
                    CatchPlaceCountBadge badge = placeView.GetComponent<CatchPlaceCountBadge>();
                    if (badge == null)
                        badge = placeView.gameObject.AddComponent<CatchPlaceCountBadge>();
                    // 存 info 引用 + FieldInfo，badge 每次重算时现读种类 id（中途换种类也能跟上）
                    badge.Bind(info, _colorIdField, _partIdField, font);
                }
                if (!_logged)
                {
                    _logged = true;
                    DebugLog.Log($"[ququ-data] CatchCount badges bound: {places.Length} places.");
                }
                // 栏位就绪后立即拉一次数据（页面 OnEnable 也会拉，Loading 防重）
                CatchCountQuerier.Refresh();
            }
            catch (Exception ex)
            {
                if (!_logged)
                {
                    _logged = true;
                    DebugLog.Log($"[ququ-data] CatchCount badge bind patch FAILED: {ex}");
                }
            }
        }
    }

    /// <summary>打开抓蛐蛐页面：刷新背包 + 蛰室存活计数。</summary>
    [HarmonyPatch(typeof(ViewCatchCricket), "OnEnable")]
    internal static class CatchCountOnEnablePatch
    {
        private static void Postfix()
        {
            try
            {
                CatchCountQuerier.Refresh();
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>抓取结束：新抓到的蛐蛐入背包，重新计数。</summary>
    [HarmonyPatch(typeof(ViewCatchCricket), "FinishCatch")]
    internal static class CatchCountFinishPatch
    {
        private static void Postfix()
        {
            try
            {
                CatchCountQuerier.Refresh();
            }
            catch (Exception)
            {
            }
        }
    }
}
