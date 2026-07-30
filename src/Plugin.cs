using GameData.Domains;
using GameData.Utilities;
using TaiwuModdingLib.Core.Plugin;

namespace QuquData
{
    [PluginConfig("QuquData", "ququ", "0.1.0")]
    public class Plugin : TaiwuRemakePlugin
    {
        public override void Initialize()
        {
            AdaptableLog.Info("[ququ-data] Mod initialized.");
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
            AdaptableLog.Info("[ququ-data] Mod disposed.");
        }
    }
}
