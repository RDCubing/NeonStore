using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NeonStore.Helper
{
    class Program
    {
        private const string DefaultNeonStorePfn = "3561e06f-2df6-4cef-bc80-74735f278fd2_yqdhsn7yvy3k6";
        private const string LoopbackUrlPrefix = "http://127.0.0.1:28391/neonstore/";

        private static readonly object HttpSysLock = new object();
        private static Mutex _httpSysMutex;
        private static HttpListener _httpSysListener;
        private static Thread _httpSysThread;
        private static readonly ConcurrentQueue<string> _httpUriQueue = new ConcurrentQueue<string>();
        private static readonly AutoResetEvent _httpUriSignal = new AutoResetEvent(false);
        private static Thread _httpWorkerThread;
        private static DateTime _lastAutoSetupAttemptUtc = DateTime.MinValue;

        internal static string ResolveStoredPfnPublic(string neonDir) => ResolveStoredPfn(neonDir, null);
        internal static void RunElevatedExemptionPublic(bool add, string pfn) => RunElevatedExemption(add, pfn);
        internal static void RunElevatedSetupPublic(bool enable, string pfn) => RunElevatedSetup(enable, pfn);

        [STAThread]
        static void Main(string[] args)
        {
            string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            string neonDir = Path.Combine(pictures, "NeonStore");
            Directory.CreateDirectory(neonDir);

            string pfnArg = (args.Length > 1 && !args[1].StartsWith("neonstore-helper://", StringComparison.OrdinalIgnoreCase))
                ? args[1]
                : null;
            string activePfn = ResolveStoredPfn(neonDir, pfnArg);

            bool isAdminSetupCommand = args.Length > 0 &&
                (string.Equals(args[0], "--exempt-add", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(args[0], "--exempt-del", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(args[0], "--setup-on", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(args[0], "--setup-off", StringComparison.OrdinalIgnoreCase));

            if (!isAdminSetupCommand)
            {
                EnsureHttpSysListenerStarted(neonDir, activePfn);
            }

            if (args.Length == 0)
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new SetupForm());
                return;
            }

            if (string.Equals(args[0], "--daemon", StringComparison.OrdinalIgnoreCase))
            {
                RunIpcDaemon(activePfn);
                return;
            }

            if (string.Equals(args[0], "--setup-on", StringComparison.OrdinalIgnoreCase))
            {
                RunCheckNetIsolation("LoopbackExempt -a -n=" + activePfn);
                ConfigureUrlAcl(neonDir, add: true);
                return;
            }

            if (string.Equals(args[0], "--setup-off", StringComparison.OrdinalIgnoreCase))
            {
                ConfigureUrlAcl(neonDir, add: false);
                RunCheckNetIsolation("LoopbackExempt -d -n=" + activePfn);
                return;
            }

            if (string.Equals(args[0], "--exempt-add", StringComparison.OrdinalIgnoreCase))
            {
                RunCheckNetIsolation("LoopbackExempt -a -n=" + activePfn);
                return;
            }

            if (string.Equals(args[0], "--exempt-del", StringComparison.OrdinalIgnoreCase))
            {
                RunCheckNetIsolation("LoopbackExempt -d -n=" + activePfn);
                return;
            }

            MainAsync(args[0]).GetAwaiter().GetResult();
        }

        private static void RunCheckNetIsolation(string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "CheckNetIsolation.exe",
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using (var proc = Process.Start(psi))
                {
                    if (proc != null)
                        proc.WaitForExit(10000);
                }
            }
            catch { }
        }

        private static bool IsLoopbackExemptPresent(string pfn)
        {
            if (string.IsNullOrWhiteSpace(pfn))
                return false;

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "CheckNetIsolation.exe",
                    Arguments = "LoopbackExempt -s",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using (var proc = Process.Start(psi))
                {
                    if (proc == null)
                        return false;

                    string output = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(10000);
                    return output.IndexOf(pfn.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool IsUrlAclPresent()
        {
            string stdOut, stdErr;
            int exitCode = RunNetshHttp(
                string.Format("http show urlacl url={0}", LoopbackUrlPrefix),
                out stdOut,
                out stdErr);

            return exitCode == 0 &&
                   stdOut.IndexOf(LoopbackUrlPrefix, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void EnsureDaemonNetworkAccess(string neonDir, string activePfn, bool forceElevate = false)
        {
            bool hasExempt = IsLoopbackExemptPresent(activePfn);
            bool hasAcl = IsUrlAclPresent();

            if (!forceElevate && hasExempt && hasAcl && _httpSysListener != null && _httpSysListener.IsListening)
                return;

            if (!hasExempt || !hasAcl || forceElevate)
            {
                if ((DateTime.UtcNow - _lastAutoSetupAttemptUtc) < TimeSpan.FromSeconds(15))
                    return;

                _lastAutoSetupAttemptUtc = DateTime.UtcNow;

                try
                {
                    RunElevatedSetup(true, activePfn);
                }
                catch (Win32Exception)
                {
                    return;
                }
                catch { }
            }

            EnsureHttpSysListenerStarted(neonDir, activePfn);
        }

        private static string GetClientAccountPrincipal()
        {
            string domain = Environment.UserDomainName;
            string user = Environment.UserName;

            if (string.IsNullOrWhiteSpace(domain))
                domain = Environment.MachineName;

            if (string.IsNullOrWhiteSpace(user))
                return "BUILTIN\\Users";

            return domain + "\\" + user;
        }

        private static void ConfigureUrlAcl(string neonDir, bool add)
        {
            string errPath = Path.Combine(neonDir, "daemon_net.err");

            string delOut, delErr;
            RunNetshHttp(string.Format("http delete urlacl url={0}", LoopbackUrlPrefix), out delOut, out delErr);

            if (!add)
                return;

            string principal = GetClientAccountPrincipal();
            string addOut, addErr;
            int exitCode = RunNetshHttp(
                string.Format("http add urlacl url={0} user=\"{1}\"", LoopbackUrlPrefix, principal),
                out addOut,
                out addErr);

            if (exitCode != 0 && !string.Equals(principal, "Everyone", StringComparison.OrdinalIgnoreCase))
            {
                string fbOut, fbErr;
                exitCode = RunNetshHttp(
                    string.Format("http add urlacl url={0} user=Everyone", LoopbackUrlPrefix),
                    out fbOut,
                    out fbErr);

                if (exitCode != 0)
                {
                    WriteNetshError(errPath, principal, exitCode, fbOut, fbErr);
                }
            }
            else if (exitCode != 0)
            {
                WriteNetshError(errPath, principal, exitCode, addOut, addErr);
            }
        }

        private static int RunNetshHttp(string arguments, out string stdOut, out string stdErr)
        {
            stdOut = string.Empty;
            stdErr = string.Empty;

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "netsh.exe",
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using (var proc = Process.Start(psi))
                {
                    if (proc == null)
                        return -1;

                    stdOut = proc.StandardOutput.ReadToEnd();
                    stdErr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit(10000);
                    return proc.ExitCode;
                }
            }
            catch (Exception ex)
            {
                stdErr = ex.Message;
                return -1;
            }
        }

        private static void WriteNetshError(string errPath, string principal, int exitCode, string stdOut, string stdErr)
        {
            try
            {
                string entry = string.Format(
                    "[{0:O}] stage=netsh_urlacl principal={1} ExitCode={2} Out={3} Err={4}{5}",
                    DateTime.UtcNow,
                    principal,
                    exitCode,
                    (stdOut ?? string.Empty).Trim(),
                    (stdErr ?? string.Empty).Trim(),
                    Environment.NewLine);

                using (var fs = new FileStream(errPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                using (var sw = new StreamWriter(fs, Encoding.UTF8))
                {
                    sw.Write(entry);
                }
            }
            catch { }
        }

        private static void RunElevatedExemption(bool add, string pfn)
        {
            string exePath = Assembly.GetExecutingAssembly().Location;
            string flag = add ? "--exempt-add" : "--exempt-del";
            string targetPfn = string.IsNullOrWhiteSpace(pfn) ? DefaultNeonStorePfn : pfn.Trim();

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = string.Format("{0} \"{1}\"", flag, targetPfn),
                UseShellExecute = true,
                Verb = "runas"
            };

            using (var proc = Process.Start(psi))
            {
                if (proc != null)
                    proc.WaitForExit();
            }
        }

        private static void RunElevatedSetup(bool enable, string pfn)
        {
            string exePath = Assembly.GetExecutingAssembly().Location;
            string flag = enable ? "--setup-on" : "--setup-off";
            string targetPfn = string.IsNullOrWhiteSpace(pfn) ? DefaultNeonStorePfn : pfn.Trim();

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = string.Format("{0} \"{1}\"", flag, targetPfn),
                UseShellExecute = true,
                Verb = "runas"
            };

            using (var proc = Process.Start(psi))
            {
                if (proc != null)
                    proc.WaitForExit();
            }
        }

        private static string ResolveStoredPfn(string neonDir, string pfnOverride)
        {
            string pfnPath = Path.Combine(neonDir, "daemon.pfn");
            string pfn = pfnOverride;

            if (!string.IsNullOrWhiteSpace(pfn))
            {
                try { File.WriteAllText(pfnPath, pfn.Trim()); } catch { }
                return pfn.Trim();
            }

            if (File.Exists(pfnPath))
            {
                try
                {
                    string saved = File.ReadAllText(pfnPath).Trim();
                    if (!string.IsNullOrWhiteSpace(saved))
                        return saved;
                }
                catch { }
            }

            return DefaultNeonStorePfn;
        }

        private static void EnsureHttpSysListenerStarted(string neonDir, string activePfn)
        {
            lock (HttpSysLock)
            {
                if (_httpSysListener != null && _httpSysListener.IsListening)
                    return;

                string errPath = Path.Combine(neonDir, "daemon_net.err");

                bool createdNew = false;
                try
                {
                    _httpSysMutex = new Mutex(true, @"Global\NeonStore.Helper.HttpSys", out createdNew);
                    if (!createdNew)
                        return;
                }
                catch
                {
                    // Fall back to attempting HttpListener.Start() if named mutex creation is restricted
                }

                if (_httpWorkerThread == null)
                {
                    var gate = new object();
                    _httpWorkerThread = new Thread(() =>
                    {
                        while (true)
                        {
                            string syntheticUri;
                            if (!_httpUriQueue.TryDequeue(out syntheticUri))
                            {
                                _httpUriSignal.WaitOne(1000);
                                continue;
                            }

                            lock (gate)
                            {
                                try { MainAsync(syntheticUri).GetAwaiter().GetResult(); }
                                catch { }
                            }
                        }
                    });
                    _httpWorkerThread.IsBackground = true;
                    _httpWorkerThread.Start();
                }

                var listener = new HttpListener();
                listener.Prefixes.Add(LoopbackUrlPrefix);

                try
                {
                    listener.Start();
                    DeleteErrorLogQuietly(errPath);
                    _httpSysListener = listener;
                }
                catch (HttpListenerException ex)
                {
                    WriteDaemonNetError(errPath, "Start()", ex);
                    ReleaseHttpSysMutex();
                    return;
                }
                catch (Exception ex)
                {
                    WriteDaemonNetError(errPath, "Start(General)", ex);
                    ReleaseHttpSysMutex();
                    return;
                }

                _httpSysThread = new Thread(() =>
                {
                    while (listener.IsListening)
                    {
                        HttpListenerContext ctx = null;
                        try
                        {
                            ctx = listener.GetContext();
                            string path = ctx.Request.Url.AbsolutePath.ToLowerInvariant();

                            if (path.EndsWith("/health"))
                            {
                                WriteHttpJson(ctx.Response, 200, "{\"ok\":true}");
                                continue;
                            }

                            if (ctx.Request.HttpMethod == "POST" && path.EndsWith("/dispatch"))
                            {
                                string body;
                                using (var sr = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding ?? Encoding.UTF8))
                                {
                                    body = sr.ReadToEnd();
                                }

                                string pfn = ExtractJsonString(body, "pfn");
                                if (!string.IsNullOrWhiteSpace(pfn))
                                {
                                    ResolveStoredPfn(neonDir, pfn);
                                }

                                string action = ExtractJsonString(body, "action") ?? string.Empty;
                                string taskId = ExtractJsonString(body, "taskId") ?? string.Empty;
                                string pkgPath = ExtractJsonString(body, "path") ?? string.Empty;
                                string pkgName = ExtractJsonString(body, "pkg") ?? string.Empty;
                                string family = ExtractJsonString(body, "family") ?? string.Empty;
                                string aumid = ExtractJsonString(body, "aumid") ?? string.Empty;
                                bool force = string.Equals(ExtractJsonString(body, "force"), "true", StringComparison.OrdinalIgnoreCase);

                                string syntheticUri = BuildSyntheticUri(action, taskId, pkgPath, pkgName, family, aumid, force);
                                if (!string.IsNullOrEmpty(syntheticUri))
                                {
                                    _httpUriQueue.Enqueue(syntheticUri);
                                    _httpUriSignal.Set();
                                    WriteHttpJson(ctx.Response, 202, "{\"queued\":true}");
                                }
                                else
                                {
                                    WriteHttpJson(ctx.Response, 400, "{\"queued\":false}");
                                }
                                continue;
                            }

                            WriteHttpJson(ctx.Response, 404, "{\"error\":\"not_found\"}");
                        }
                        catch (HttpListenerException ex)
                        {
                            WriteDaemonNetError(errPath, "GetContext/Response", ex);
                            try { if (ctx != null) ctx.Response.Abort(); } catch { }
                        }
                        catch (Exception ex)
                        {
                            WriteDaemonNetError(errPath, "Loop(General)", ex);
                            try { if (ctx != null) ctx.Response.Abort(); } catch { }
                        }
                    }
                });
                _httpSysThread.IsBackground = true;
                _httpSysThread.Start();
            }
        }

        private static void ReleaseHttpSysMutex()
        {
            try
            {
                if (_httpSysMutex != null)
                {
                    _httpSysMutex.ReleaseMutex();
                    _httpSysMutex.Dispose();
                    _httpSysMutex = null;
                }
            }
            catch { }
        }

        private static void RunIpcDaemon(string pfnArg)
        {
            bool createdNew;
            using (var mutex = new Mutex(true, @"Local\NeonStore.Helper.Daemon", out createdNew))
            {
                if (!createdNew)
                    return;

                string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                string neonDir = Path.Combine(pictures, "NeonStore");
                Directory.CreateDirectory(neonDir);

                string activePfn = ResolveStoredPfn(neonDir, pfnArg);
                string heartbeatPath = Path.Combine(neonDir, "helper.alive");

                EnsureDaemonNetworkAccess(neonDir, activePfn);

                var queue = new ConcurrentQueue<string>();
                var signal = new AutoResetEvent(false);
                var gate = new object();

                var worker = new Thread(() =>
                {
                    while (true)
                    {
                        string syntheticUri;
                        if (!queue.TryDequeue(out syntheticUri))
                        {
                            signal.WaitOne(1000);
                            continue;
                        }

                        lock (gate)
                        {
                            try { MainAsync(syntheticUri).GetAwaiter().GetResult(); }
                            catch { }
                        }
                    }
                });
                worker.IsBackground = true;
                worker.Start();

                StartLoopbackServer(neonDir, activePfn, (syntheticUri) =>
                {
                    queue.Enqueue(syntheticUri);
                    signal.Set();
                });

                while (true)
                {
                    try
                    {
                        File.WriteAllText(heartbeatPath, DateTime.UtcNow.ToString("O"));
                    }
                    catch { }

                    EnsureDaemonNetworkAccess(neonDir, activePfn);
                    Thread.Sleep(3000);
                }
            }
        }

        private static void StartLoopbackServer(string neonDir, string activePfn, Action<string> enqueueUri)
        {
            // Kept for compatibility; EnsureHttpSysListenerStarted now owns the 127.0.0.1:28391 listener.
            EnsureHttpSysListenerStarted(neonDir, activePfn);
        }

        private static void WriteDaemonNetError(string errPath, string stage, Exception ex)
        {
            try
            {
                string dir = Path.GetDirectoryName(errPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var httpEx = ex as HttpListenerException;
                var win32Ex = ex as Win32Exception;

                int errorCode = httpEx != null ? httpEx.ErrorCode : (win32Ex != null ? win32Ex.NativeErrorCode : 0);
                int nativeCode = win32Ex != null ? win32Ex.NativeErrorCode : errorCode;

                string entry = string.Format(
                    "[{0:O}] stage={1} type={2} ErrorCode={3} NativeErrorCode={4} HResult=0x{5:X8} Message={6}{7}",
                    DateTime.UtcNow,
                    stage,
                    ex.GetType().Name,
                    errorCode,
                    nativeCode,
                    ex.HResult,
                    ex.Message,
                    Environment.NewLine);

                using (var fs = new FileStream(errPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                using (var sw = new StreamWriter(fs, Encoding.UTF8))
                {
                    sw.Write(entry);
                }
            }
            catch { }
        }

        private static void DeleteErrorLogQuietly(string errPath)
        {
            try
            {
                if (File.Exists(errPath))
                    File.Delete(errPath);
            }
            catch { }
        }

        private static void WriteHttpJson(HttpListenerResponse resp, int statusCode, string json)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            resp.StatusCode = statusCode;
            resp.ContentType = "application/json";
            resp.ContentLength64 = bytes.Length;
            using (var outStream = resp.OutputStream)
            {
                outStream.Write(bytes, 0, bytes.Length);
            }
        }

        private static string BuildSyntheticUri(
            string action,
            string taskId,
            string pkgPath,
            string pkgName,
            string family,
            string aumid,
            bool force)
        {
            action = action.ToLowerInvariant();
            if (action == "inventory")
                return string.Format("neonstore-helper://inventory?taskId={0}", Uri.EscapeDataString(taskId));

            if (action == "uninstall")
                return string.Format("neonstore-helper://uninstall?pkg={0}&taskId={1}",
                    Uri.EscapeDataString(pkgName), Uri.EscapeDataString(taskId));

            if (action == "launch")
                return string.Format("neonstore-helper://launch?family={0}&aumid={1}&taskId={2}",
                    Uri.EscapeDataString(family), Uri.EscapeDataString(aumid), Uri.EscapeDataString(taskId));

            if (action == "install" || action == "update" || action == "force")
                return string.Format("neonstore-helper://{0}?path={1}&taskId={2}{3}",
                    action,
                    Uri.EscapeDataString(pkgPath),
                    Uri.EscapeDataString(taskId),
                    force ? "&force=true" : string.Empty);

            return null;
        }

        private static string ExtractJsonString(string json, string key)
        {
            string pattern = "\"" + key + "\"";
            int idx = json.IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;

            int colon = json.IndexOf(':', idx + pattern.Length);
            if (colon < 0) return null;

            int firstQuote = json.IndexOf('"', colon + 1);
            if (firstQuote < 0) return null;

            var sb = new StringBuilder();
            for (int i = firstQuote + 1; i < json.Length; i++)
            {
                char c = json[i];
                if (c == '\\' && i + 1 < json.Length)
                {
                    char next = json[++i];
                    switch (next)
                    {
                        case '\\': sb.Append('\\'); break;
                        case '"': sb.Append('"'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        default: sb.Append(next); break;
                    }
                }
                else if (c == '"')
                {
                    return sb.ToString();
                }
                else
                {
                    sb.Append(c);
                }
            }

            return null;
        }

        static async Task MainAsync(string rawUri)
        {
            string statusFilePath = null;

            try
            {
                Uri uri = new Uri(rawUri);

                string packagePath = GetQueryValue(rawUri, "path");
                string taskId = GetQueryValue(rawUri, "taskId");
                string actionStr = uri.Host.ToLowerInvariant();

                if (!string.IsNullOrEmpty(taskId))
                {
                    string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                    statusFilePath = Path.Combine(pictures, "NeonStore", string.Format("status_{0}.txt", taskId));
                }

                if (actionStr == "daemon")
                {
                    string pfn = GetQueryValue(rawUri, "pfn");
                    string exePath = Assembly.GetExecutingAssembly().Location;
                    var psi = new ProcessStartInfo
                    {
                        FileName = exePath,
                        Arguments = string.IsNullOrWhiteSpace(pfn)
                            ? "--daemon"
                            : string.Format("--daemon \"{0}\"", pfn),
                        UseShellExecute = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    };

                    try { Process.Start(psi); } catch { }
                    return;
                }

                if (actionStr == "inventory")
                {
                    string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                    string neonDir = Path.Combine(pictures, "NeonStore");
                    if (!Directory.Exists(neonDir))
                        Directory.CreateDirectory(neonDir);

                    string inventoryPath = !string.IsNullOrEmpty(taskId)
                        ? Path.Combine(neonDir, string.Format("inventory_{0}.json", taskId))
                        : Path.Combine(neonDir, "inventory.json");

                    WriteStatus(statusFilePath, 20, "Scanning installed packages...");
                    string json = PackageInstaller.ExportInventoryJson();

                    using (var fs = new FileStream(inventoryPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                    using (var sw = new StreamWriter(fs))
                    {
                        sw.Write(json);
                        sw.Flush();
                    }

                    WriteStatus(statusFilePath, 100, "Inventory ready", isComplete: true);
                    return;
                }

                if (actionStr == "trust")
                {
                    if (string.IsNullOrEmpty(packagePath) || !File.Exists(packagePath))
                        return;

                    CertificateManager.TrustPackageCertificate(packagePath);
                    return;
                }

                if (actionStr == "uninstall")
                {
                    string pkgFullName = GetQueryValue(rawUri, "pkg");
                    if (string.IsNullOrEmpty(pkgFullName))
                    {
                        WriteStatus(statusFilePath, 0, "Error: Package full name is missing.", isComplete: true, isError: true);
                        return;
                    }

                    WriteStatus(statusFilePath, 15, "Uninstalling app...");
                    await PackageInstaller.UninstallAsync(pkgFullName, (pct) =>
                    {
                        int uiPct = 15 + (int)(pct * 0.80);
                        WriteStatus(statusFilePath, uiPct, string.Format("Uninstalling ({0}%)...", pct));
                    });

                    WriteStatus(statusFilePath, 100, "Uninstall complete!", isComplete: true);
                    return;
                }

                if (actionStr == "launch")
                {
                    string familyName = GetQueryValue(rawUri, "family");
                    string aumid = GetQueryValue(rawUri, "aumid");

                    if (string.IsNullOrEmpty(aumid) && string.IsNullOrEmpty(familyName))
                    {
                        WriteStatus(statusFilePath, 0, "Error: Package family name or AUMID is missing.", isComplete: true, isError: true);
                        return;
                    }

                    WriteStatus(statusFilePath, 20, "Launching app...");
                    string launchError;
                    bool launched = PackageInstaller.LaunchApp(familyName, aumid, out launchError);

                    if (launched)
                        WriteStatus(statusFilePath, 100, "Launched!", isComplete: true);
                    else
                        WriteStatus(statusFilePath, 0, "Failed: " + (launchError ?? "Could not activate app."), isComplete: true, isError: true);

                    return;
                }

                if (string.IsNullOrEmpty(packagePath) || !File.Exists(packagePath))
                {
                    WriteStatus(statusFilePath, 0, "Error: AppX package file not found.", isComplete: true, isError: true);
                    return;
                }

                SideloadAction action = SideloadAction.Install;
                if (actionStr == "force" || rawUri.IndexOf("force=true", StringComparison.OrdinalIgnoreCase) >= 0)
                    action = SideloadAction.ForceUpdate;
                else if (actionStr == "update")
                    action = SideloadAction.Update;

                WriteStatus(statusFilePath, 10, "Checking application certificate...");
                var certReport = CertificateManager.InspectPackageCertificate(packagePath);

                string certStatusMsg = string.IsNullOrWhiteSpace(certReport.Summary)
                    ? "Certificate check complete."
                    : "Cert check: " + certReport.Summary;
                WriteStatus(statusFilePath, 15, certStatusMsg);

                bool isTrusted = CertificateManager.IsCertificateTrusted(packagePath);
                if (!isTrusted || (!certReport.IsInLocalMachineRoot && !certReport.ChainValid))
                {
                    WriteStatus(statusFilePath, 18, "Requesting permission to trust certificate...");

                    string exePath = Assembly.GetExecutingAssembly().Location;
                    string trustUri = string.Format("neonstore-helper://trust?path={0}", Uri.EscapeDataString(packagePath));

                    var psi = new ProcessStartInfo
                    {
                        FileName = exePath,
                        Arguments = string.Format("\"{0}\"", trustUri),
                        UseShellExecute = true,
                        Verb = "runas"
                    };

                    try
                    {
                        using (var proc = Process.Start(psi))
                        {
                            if (proc != null)
                                proc.WaitForExit();
                        }
                    }
                    catch (Win32Exception)
                    {
                        WriteStatus(statusFilePath, 0, "Cancelled: Administrator permission is required to trust the certificate.", isComplete: true, isError: true);
                        return;
                    }

                    certReport = CertificateManager.InspectPackageCertificate(packagePath);
                    isTrusted = CertificateManager.IsCertificateTrusted(packagePath);

                    if (!isTrusted && !certReport.IsInLocalMachineRoot)
                    {
                        WriteStatus(statusFilePath, 0, "Failed: Certificate could not be trusted (" + certReport.Summary + ").", isComplete: true, isError: true);
                        return;
                    }
                }

                WriteStatus(statusFilePath, 25, string.Format("Starting {0}...", action));
                await PackageInstaller.ExecuteAsync(packagePath, action, (pct) =>
                {
                    int uiPct = 25 + (int)(pct * 0.70);
                    WriteStatus(statusFilePath, uiPct, string.Format("Installing ({0}%)...", pct));
                });

                WriteStatus(statusFilePath, 100, "Installation complete!", isComplete: true);
            }
            catch (Exception ex)
            {
                WriteStatus(statusFilePath, 0, "Failed: " + ex.Message, isComplete: true, isError: true);
            }
        }

        private static void WriteStatus(string path, int percent, string message, bool isComplete = false, bool isError = false)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string payload = string.Format("{0}|{1}|{2}|{3}", percent, message, isComplete, isError);

                using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                using (var sw = new StreamWriter(fs))
                {
                    sw.Write(payload);
                    sw.Flush();
                }
            }
            catch { }
        }

        private static string GetQueryValue(string uriString, string key)
        {
            string marker = key + "=";
            int idx = uriString.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx == -1) return null;

            string val = uriString.Substring(idx + marker.Length);
            int amp = val.IndexOf('&');
            if (amp != -1) val = val.Substring(0, amp);

            return Uri.UnescapeDataString(val);
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly Label _statusLabel;
        private readonly Button _turnOnButton;
        private readonly Button _turnOffButton;

        public SetupForm()
        {
            Text = "NeonStore Helper Setup";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(360, 170);
            Font = new Font("Segoe UI", 9.5f);

            var titleLabel = new Label
            {
                Text = "NeonStore Helper Setup",
                Font = new Font("Segoe UI", 14f, FontStyle.Regular),
                AutoSize = true,
                Location = new Point(20, 18)
            };

            _statusLabel = new Label
            {
                AutoSize = false,
                Size = new Size(320, 40),
                Location = new Point(22, 54)
            };

            _turnOnButton = new Button
            {
                Text = "Turn On",
                Size = new Size(100, 32),
                Location = new Point(22, 112)
            };
            _turnOnButton.Click += (s, e) =>
            {
                try
                {
                    ProtocolRegistrar.EnsureRegistered();
                    string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                    string pfn = Program.ResolveStoredPfnPublic(Path.Combine(pictures, "NeonStore"));
                    Program.RunElevatedSetupPublic(true, pfn);
                    RefreshStatus();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };

            _turnOffButton = new Button
            {
                Text = "Turn Off",
                Size = new Size(100, 32),
                Location = new Point(132, 112)
            };
            _turnOffButton.Click += (s, e) =>
            {
                try
                {
                    ProtocolRegistrar.Unregister();
                    string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                    string pfn = Program.ResolveStoredPfnPublic(Path.Combine(pictures, "NeonStore"));
                    Program.RunElevatedSetupPublic(false, pfn);
                    RefreshStatus();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };

            var closeButton = new Button
            {
                Text = "Close",
                Size = new Size(90, 32),
                Location = new Point(250, 112)
            };
            closeButton.Click += (s, e) => Close();

            Controls.Add(titleLabel);
            Controls.Add(_statusLabel);
            Controls.Add(_turnOnButton);
            Controls.Add(_turnOffButton);
            Controls.Add(closeButton);

            RefreshStatus();
        }

        private void RefreshStatus()
        {
            bool registered = ProtocolRegistrar.IsRegistered();

            if (registered)
            {
                _statusLabel.Text = "Status: ON — neonstore-helper:// protocol is registered.";
                _turnOnButton.Enabled = false;
                _turnOffButton.Enabled = true;
            }
            else
            {
                _statusLabel.Text = "Status: OFF — neonstore-helper:// protocol is not registered.";
                _turnOnButton.Enabled = true;
                _turnOffButton.Enabled = false;
            }
        }
    }
}