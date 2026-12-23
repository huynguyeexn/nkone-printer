using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    public class UpdateCheckResult
    {
        public bool Success { get; set; }
        public bool UpdateAvailable { get; set; }
        public string CurrentVersion { get; set; }
        public string LatestVersion { get; set; }
        public string ReleaseTitle { get; set; }
        public string ReleaseNotes { get; set; }
        public string DownloadUrl { get; set; }
        public string ReleasePageUrl { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class UpdateService
    {
        public const string DefaultOwner = "huynguyeexn";
        public const string DefaultRepo = "nkone-printer";
        public const string TargetAssetName = "NKOnePrinterDoctor.exe";

        private readonly string _owner;
        private readonly string _repo;

        public UpdateService(string owner = DefaultOwner, string repo = DefaultRepo)
        {
            _owner = owner;
            _repo = repo;
        }

        public static Version GetCurrentAppVersion()
        {
            var entry = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
            return entry.GetName().Version ?? new Version(1, 0, 0, 0);
        }

        /// <summary>The version shown in the UI, taken from the assembly so that it cannot drift from the release.</summary>
        public static string DisplayVersion
        {
            get { return "v" + Normalize3Part(GetCurrentAppVersion()); }
        }

        public static bool IsNewerVersion(string latestTag, Version currentVersion)
        {
            if (string.IsNullOrWhiteSpace(latestTag) || currentVersion == null)
                return false;

            string clean = latestTag.Trim().TrimStart('v', 'V');
            int dash = clean.IndexOf('-');
            if (dash > 0) clean = clean.Substring(0, dash);

            Version latest;
            if (!Version.TryParse(clean, out latest))
                return false;

            Version normLatest = Normalize3Part(latest);
            Version normCurrent = Normalize3Part(currentVersion);
            return normLatest > normCurrent;
        }

        private static Version Normalize3Part(Version v)
        {
            return new Version(
                Math.Max(0, v.Major),
                Math.Max(0, v.Minor),
                Math.Max(0, v.Build));
        }

        public static UpdateCheckResult ParseGitHubReleaseJson(string json, Version currentVersion)
        {
            var res = new UpdateCheckResult
            {
                CurrentVersion = Normalize3Part(currentVersion).ToString()
            };

            try
            {
                var root = SimpleJson.Deserialize<Dictionary<string, object>>(json);
                if (root == null)
                {
                    res.Success = false;
                    res.ErrorMessage = "Dữ liệu phản hồi từ GitHub không hợp lệ.";
                    return res;
                }

                string tagName = GetString(root, "tag_name");
                res.LatestVersion = string.IsNullOrEmpty(tagName) ? string.Empty : tagName.TrimStart('v', 'V');
                res.ReleaseTitle = GetString(root, "name");
                res.ReleaseNotes = GetString(root, "body");
                res.ReleasePageUrl = GetString(root, "html_url");

                object assetsObj;
                if (root.TryGetValue("assets", out assetsObj) && assetsObj is System.Collections.IEnumerable)
                {
                    foreach (object item in (System.Collections.IEnumerable)assetsObj)
                    {
                        var asset = item as Dictionary<string, object>;
                        if (asset == null) continue;
                        string name = GetString(asset, "name");
                        if (name.Equals(TargetAssetName, StringComparison.OrdinalIgnoreCase))
                        {
                            res.DownloadUrl = GetString(asset, "browser_download_url");
                            break;
                        }
                    }
                }

                res.UpdateAvailable = IsNewerVersion(tagName, currentVersion) && !string.IsNullOrEmpty(res.DownloadUrl);
                res.Success = true;
                return res;
            }
            catch (Exception ex)
            {
                res.Success = false;
                res.ErrorMessage = "Lỗi phân tích thông tin bản phát hành: " + ex.Message;
                return res;
            }
        }

        public async Task<UpdateCheckResult> CheckForUpdatesAsync()
        {
            EnsureTls12();
            var current = GetCurrentAppVersion();
            string apiUrl = string.Format("https://api.github.com/repos/{0}/{1}/releases/latest", _owner, _repo);
            AppLogBus.Emit("UPDATE", "Kiểm tra bản mới tại " + apiUrl);

            try
            {
                using (var http = CreateHttpClient(10))
                {
                    var resp = await http.GetAsync(apiUrl);
                    string body = await resp.Content.ReadAsStringAsync();

                    if (resp.StatusCode == HttpStatusCode.NotFound)
                    {
                        return new UpdateCheckResult
                        {
                            Success = false,
                            CurrentVersion = Normalize3Part(current).ToString(),
                            ErrorMessage = "Không thể đọc bản Release (HTTP 404). Nếu repo GitHub đang để Private, hãy chuyển sang Public hoặc đặt GitHub Token vào file update-token.txt cạnh file .exe."
                        };
                    }

                    if (!resp.IsSuccessStatusCode)
                    {
                        return new UpdateCheckResult
                        {
                            Success = false,
                            CurrentVersion = Normalize3Part(current).ToString(),
                            ErrorMessage = string.Format("GitHub API trả mã lỗi HTTP {0}.", (int)resp.StatusCode)
                        };
                    }

                    var parsed = ParseGitHubReleaseJson(body, current);
                    AppLogBus.Emit("UPDATE", parsed.UpdateAvailable
                        ? string.Format("Có bản mới v{0} (hiện tại v{1})", parsed.LatestVersion, parsed.CurrentVersion)
                        : string.Format("Đang ở bản mới nhất v{0}", parsed.CurrentVersion));
                    return parsed;
                }
            }
            catch (Exception ex)
            {
                AppLogBus.Emit("UPDATE", "Không thể kiểm tra cập nhật: " + ex.Message);
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersion = Normalize3Part(current).ToString(),
                    ErrorMessage = "Lỗi kết nối khi kiểm tra cập nhật: " + ex.Message
                };
            }
        }

        public static bool IsValidWindowsPeFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return false;

            var fi = new FileInfo(filePath);
            if (fi.Length < 4096) return false;

            byte[] header = new byte[2];
            using (var fs = File.OpenRead(filePath))
            {
                if (fs.Read(header, 0, 2) != 2) return false;
            }
            return header[0] == 0x4D && header[1] == 0x5A; // 'M', 'Z'
        }

        public async Task<OperationResult> DownloadAndStageUpdateAsync(
            string downloadUrl,
            Action<int> onProgressPercent = null)
        {
            if (string.IsNullOrWhiteSpace(downloadUrl))
                return OperationResult.Fail("Thiếu đường dẫn tải file cập nhật.");

            EnsureTls12();
            string currentExe = Process.GetCurrentProcess().MainModule.FileName;
            string stagedPath = currentExe + ".new";

            AppLogBus.SetActiveCommand("Đang tải bản cập nhật " + TargetAssetName + "...");
            AppLogBus.Emit("RUNNING", "Download " + downloadUrl);

            try
            {
                using (var http = CreateHttpClient(120))
                using (var resp = await http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead))
                {
                    if (!resp.IsSuccessStatusCode)
                    {
                        return OperationResult.Fail("Tải bản cập nhật thất bại (HTTP " + (int)resp.StatusCode + ").");
                    }

                    long? totalBytes = resp.Content.Headers.ContentLength;
                    using (var input = await resp.Content.ReadAsStreamAsync())
                    using (var output = new FileStream(stagedPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        byte[] buffer = new byte[16384];
                        long downloaded = 0;
                        int lastPct = -1;
                        int read;
                        while ((read = await input.ReadAsync(buffer, 0, buffer.Length)) > 0)
                        {
                            await output.WriteAsync(buffer, 0, read);
                            downloaded += read;
                            if (totalBytes.HasValue && totalBytes.Value > 0 && onProgressPercent != null)
                            {
                                int pct = (int)((downloaded * 100L) / totalBytes.Value);
                                if (pct != lastPct)
                                {
                                    lastPct = pct;
                                    onProgressPercent(pct);
                                }
                            }
                        }
                    }
                }

                if (!IsValidWindowsPeFile(stagedPath))
                {
                    try { File.Delete(stagedPath); } catch { }
                    return OperationResult.Fail("File tải về không phải định dạng thực thi Windows (.exe) hợp lệ (thiếu header MZ).");
                }

                AppLogBus.Emit("DONE", "Đã tải xong bản cập nhật vào " + stagedPath);
                return OperationResult.Ok("Đã tải xong bản cập nhật, chuẩn bị ghi đè và khởi động lại.", stagedPath);
            }
            catch (Exception ex)
            {
                try { if (File.Exists(stagedPath)) File.Delete(stagedPath); } catch { }
                AppLogBus.Emit("CMD-ERR", "Lỗi tải bản cập nhật: " + ex.Message);
                return OperationResult.Fail("Lỗi tải bản cập nhật: " + ex.Message);
            }
            finally
            {
                AppLogBus.SetActiveCommand(string.Empty);
            }
        }

        /// <summary>
        /// The script holds no paths: they arrive as environment variables, which are Unicode, so folders with
        /// Vietnamese names survive. Writing them into a .cmd file would depend on the console code page.
        /// </summary>
        public const string UpdaterScript =
            "@echo off\r\n" +
            ":waitloop\r\n" +
            "tasklist /FI \"PID eq %NKONE_UPD_PID%\" 2>NUL | find /I \"%NKONE_UPD_PID%\" >NUL\r\n" +
            "if not errorlevel 1 (\r\n" +
            "    timeout /t 1 /nobreak >NUL\r\n" +
            "    goto waitloop\r\n" +
            ")\r\n" +
            "move /Y \"%NKONE_UPD_SRC%\" \"%NKONE_UPD_DST%\" >NUL\r\n" +
            "start \"\" \"%NKONE_UPD_DST%\"\r\n" +
            "del \"%~f0\"\r\n";

        public static void SetUpdaterVariables(ProcessStartInfo psi, int pid, string stagedExe, string targetExe)
        {
            psi.EnvironmentVariables["NKONE_UPD_PID"] = pid.ToString();
            psi.EnvironmentVariables["NKONE_UPD_SRC"] = stagedExe;
            psi.EnvironmentVariables["NKONE_UPD_DST"] = targetExe;
        }

        /// <summary>
        /// Spawns a self-deleting helper batch script that waits for the current PID to exit,
        /// atomically overwrites the running .exe with the staged .exe.new, and relaunches the app.
        /// </summary>
        public OperationResult LaunchOverwriteAndRestartHelper(string stagedNewExePath)
        {
            if (!IsValidWindowsPeFile(stagedNewExePath))
                return OperationResult.Fail("File cập nhật tạm không hợp lệ.");

            string currentExe = Process.GetCurrentProcess().MainModule.FileName;
            int currentPid = Process.GetCurrentProcess().Id;
            string scriptPath = Path.Combine(Path.GetTempPath(), "nkone_updater_" + currentPid + ".cmd");

            File.WriteAllText(scriptPath, UpdaterScript, Encoding.ASCII);

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c \"" + scriptPath + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            SetUpdaterVariables(psi, currentPid, stagedNewExePath, currentExe);
            Process.Start(psi);

            return OperationResult.Ok("Đang đóng ứng dụng để ghi đè và khởi động lại phiên bản mới...");
        }

        private static void EnsureTls12()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
            }
        }

        private static HttpClient CreateHttpClient(int timeoutSeconds)
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(timeoutSeconds) };
            http.DefaultRequestHeaders.Add("User-Agent", "NKOnePrinterDoctor/" + Normalize3Part(GetCurrentAppVersion()));
            http.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");

            string token = ReadOptionalGitHubToken();
            if (!string.IsNullOrWhiteSpace(token))
            {
                http.DefaultRequestHeaders.Add("Authorization", "Bearer " + token.Trim());
            }
            return http;
        }

        private static string ReadOptionalGitHubToken()
        {
            string envToken = Environment.GetEnvironmentVariable("NKONE_GH_TOKEN");
            if (!string.IsNullOrWhiteSpace(envToken)) return envToken;

            try
            {
                string tokenFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "update-token.txt");
                if (File.Exists(tokenFile))
                {
                    return File.ReadAllText(tokenFile).Trim();
                }
            }
            catch
            {
            }
            return null;
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            object val;
            return dict.TryGetValue(key, out val) && val != null ? val.ToString() : string.Empty;
        }
    }
}
