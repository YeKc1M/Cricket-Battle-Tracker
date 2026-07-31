using GameData.Domains;
using GameData.Utilities;
using HarmonyLib;
using TaiwuModdingLib.Core.Plugin;

namespace QuquData
{
    [PluginConfig("QuquData", "ququ", "0.4.0")]
    public class Plugin : TaiwuRemakePlugin
    {
        private Harmony _harmony;

        public override void Initialize()
        {
            _harmony = new Harmony("ququ.data");
            _harmony.PatchAll(typeof(Plugin).Assembly);
            AdaptableLog.Info($"[ququ-data] Mod initialized. Cricket battle log -> {CricketBattleRecorder.LogPath}");
        }

        public override void OnLoadedArchiveData()
        {
            // 存档加载完成后读取游戏数据的示例：太吾的 Id 与姓名
            int taiwuId = DomainManager.Taiwu.GetTaiwuCharId();
            string taiwuName = DomainManager.Character.GetName(taiwuId, true);
            AdaptableLog.Info($"[ququ-data] Archive loaded. Taiwu: {taiwuName} (Id={taiwuId})");
        }

        public override void Dispose()
        {
            _harmony?.UnpatchSelf();
            AdaptableLog.Info("[ququ-data] Mod disposed.");
        }
    }
}
