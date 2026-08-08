using System;
using System.Collections.Generic;
using System.Text;
using FrameWork;
using GameData.Domains.Building;
using GameData.Domains.Map;
using GameData.Serializer;
using GameData.Utilities;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QuquData.Frontend
{
    /// <summary>
    /// 大地图悬停村庄地块时，在 MouseTipMapBlock 的聚居点信息栏（SettlementLayout）下追加一行元鸡领养信息：
    /// 村里还有元鸡 → 绿色显示「元鸡：名字（属性加成）」；已被领养走 → 灰色显示「元鸡：已被领养」。
    /// 取数走桥接两跳链（都用已验证签名）：GetSettlementChickenList(settlementId) → List&lt;int&gt;，
    /// 非空再 GetChickenData(id) → Chicken（含 TemplateId）；名字和加成在前端本地查
    /// Config.Chicken / Config.CharacterFeature（赐啼特性的非零六维/七情字段即加成）。
    /// 悬停快速移动时用请求序号 + settlementId 双重比对丢弃过期回调；
    /// 后端断开时回调永不返回也无妨——下一次悬停会发起新请求（序号自增即自动作废旧请求）。
    /// 受游戏内 Mod 设置「元鸡领养信息」开关控制（Enabled）：关闭时隐藏标签、不发起请求。
    /// </summary>
    internal static class ChickenAdoptionTip
    {
        private const string LabelName = "QuquChickenAdoptLabel";

        /// <summary>游戏内 Mod 设置「元鸡领养信息」开关（默认开）。</summary>
        public static bool Enabled = true;

        private static int _requestSeq;
        private static int _currentSettlementId = -1;

        /// <summary>RefreshSettlementInfo postfix（两个同名 MouseTipMapBlock 类共用）：发起该村元鸡查询。</summary>
        public static void OnRefreshSettlementInfo(MonoBehaviour tip, int settlementId)
        {
            try
            {
                _currentSettlementId = settlementId;
                int seq = ++_requestSeq;
                if (!Enabled || settlementId < 0)
                {
                    SetLabelVisible(tip, false);
                    return;
                }
                BuildingDomainMethod.AsyncCall.GetSettlementChickenList(null, settlementId, true,
                    (offset, pool) => OnChickenIdList(tip, settlementId, seq, offset, pool));
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] ChickenAdoption query FAILED: {ex}");
            }
        }

        /// <summary>第一跳回调：空列表 = 本存档已被领养走；非空则拉第一只鸡的详情。</summary>
        private static void OnChickenIdList(MonoBehaviour tip, int settlementId, int seq, int offset, RawDataPool pool)
        {
            try
            {
                if (IsStale(tip, settlementId, seq))
                    return;
                List<int> ids = null;
                Serializer.Deserialize(pool, offset, ref ids);
                if (ids == null || ids.Count == 0)
                {
                    SetLabel(tip, "元鸡：已被领养", false);
                    return;
                }
                BuildingDomainMethod.AsyncCall.GetChickenData(null, ids[0],
                    (offset2, pool2) => OnChickenData(tip, settlementId, seq, offset2, pool2));
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] ChickenAdoption parse id list FAILED: {ex}");
            }
        }

        /// <summary>第二跳回调：查 Config 拼「名字（加成）」并显示。</summary>
        private static void OnChickenData(MonoBehaviour tip, int settlementId, int seq, int offset, RawDataPool pool)
        {
            try
            {
                if (IsStale(tip, settlementId, seq))
                    return;
                Chicken chicken = default;
                Serializer.Deserialize(pool, offset, ref chicken);
                SetLabel(tip, BuildText(chicken.TemplateId), true);
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] ChickenAdoption parse chicken data FAILED: {ex}");
            }
        }

        /// <summary>过期响应判定：tooltip 已销毁、悬停已移到别的块、或已有更新的请求。</summary>
        private static bool IsStale(MonoBehaviour tip, int settlementId, int seq)
        {
            return tip == null || seq != _requestSeq || settlementId != _currentSettlementId || !Enabled;
        }

        /// <summary>拼显示文本：元鸡：名字（膂力+2 悟性+3 …）。查表失败退回只显示模板 id。</summary>
        private static string BuildText(short templateId)
        {
            try
            {
                Config.ChickenItem item = Config.Chicken.Instance[templateId];
                string name = string.IsNullOrEmpty(item.Name) ? $"#{templateId}" : item.Name;
                string bonuses = BuildBonusText(item.FeatureId);
                return bonuses.Length > 0 ? $"元鸡：{name}（{bonuses}）" : $"元鸡：{name}";
            }
            catch (Exception)
            {
                return $"元鸡：#{templateId}";
            }
        }

        /// <summary>赐啼特性（Config.CharacterFeature）的非零六维/七情字段即领养加成，拼成一行。</summary>
        private static string BuildBonusText(short featureId)
        {
            Config.CharacterFeatureItem feat = Config.CharacterFeature.Instance[featureId];
            var sb = new StringBuilder();
            Append(sb, "膂力", feat.Strength);
            Append(sb, "体质", feat.Vitality);
            Append(sb, "灵敏", feat.Dexterity);
            Append(sb, "根骨", feat.Energy);
            Append(sb, "悟性", feat.Intelligence);
            Append(sb, "定力", feat.Concentration);
            Append(sb, "冷静", feat.PersonalityCalm);
            Append(sb, "聪慧", feat.PersonalityClever);
            Append(sb, "热情", feat.PersonalityEnthusiastic);
            Append(sb, "勇壮", feat.PersonalityBrave);
            Append(sb, "坚毅", feat.PersonalityFirm);
            Append(sb, "机缘", feat.PersonalityLucky);
            Append(sb, "洞察", feat.PersonalityPerceptive);
            return sb.ToString();
        }

        private static void Append(StringBuilder sb, string name, int value)
        {
            if (value == 0)
                return;
            if (sb.Length > 0)
                sb.Append(' ');
            sb.Append(name);
            if (value > 0)
                sb.Append('+');
            sb.Append(value);
        }

        private static void SetLabelVisible(MonoBehaviour tip, bool visible)
        {
            if (tip == null)
                return;
            GameObject layout = GetSettlementLayout(tip);
            if (layout == null)
                return;
            Transform child = layout.transform.Find(LabelName);
            if (child != null && child.gameObject.activeSelf != visible)
                child.gameObject.SetActive(visible);
        }

        /// <summary>在 SettlementLayout 下新建/复用一行 TMP 并填字；字体借 _cultureLabel（自建 TMP 无中文字体会变方块）。</summary>
        private static void SetLabel(MonoBehaviour tip, string text, bool available)
        {
            if (tip == null)
                return;
            GameObject layout = GetSettlementLayout(tip);
            if (layout == null)
                return;
            Transform child = layout.transform.Find(LabelName);
            TextMeshProUGUI label = child != null ? child.GetComponent<TextMeshProUGUI>() : null;
            if (label == null)
                label = CreateLabel(tip, layout);
            if (label == null)
                return;
            label.text = text;
            label.color = available
                ? new Color(0.62f, 0.95f, 0.62f) // 可领养：亮绿
                : new Color(0.6f, 0.6f, 0.6f);  // 已被领养：灰
            if (!label.gameObject.activeSelf)
                label.gameObject.SetActive(true);
            // tooltip 高度按内容自适应，追加一行后强制重建布局
            RectTransform rt = tip.GetComponent<RectTransform>();
            if (rt != null)
                LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
        }

        private static TextMeshProUGUI CreateLabel(MonoBehaviour tip, GameObject layout)
        {
            try
            {
                TextMeshProUGUI cultureLabel = Traverse.Create(tip)
                    .Field("_cultureLabel").GetValue<TextMeshProUGUI>();
                var go = new GameObject(LabelName, typeof(RectTransform));
                go.transform.SetParent(layout.transform, false);
                var label = go.AddComponent<TextMeshProUGUI>();
                if (cultureLabel != null)
                {
                    label.font = cultureLabel.font;
                    label.fontSize = cultureLabel.fontSize;
                }
                else
                {
                    label.fontSize = 18f;
                }
                label.raycastTarget = false; // 不挡 tooltip 交互
                var outline = go.AddComponent<Outline>();
                outline.effectColor = Color.black;
                outline.effectDistance = new Vector2(1f, -1f);
                return label;
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] ChickenAdoption create label FAILED: {ex}");
                return null;
            }
        }

        /// <summary>_settlementLayout 是 private 字段，且两个同名类各有一份，按运行时类型反射读取。</summary>
        private static GameObject GetSettlementLayout(MonoBehaviour tip)
        {
            try
            {
                return Traverse.Create(tip).Field("_settlementLayout").GetValue<GameObject>();
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>旧版 MouseTipMapBlock（全局命名空间）：两个同名类不知道 prefab 实际挂哪个，都 patch，只有一个会执行。</summary>
    [HarmonyPatch(typeof(global::MouseTipMapBlock), "RefreshSettlementInfo")]
    internal static class ChickenAdoptionTipPatchLegacy
    {
        private static void Postfix(global::MouseTipMapBlock __instance, MapBlockData blockData, int settlementId)
        {
            try
            {
                ChickenAdoptionTip.OnRefreshSettlementInfo(__instance, settlementId);
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>新版 MouseTipMapBlock（Game.Views.MouseTips 命名空间）。</summary>
    [HarmonyPatch(typeof(Game.Views.MouseTips.MouseTipMapBlock), "RefreshSettlementInfo")]
    internal static class ChickenAdoptionTipPatch
    {
        private static void Postfix(Game.Views.MouseTips.MouseTipMapBlock __instance, MapBlockData blockData, int settlementId)
        {
            try
            {
                ChickenAdoptionTip.OnRefreshSettlementInfo(__instance, settlementId);
            }
            catch (Exception)
            {
            }
        }
    }
}
