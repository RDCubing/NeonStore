using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Windows.Foundation;
using Windows.Management.Deployment;

namespace NeonStore.Helper
{
    public enum SideloadAction
    {
        Install,
        Update,
        ForceUpdate
    }

    public static class PackageInstaller
    {
        private enum ActivateOptions
        {
            None = 0x00000000,
            DesignMode = 0x00000001,
            NoErrorUI = 0x00000002,
            NoSplashScreen = 0x00000004
        }

        [ComImport]
        [Guid("2e941141-7f97-4756-ba1d-9decde894a3d")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IApplicationActivationManager
        {
            IntPtr ActivateApplication(
                [MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
                [MarshalAs(UnmanagedType.LPWStr)] string arguments,
                ActivateOptions options,
                out uint processId);
        }

        [DllImport("ole32.dll", ExactSpelling = true)]
        private static extern int CoCreateInstance(
            [In] ref Guid rclsid,
            [MarshalAs(UnmanagedType.IUnknown)] object pUnkOuter,
            uint dwClsContext,
            [In] ref Guid riid,
            [MarshalAs(UnmanagedType.IUnknown)] out object ppv);

        private const uint CLSCTX_INPROC_SERVER = 0x1;
        private const uint CLSCTX_LOCAL_SERVER = 0x4;
        private const uint CLSCTX_ALL = CLSCTX_INPROC_SERVER | CLSCTX_LOCAL_SERVER;
        private const int REGDB_E_CLASSNOTREG = unchecked((int)0x80040154);

        private static readonly Guid CLSID_ApplicationActivationManager =
            new Guid("45BA94FF-0742-403E-8250-2E946C8E89A3");

        private static readonly Guid IID_IApplicationActivationManager =
            new Guid("2e941141-7f97-4756-ba1d-9decde894a3d");

        public static async Task ExecuteAsync(
            string packagePath,
            SideloadAction action,
            Action<int> onProgress = null)
        {
            if (!File.Exists(packagePath))
                throw new FileNotFoundException("AppX file not found.", packagePath);

            Uri packageUri = new Uri(packagePath);
            PackageManager packageManager = new PackageManager();
            IAsyncOperationWithProgress<DeploymentResult, DeploymentProgress> deploymentOp;

            switch (action)
            {
                case SideloadAction.ForceUpdate:
                    deploymentOp = packageManager.UpdatePackageAsync(
                        packageUri,
                        null,
                        DeploymentOptions.ForceApplicationShutdown);
                    break;

                case SideloadAction.Update:
                    deploymentOp = packageManager.UpdatePackageAsync(
                        packageUri,
                        null,
                        DeploymentOptions.None);
                    break;

                case SideloadAction.Install:
                default:
                    deploymentOp = packageManager.AddPackageAsync(
                        packageUri,
                        null,
                        DeploymentOptions.None);
                    break;
            }

            deploymentOp.Progress = (op, progress) =>
            {
                if (progress.state == DeploymentProgressState.Processing)
                {
                    if (onProgress != null)
                        onProgress((int)progress.percentage);
                }
            };

            await deploymentOp;

            if (deploymentOp.Status == AsyncStatus.Error)
            {
                DeploymentResult result = deploymentOp.GetResults();
                uint hresult = (uint)deploymentOp.ErrorCode.HResult;
                string errorText = result != null ? (result.ErrorText ?? string.Empty) : string.Empty;

                if ((action == SideloadAction.Update || action == SideloadAction.ForceUpdate) &&
                    errorText.IndexOf("previous version is not installed", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    await ExecuteAsync(packagePath, SideloadAction.Install, onProgress);
                    return;
                }

                if (hresult == 0x80073CFB)
                {
                    throw new Exception(
                        "Package/bundle conflict (0x80073CFB): A matching or conflicting version/bundle is already installed. Uninstall or use Force Update.");
                }

                if (hresult == 0x80073CF3)
                {
                    bool looksLikeDependencyOrBundle =
                        errorText.IndexOf("dependency", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        errorText.IndexOf("VCLibs", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        errorText.IndexOf("framework", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        errorText.IndexOf("bundle", StringComparison.OrdinalIgnoreCase) >= 0;

                    if (looksLikeDependencyOrBundle)
                    {
                        throw new Exception(
                            "Deployment failed (0x80073CF3): Missing framework/VCLibs dependency or .appxbundle vs standalone .appx conflict. " +
                            errorText);
                    }

                    if (action == SideloadAction.Update)
                    {
                        throw new Exception(
                            "Deployment failed (0x80073CF3): App may be running or blocked by a package/dependency conflict. Try Force Update. " +
                            errorText);
                    }
                }

                throw new Exception(string.Format("Deployment failed (0x{0:X}): {1}", hresult, errorText));
            }
        }

        public static string ExportInventoryJson()
        {
            var pm = new PackageManager();
            var packages = pm.FindPackagesForUser(string.Empty);

            var sb = new StringBuilder();
            sb.Append('[');

            bool first = true;
            foreach (var pkg in packages)
            {
                try
                {
                    if (pkg.IsFramework || pkg.IsResourcePackage || pkg.IsBundle)
                        continue;

                    string name = pkg.Id != null ? pkg.Id.Name : string.Empty;
                    if (string.IsNullOrEmpty(name) ||
                        name.StartsWith("Microsoft.VCLibs", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("Microsoft.NET.", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("Microsoft.UI.Xaml", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string familyName = pkg.Id != null ? pkg.Id.FamilyName : string.Empty;
                    string fullName = pkg.Id != null ? pkg.Id.FullName : string.Empty;
                    var v = pkg.Id.Version;
                    string version = string.Format("{0}.{1}.{2}.{3}", v.Major, v.Minor, v.Build, v.Revision);

                    if (!first) sb.Append(',');
                    first = false;

                    sb.Append('{');
                    sb.Append("\"name\":\"").Append(EscapeJson(name)).Append("\",");
                    sb.Append("\"familyName\":\"").Append(EscapeJson(familyName)).Append("\",");
                    sb.Append("\"fullName\":\"").Append(EscapeJson(fullName)).Append("\",");
                    sb.Append("\"version\":\"").Append(EscapeJson(version)).Append("\"");
                    sb.Append('}');
                }
                catch
                {
                    // Skip inaccessible system packages
                }
            }

            sb.Append(']');
            return sb.ToString();
        }

        public static async Task UninstallAsync(string packageFullName, Action<int> onProgress = null)
        {
            var pm = new PackageManager();
            var deploymentOp = pm.RemovePackageAsync(packageFullName);

            var tcs = new TaskCompletionSource<bool>();
            deploymentOp.Progress = (op, info) =>
            {
                if (onProgress != null)
                    onProgress((int)info.percentage);
            };
            deploymentOp.Completed = (op, status) =>
            {
                tcs.SetResult(true);
            };

            await tcs.Task;

            if (deploymentOp.Status == AsyncStatus.Error)
            {
                DeploymentResult result = deploymentOp.GetResults();
                uint hresult = (uint)deploymentOp.ErrorCode.HResult;
                string errorText = result != null ? (result.ErrorText ?? string.Empty) : string.Empty;
                throw new Exception(string.Format("Uninstall failed (0x{0:X}): {1}", hresult, errorText));
            }
        }

        private static string EscapeJson(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n");
        }

        public static bool LaunchApp(string packageFamilyName, string aumid = null)
        {
            string errorMessage;
            return LaunchApp(packageFamilyName, aumid, out errorMessage);
        }

        public static bool LaunchApp(string packageFamilyName, string aumid, out string errorMessage)
        {
            errorMessage = null;

            try
            {
                string targetAumid = aumid;

                if (string.IsNullOrWhiteSpace(targetAumid))
                {
                    if (string.IsNullOrWhiteSpace(packageFamilyName))
                    {
                        errorMessage = "Missing package family name.";
                        return false;
                    }

                    targetAumid = ResolveAumidFromFamilyName(packageFamilyName);
                }

                if (string.IsNullOrWhiteSpace(targetAumid))
                {
                    errorMessage = "Could not resolve AppUserModelId from installed package.";
                    return false;
                }

                Guid clsid = CLSID_ApplicationActivationManager;
                Guid iid = IID_IApplicationActivationManager;
                object comObj;
                int hr = CoCreateInstance(ref clsid, null, CLSCTX_ALL, ref iid, out comObj);

                if (hr == 0 && comObj != null)
                {
                    var activator = (IApplicationActivationManager)comObj;
                    uint pid;
                    IntPtr actHr = activator.ActivateApplication(
                        targetAumid,
                        null,
                        ActivateOptions.None,
                        out pid);

                    int actCode = actHr.ToInt32();
                    if (actCode == 0)
                        return true;

                    errorMessage = string.Format("ActivateApplication failed (0x{0:X8}).", actCode);
                }

                if (hr == REGDB_E_CLASSNOTREG || comObj == null)
                {
                    string shellError;
                    if (TryLaunchViaShellAppsFolder(targetAumid, out shellError))
                    {
                        errorMessage = null;
                        return true;
                    }

                    errorMessage = string.Format(
                        "COM class not registered (0x80040154); shell fallback failed: {0}",
                        shellError ?? "unknown error");
                    return false;
                }

                return false;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        private static bool TryLaunchViaShellAppsFolder(string aumid, out string errorMessage)
        {
            errorMessage = null;

            try
            {
                Type shellType = Type.GetTypeFromProgID("Shell.Application");
                if (shellType == null)
                {
                    errorMessage = "Shell.Application ProgID unavailable.";
                    return false;
                }

                object shell = Activator.CreateInstance(shellType);
                object folder = shellType.InvokeMember(
                    "NameSpace",
                    BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { "shell:AppsFolder" });

                if (folder == null)
                {
                    errorMessage = "Could not open shell:AppsFolder.";
                    return false;
                }

                object item = folder.GetType().InvokeMember(
                    "ParseName",
                    BindingFlags.InvokeMethod,
                    null,
                    folder,
                    new object[] { aumid });

                if (item == null)
                {
                    errorMessage = "App entry not found in AppsFolder: " + aumid;
                    return false;
                }

                item.GetType().InvokeMember(
                    "InvokeVerb",
                    BindingFlags.InvokeMethod,
                    null,
                    item,
                    new object[] { "open" });

                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        private static string ResolveAumidFromFamilyName(string packageFamilyName)
        {
            var pm = new PackageManager();
            var pkg = pm.FindPackagesForUser(string.Empty)
                .FirstOrDefault(p => string.Equals(p.Id.FamilyName, packageFamilyName, StringComparison.OrdinalIgnoreCase));

            if (pkg == null)
                return null;

            string appId = "App";

            try
            {
                string manifestPath = Path.Combine(pkg.InstalledLocation.Path, "AppxManifest.xml");
                if (File.Exists(manifestPath))
                {
                    var doc = XDocument.Load(manifestPath);
                    XNamespace ns = "http://schemas.microsoft.com/appx/2010/manifest";
                    var appElement = doc.Descendants(ns + "Application").FirstOrDefault();
                    var idAttr = appElement != null ? appElement.Attribute("Id") : null;
                    if (idAttr != null && !string.IsNullOrWhiteSpace(idAttr.Value))
                    {
                        appId = idAttr.Value;
                    }
                }
            }
            catch
            {
                // Fall back to "App" if manifest XML cannot be read
            }

            return packageFamilyName + "!" + appId;
        }
    }
}