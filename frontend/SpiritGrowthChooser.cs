using System;
using System.Collections.Generic;
using FrameWork;
using Game.Views;
using GameData.Domains.Item;
using GameData.Domains.Mod;
using GameData.Serializer;
using GameData.Utilities;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace QuquData.Frontend
{
    /// <summary>
    /// 蛐蛐灵性成长自选窗口（IMGUI）：后端把「灵性满100」的成长记入存档 Mod 数据（详见 src/SpiritGrowthChooser.cs），
    /// 本窗口每 2 秒轮询一次，队列非空时弹出，玩家点选属性后经官方 Mod 通道
    /// ModDomainMethod.Call.CallModMethodWithParam 通知后端应用成长。
    /// 轮询回调不返回（后端断开/存档未载入）有 10 秒超时复位（同 CatchCountQuerier）。
    /// </summary>
    internal sealed class SpiritGrowthChooserWindow : MonoBehaviour
    {
        private const string PendingDataKey = "CricketGrowthPending";
        private const string ChooseMethodName = "ChooseCricketGrowth";
        private const double PollIntervalSeconds = 2;
        private const double RequestTimeoutSeconds = 10;

        /// <summary>游戏内 Mod 设置「灵性成长自选」开关（默认开）：关闭时不轮询也不弹窗（后端同时恢复原版随机）。</summary>
        public static bool Enabled = true;

        /// <summary>FrontendPlugin 初始化时写入（GetSetting/CallModMethod 都要用）。</summary>
        public static string ModIdStr;

        /// <summary>
        /// 是否已进入世界（BasicGameData.OnWorldDataReady/OnLeaveWorld 补丁维护）。
        /// 必须用此标志而不能用 TaiwuCharId >= 0：int 默认 0，主菜单时 TaiwuCharId=0 会误判；
        /// 主菜单/离开世界时轮询 GetString 会让后端 ModDomain.GetModData 抛 KeyNotFoundException 弄断桥接（2026-08-09 实测）。
        /// </summary>
        public static bool InWorld;

        private static SpiritGrowthChooserWindow _instance;

        /// <summary>一次待选成长（与后端 CSV 条目对应：itemId,colorId,partId,名字）。</summary>
        private sealed class PendingEntry
        {
            public int ItemId;
            public int ColorId;
            public int PartId;
            public string Name;
        }

        // 12 个选项：索引 0~10 = ECricketCombatPropertyType，11 = 耐久；
        // 成长值与后端 GlobalConfig.CricketSpiritGrowthProperties=[10,10,1,1,1,5,1,5,5,1,5]、CricketSpiritGrowthDurability=1 一致
        private static readonly string[] ChoiceLabels =
        {
            "耐力 +10", "斗性 +10", "气势 +1", "角力 +1", "牙钳 +1", "致命 +5",
            "伤害 +1", "致残 +5", "防御 +5", "减伤 +1", "反击 +5", "耐久 +1",
        };

        private readonly List<PendingEntry> _pending = new List<PendingEntry>();
        private bool _waiting;              // 上一次轮询请求尚未返回
        private DateTime _requestUtc = DateTime.MinValue;
        private DateTime _nextPollUtc = DateTime.MinValue;
        private int _snoozeCount = -1;      // 点「稍后」时的队列长度；队列长度变化后重新弹窗
        private Rect _windowRect = new Rect(320f, 180f, 340f, 330f);
        private GameObject _blockerGo;      // 窗口区域下方的透明 uGUI 阻挡面板（防点击穿透，同 SimBattle）
        private RectTransform _blockerRect;

        /// <summary>创建窗口宿主（一次性 guard 由调用方保证，重复调用安全）。</summary>
        public static void EnsureCreated()
        {
            if (_instance != null)
                return;
            var go = new GameObject("QuquSpiritGrowthChooser");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<SpiritGrowthChooserWindow>();
            _instance.CreateBlocker();
        }

        /// <summary>进入世界时调用：解除轮询间隔限制，让下一帧立即发起首次轮询。</summary>
        public static void ResetPollTimer()
        {
            if (_instance != null)
                _instance._nextPollUtc = DateTime.MinValue;
        }

        /// <summary>GUI 缩放系数：以 720p 为基准 1 倍，按屏幕高度放大，上限 2 倍（同 SimBattle）。</summary>
        private static float ComputeGuiScale()
        {
            float scale = Screen.height / 720f;
            return Mathf.Clamp(scale, 1f, 2f);
        }

        private bool WindowVisible => Enabled && InWorld && _pending.Count > 0 && _pending.Count != _snoozeCount;

        /// <summary>盖在游戏 UI 之上的全透明阻挡面板，只垫在窗口矩形区域下方（点窗口不穿透到游戏 UI）。</summary>
        private void CreateBlocker()
        {
            try
            {
                _blockerGo = new GameObject("QuquSpiritGrowthClickBlocker", typeof(Canvas),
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
                DebugLog.Log($"[ququ-data] SpiritGrowth click blocker create FAILED: {ex}");
            }
        }

        /// <summary>每帧把阻挡面板同步到窗口当前屏幕像素矩形。</summary>
        private void SyncBlocker()
        {
            if (_blockerGo == null)
                return;
            bool visible = WindowVisible;
            if (_blockerGo.activeSelf != visible)
                _blockerGo.SetActive(visible);
            if (!visible)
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
                SyncBlocker();
                if (!Enabled || !InWorld || string.IsNullOrEmpty(ModIdStr))
                    return;
                if (_waiting)
                {
                    if ((DateTime.UtcNow - _requestUtc).TotalSeconds >= RequestTimeoutSeconds)
                    {
                        _waiting = false; // 超时复位，允许重新发起
                        DebugLog.Log("[ququ-data] SpiritGrowth poll timeout, reset waiting state.");
                    }
                    else
                    {
                        return;
                    }
                }
                if (DateTime.UtcNow < _nextPollUtc)
                    return;
                _nextPollUtc = DateTime.UtcNow.AddSeconds(PollIntervalSeconds);
                _waiting = true;
                _requestUtc = DateTime.UtcNow;
                ModDomainMethod.AsyncCall.GetString(null, ModIdStr, PendingDataKey, true, OnPending);
            }
            catch (Exception ex)
            {
                _waiting = false;
                DebugLog.Log($"[ququ-data] SpiritGrowth poll FAILED: {ex}");
            }
        }

        /// <summary>轮询回调：解析待选队列 CSV（itemId,colorId,partId,名字;...）。</summary>
        private void OnPending(int offset, RawDataPool pool)
        {
            try
            {
                string csv = null;
                Serializer.Deserialize(pool, offset, ref csv);
                _pending.Clear();
                if (!string.IsNullOrEmpty(csv))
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
                if (_pending.Count == 0)
                    _snoozeCount = -1; // 队列清空后解除「稍后」
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] SpiritGrowth parse pending FAILED: {ex}");
            }
            finally
            {
                _waiting = false;
            }
        }

        /// <summary>玩家点选属性：通知后端应用成长，本地先移除该条并尽快重新轮询（以后端回写为准）。</summary>
        private void Choose(PendingEntry entry, int propertyIndex)
        {
            try
            {
                var data = new SerializableModData();
                data.Set("ItemId", entry.ItemId);
                data.Set("PropertyIndex", propertyIndex);
                ModDomainMethod.Call.CallModMethodWithParam(ModIdStr, ChooseMethodName, data);
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] SpiritGrowth choose FAILED: {ex}");
            }
            _pending.Remove(entry);
            _snoozeCount = -1;
            _nextPollUtc = DateTime.MinValue; // 立即重新轮询
        }

        private void OnGUI()
        {
            if (!WindowVisible)
                return;
            Matrix4x4 oldMatrix = GUI.matrix;
            try
            {
                float scale = ComputeGuiScale();
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
                _windowRect = GUI.Window(20462, _windowRect, DrawWindow, "促织灵性成长 [ququ-data]");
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

        private void DrawWindow(int id)
        {
            PendingEntry current = _pending.Count > 0 ? _pending[0] : null;
            if (current == null)
                return;
            string name = current.Name;
            if (string.IsNullOrEmpty(name))
            {
                try { name = CricketCombineHelper.CalcCricketName(((short)current.ColorId, (short)current.PartId)); }
                catch (Exception) { name = "未知促织"; }
            }
            GUILayout.Label($"{name} 的灵性有所感悟，请选择一项成长（还剩 {_pending.Count} 次）：");
            GUILayout.Space(6f);
            for (int i = 0; i < ChoiceLabels.Length; i += 2)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(ChoiceLabels[i]))
                    Choose(current, i);
                if (i + 1 < ChoiceLabels.Length && GUILayout.Button(ChoiceLabels[i + 1]))
                    Choose(current, i + 1);
                GUILayout.EndHorizontal();
            }
            GUILayout.Space(6f);
            if (GUILayout.Button("稍后（成长保留，下个队列变化时再提醒）"))
                _snoozeCount = _pending.Count;
            GUI.DragWindow();
        }
    }

    /// <summary>主菜单界面初始化后：一次性创建灵性成长窗口宿主（主菜单是游戏启动后必然存在的界面）。</summary>
    [HarmonyPatch(typeof(ViewMainMenu), nameof(ViewMainMenu.OnInit))]
    internal static class MainMenuSpiritGrowthWindowPatch
    {
        private static bool _created;

        private static void Postfix()
        {
            if (_created)
                return;
            _created = true;
            try
            {
                SpiritGrowthChooserWindow.EnsureCreated();
                DebugLog.Log("[ququ-data] SpiritGrowth window host created.");
            }
            catch (Exception ex)
            {
                DebugLog.Log($"[ququ-data] SpiritGrowth window host create FAILED: {ex}");
            }
        }
    }

    /// <summary>进入世界后：标记可轮询（此时后端存档 Mod 数据已就绪，GetString 不会抛 KeyNotFound），并立即发起首次轮询。</summary>
    [HarmonyPatch(typeof(BasicGameData), nameof(BasicGameData.OnWorldDataReady))]
    internal static class SpiritGrowthWorldReadyPatch
    {
        private static void Postfix()
        {
            SpiritGrowthChooserWindow.InWorld = true;
            SpiritGrowthChooserWindow.ResetPollTimer();
        }
    }

    /// <summary>离开世界（回主菜单/换存档）后：停止轮询并隐藏窗口（此时再发请求会弄断桥接，见 InWorld 注释）。</summary>
    [HarmonyPatch(typeof(BasicGameData), nameof(BasicGameData.OnLeaveWorld))]
    internal static class SpiritGrowthLeaveWorldPatch
    {
        private static void Postfix()
        {
            SpiritGrowthChooserWindow.InWorld = false;
        }
    }
}
