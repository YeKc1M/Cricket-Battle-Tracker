using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using GameData.Utilities;

namespace QuquData
{
    /// <summary>
    /// 把战斗记录实时上报到本地 ququ-server（POST /api/records）。
    /// fire-and-forget：不阻塞游戏线程，服务器不可达时丢弃本条，不重试、不补传。
    /// </summary>
    internal static class BattleUploader
    {
        private const string DefaultServerUrl = "http://127.0.0.1:8080";

        private static readonly HttpClient Client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(3),
        };

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = false,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        private static readonly string ServerUrl = ResolveServerUrl();

        /// <summary>异步上报一条 jsonl 记录；任何失败只记一条日志。</summary>
        public static void Upload(string jsonLine)
        {
            _ = UploadAsync(jsonLine);
        }

        private static async System.Threading.Tasks.Task UploadAsync(string jsonLine)
        {
            try
            {
                string body = JsonSerializer.Serialize(new { lines = new[] { jsonLine } }, JsonOptions);
                using (var content = new StringContent(body, Encoding.UTF8, "application/json"))
                using (await Client.PostAsync(ServerUrl + "/api/records", content).ConfigureAwait(false))
                {
                    // 不关心响应结果，失败也不重试
                }
            }
            catch (Exception ex)
            {
                AdaptableLog.Warning($"[ququ-data] upload failed: {ex.Message}", false);
            }
        }

        /// <summary>
        /// 服务器地址：默认 http://127.0.0.1:8080，
        /// 可用游戏根目录下 Mod/ququ-data/server_url.txt 的第一行覆盖。
        /// </summary>
        private static string ResolveServerUrl()
        {
            try
            {
                string path = Path.GetFullPath(Path.Combine(
                    AppContext.BaseDirectory, "..", "Mod", "ququ-data", "server_url.txt"));
                if (File.Exists(path))
                {
                    string url = File.ReadAllLines(path)[0].Trim().TrimEnd('/');
                    if (url.Length > 0)
                        return url;
                }
            }
            catch (Exception ex)
            {
                AdaptableLog.Warning($"[ququ-data] read server_url.txt failed: {ex.Message}", false);
            }
            return DefaultServerUrl;
        }
    }
}
