using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace LumiSqlFormatter.Services
{
    public class UpdateCheckResult
    {
        public bool Success { get; set; }
        public bool HasUpdate { get; set; }
        public Version CurrentVersion { get; set; }
        public Version LatestVersion { get; set; }
        public string LatestTag { get; set; }
        public string ReleaseName { get; set; }
        public string ReleaseNotes { get; set; }
        public string ReleasePageUrl { get; set; }
        public string VsixDownloadUrl { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class UpdateService
    {
        private const string LatestReleaseApiUrl = "https://api.github.com/repos/nguyenthanhphong0713/LumiSqlFormatter/releases/latest";

        private static readonly Lazy<UpdateService> _instance = new Lazy<UpdateService>(() => new UpdateService());
        public static UpdateService Instance => _instance.Value;

        private UpdateService()
        {
        }

        public Version GetCurrentVersion()
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v ?? new Version(1, 0, 0, 0);
        }

        public string GetCurrentVersionDisplay()
        {
            var v = GetCurrentVersion();
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }

        public async Task<UpdateCheckResult> CheckForUpdatesAsync()
        {
            var current = GetCurrentVersion();
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

                using (var client = new HttpClient())
                {
                    client.Timeout = TimeSpan.FromSeconds(15);
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("LumiSqlFormatter-Updater/1.0");
                    client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

                    var response = await client.GetAsync(LatestReleaseApiUrl);
                    string json = await response.Content.ReadAsStringAsync();

                    if (!response.IsSuccessStatusCode)
                    {
                        return new UpdateCheckResult
                        {
                            Success = false,
                            CurrentVersion = current,
                            ErrorMessage = $"GitHub API trả về HTTP {(int)response.StatusCode}."
                        };
                    }

                    var obj = JObject.Parse(json);
                    string tag = obj["tag_name"]?.ToString() ?? string.Empty;
                    string releaseName = obj["name"]?.ToString() ?? tag;
                    string body = obj["body"]?.ToString() ?? string.Empty;
                    string htmlUrl = obj["html_url"]?.ToString() ?? string.Empty;

                    string cleanTag = tag.Trim().TrimStart('v', 'V');
                    if (!Version.TryParse(cleanTag, out Version latest))
                    {
                        return new UpdateCheckResult
                        {
                            Success = false,
                            CurrentVersion = current,
                            ErrorMessage = $"Không thể phân tích phiên bản từ tag '{tag}'."
                        };
                    }

                    // Normalize 3-part vs 4-part version comparison
                    var normalizedCurrent = new Version(current.Major, current.Minor, Math.Max(0, current.Build));
                    var normalizedLatest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));

                    string vsixUrl = null;
                    if (obj["assets"] is JArray assets)
                    {
                        foreach (var asset in assets)
                        {
                            string assetName = asset["name"]?.ToString() ?? string.Empty;
                            if (assetName.EndsWith(".vsix", StringComparison.OrdinalIgnoreCase))
                            {
                                vsixUrl = asset["browser_download_url"]?.ToString();
                                break;
                            }
                        }
                    }

                    return new UpdateCheckResult
                    {
                        Success = true,
                        HasUpdate = normalizedLatest > normalizedCurrent,
                        CurrentVersion = normalizedCurrent,
                        LatestVersion = normalizedLatest,
                        LatestTag = tag,
                        ReleaseName = releaseName,
                        ReleaseNotes = body,
                        ReleasePageUrl = htmlUrl,
                        VsixDownloadUrl = vsixUrl
                    };
                }
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersion = current,
                    ErrorMessage = ex.Message
                };
            }
        }

        public async Task<string> DownloadAndLaunchUpdaterAsync(UpdateCheckResult update)
        {
            if (update == null || string.IsNullOrEmpty(update.VsixDownloadUrl))
            {
                return "Không tìm thấy link tải file .vsix trong bản phát hành.";
            }

            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

                string tempDir = Path.Combine(Path.GetTempPath(), "LumiSqlFormatter_Update");
                Directory.CreateDirectory(tempDir);

                string vsixPath = Path.Combine(tempDir, "LumiSqlFormatter.vsix");
                using (var client = new HttpClient())
                {
                    client.Timeout = TimeSpan.FromMinutes(2);
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("LumiSqlFormatter-Updater/1.0");
                    byte[] data = await client.GetByteArrayAsync(update.VsixDownloadUrl);
                    File.WriteAllBytes(vsixPath, data);
                }

                string installDir = Path.GetDirectoryName(typeof(UpdateService).Assembly.Location);
                var currentProc = Process.GetCurrentProcess();
                int ssmsPid = currentProc.Id;
                string ssmsExe = null;
                try
                {
                    ssmsExe = currentProc.MainModule?.FileName;
                }
                catch
                {
                    ssmsExe = @"C:\Program Files\Microsoft SQL Server Management Studio 22\Release\Common7\IDE\SSMS.exe";
                }

                string scriptPath = Path.Combine(tempDir, "apply_update.ps1");
                string scriptContent = $@"
$ErrorActionPreference = 'Stop'
$pidToWait = {ssmsPid}
$vsixFile = '{vsixPath.Replace("'", "''")}'
$targetDir = '{installDir.Replace("'", "''")}'
$ssmsExe = '{(ssmsExe ?? string.Empty).Replace("'", "''")}'

Write-Host 'Dang cho SSMS dong de cap nhat Lumi SQL Formatter...' -ForegroundColor Cyan
while (Get-Process -Id $pidToWait -ErrorAction SilentlyContinue) {{
    Start-Sleep -Milliseconds 500
}}
Start-Sleep -Seconds 1

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::OpenRead($vsixFile)
foreach ($entry in $zip.Entries) {{
    if ([string]::IsNullOrWhiteSpace($entry.Name)) {{ continue }}
    $destPath = Join-Path $targetDir $entry.FullName
    $destDir = Split-Path $destPath -Parent
    if (-not (Test-Path $destDir)) {{
        New-Item -ItemType Directory -Path $destDir -Force | Out-Null
    }}
    [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $destPath, $true)
}}
$zip.Dispose()

$caches = Get-ChildItem -Path ""$env:LOCALAPPDATA\Microsoft\SSMS\*\ComponentModelCache"" -Directory -ErrorAction SilentlyContinue
foreach ($c in $caches) {{
    Remove-Item -Path ""$($c.FullName)\*"" -Recurse -Force -ErrorAction SilentlyContinue
}}

if (-not [string]::IsNullOrEmpty($ssmsExe) -and (Test-Path $ssmsExe)) {{
    Start-Process -FilePath $ssmsExe -ArgumentList '/updateconfiguration' -Wait -NoNewWindow
    Start-Process -FilePath $ssmsExe
}}
";
                File.WriteAllText(scriptPath, scriptContent, System.Text.Encoding.UTF8);

                bool needsAdmin = !string.IsNullOrEmpty(installDir) &&
                    installDir.IndexOf("Program Files", StringComparison.OrdinalIgnoreCase) >= 0;

                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\"",
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Normal
                };
                if (needsAdmin)
                {
                    psi.Verb = "runas";
                }

                Process.Start(psi);
                return null; // Success
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }
    }
}
