using System;
using GameData.Domains;
using GameData.Utilities;
using HarmonyLib;
using TaiwuModdingLib.Core.Plugin;

namespace QuquData
{
    [PluginConfig("QuquData", "ququ", "0.7.1")]
    public class Plugin : TaiwuRemakePlugin
    {
        private Harmony _harmony;

        public override void Initialize()
        {
            _harmony = new Harmony("ququ.data");
            _harmony.PatchAll(typeof(Plugin).Assembly);
            AdaptableLog.Info($"[ququ-data] Mod initialized. Cricket battle log -> {CricketBattleRecorder.LogPath}");
            SpiritGrowthChooser.Register(this.ModIdStr);
            ReadDebugModeSetting();
            ReadSpiritGrowthSetting();
        }

        public override void OnModSettingUpdate()
        {
            ReadDebugModeSetting();
            ReadSpiritGrowthSetting();
        }

        /// <summary>读取游戏内 Mod 设置的「Debug模式」开关。GetSetting 行为未实测，每步打日志方便排查。</summary>
        private void ReadDebugModeSetting()
        {
            try
            {
                AdaptableLog.Info($"[ququ-data] ReadDebugModeSetting: ModIdStr={this.ModIdStr}");
                // 注意 GetSetting 第三参是 ref 而非 out（前后端皆同）
                bool enabled = false;
                bool ok = DomainManager.Mod.GetSetting(this.ModIdStr, "DebugMode", ref enabled);
                AdaptableLog.Info($"[ququ-data] GetSetting(DebugMode) returned {ok}, value={enabled}");
                if (ok)
                    CricketBattleRecorder.DebugMode = enabled;
            }
            catch (Exception ex)
            {
                AdaptableLog.Warning($"[ququ-data] Read DebugMode setting failed: {ex}", false);
            }
        }

        /// <summary>读取游戏内 Mod 设置的「灵性成长自选」开关（默认开），写入 SpiritGrowthChooser.Enabled。</summary>
        private void ReadSpiritGrowthSetting()
        {
            try
            {
                // 注意 GetSetting 第三参是 ref 而非 out（前后端皆同）
                bool enabled = true;
                bool ok = DomainManager.Mod.GetSetting(this.ModIdStr, "SpiritGrowthChoice", ref enabled);
                AdaptableLog.Info($"[ququ-data] GetSetting(SpiritGrowthChoice) returned {ok}, value={enabled}");
                if (ok)
                    SpiritGrowthChooser.Enabled = enabled;
            }
            catch (Exception ex)
            {
                AdaptableLog.Warning($"[ququ-data] Read SpiritGrowthChoice setting failed: {ex}", false);
            }
        }

        public override void OnLoadedArchiveData()
        {
            // 存档加载完成后读取游戏数据的示例：太吾的 Id 与姓名
            int taiwuId = DomainManager.Taiwu.GetTaiwuCharId();
            string taiwuName = DomainManager.Character.GetName(taiwuId, true);
            AdaptableLog.Info($"[ququ-data] Archive loaded. Taiwu: {taiwuName} (Id={taiwuId})");
            SpiritGrowthChooser.LoadFromArchive();
        }

        public override void Dispose()
        {
            _harmony?.UnpatchSelf();
            AdaptableLog.Info("[ququ-data] Mod disposed.");
        }
    }
}
