using System;
using System.IO;
using System.Net.Http;
using System.Text;

namespace QuquData.Frontend
{
    /// <summary>
    /// 把 UiMatch 记录实时上报到本地 ququ-server（POST /api/records）。
    /// fire-and-forget：不阻塞游戏线程，服务器不可达时丢弃本条，不重试、不补传。
    /// 前端环境受限（netstandard2.1），请求体用手写 JSON 拼接。
    /// </summary>
    internal static class Uploader
    {
        private const string DefaultServerUrl = "http://127.0.0.1:8080";

        private static readonly HttpClient Client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(3),
        };

        private static readonly string _serverUrl = ResolveServerUrl();

        /// <summary>服务器地址（胜率查询等其他功能复用）。</summary>
        internal static string ServerUrl => _serverUrl;

        /// <summary>异步上报一条 jsonl 记录；任何失败静默丢弃。</summary>
        public static void Upload(string jsonLine)
        {
            _ = UploadAsync(jsonLine);
        }

        private static async System.Threading.Tasks.Task UploadAsync(string jsonLine)
        {
            try
            {
                var sb = new StringBuilder(jsonLine.Length + 32);
                sb.Append("{\"lines\":[");
                AppendJsonString(sb, jsonLine);
                sb.Append("]}");
                using (var content = new StringContent(sb.ToString(), Encoding.UTF8, "application/json"))
                using (await Client.PostAsync(ServerUrl + "/api/records", content).ConfigureAwait(false))
                {
                    // 不关心响应结果，失败也不重试
                }
            }
            catch (Exception)
            {
                // 上报失败只丢这一条，不影响游戏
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
                var dir = new DirectoryInfo(AppContext.BaseDirectory);
                for (int i = 0; i < 5 && dir != null; i++, dir = dir.Parent)
                {
                    string candidate = Path.Combine(dir.FullName, "Mod", "ququ-data", "server_url.txt");
                    if (File.Exists(candidate))
                    {
                        string url = File.ReadAllLines(candidate)[0].Trim().TrimEnd('/');
                        if (url.Length > 0)
                            return url;
                    }
                }
            }
            catch (Exception)
            {
            }
            return DefaultServerUrl;
        }

        private static void AppendJsonString(StringBuilder sb, string value)
        {
            sb.Append('"');
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ')
                            sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else
                            sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
