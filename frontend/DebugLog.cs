using System;
using System.IO;
using System.Text;

namespace QuquData.Frontend
{
    /// <summary>
    /// 前端调试日志：追加写 Mod/ququ-data/frontend_debug.log。
    /// 前端环境没有日志通道（惯例是静默吞异常），排查问题全靠它；任何失败静默。
    /// </summary>
    internal static class DebugLog
    {
        private static readonly string LogFilePath = ResolveLogPath();

        public static void Log(string message)
        {
            try
            {
                string dir = Path.GetDirectoryName(LogFilePath);
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}\n";
                using (var stream = new FileStream(LogFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                    writer.Write(line);
            }
            catch (Exception)
            {
            }
        }

        private static string ResolveLogPath()
        {
            try
            {
                var dir = new DirectoryInfo(AppContext.BaseDirectory);
                for (int i = 0; i < 5 && dir != null; i++, dir = dir.Parent)
                {
                    string candidate = Path.Combine(dir.FullName, "Mod", "ququ-data");
                    if (Directory.Exists(candidate))
                        return Path.Combine(candidate, "frontend_debug.log");
                }
            }
            catch (Exception)
            {
            }
            return Path.Combine(AppContext.BaseDirectory, "frontend_debug.log");
        }
    }
}
