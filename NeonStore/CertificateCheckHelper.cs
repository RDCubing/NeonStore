using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.UI.Popups;

namespace NeonStore
{
    public enum PackageSigningState
    {
        Unknown,
        PackageFile,
        NonPackageFile,
        MissingFile
    }

    public sealed class CertificateInspectionResult
    {
        public string FileName { get; set; }
        public string Extension { get; set; }
        public ulong FileSizeBytes { get; set; }
        public bool IsWindowsAppPackage { get; set; }
        public string Publisher { get; set; }
        public PackageSigningState State { get; set; }
        public string StatusSummary { get; set; }
    }

    public static class CertificateCheckHelper
    {
        public static bool IsWindowsAppPackage(StorageFile file)
        {
            if (file == null)
                return false;

            string ext = Path.GetExtension(file.Name) ?? string.Empty;
            return ext.Equals(".appx", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".appxbundle", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".msix", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".msixbundle", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsCertificateDeploymentError(int hresult, string errorText)
        {
            // 0x800B0109 = CERT_E_UNTRUSTEDROOT, 0x800B010A = CERT_E_CHAINING
            if (hresult == unchecked((int)0x800B0109) ||
                hresult == unchecked((int)0x800B010A))
                return true;

            if (!string.IsNullOrWhiteSpace(errorText))
            {
                if (errorText.IndexOf("0x800B0109", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    errorText.IndexOf("0x800B010A", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    errorText.IndexOf("certificate", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        public static async Task<CertificateInspectionResult> InspectPackageAsync(StorageFile file, AppItem fallbackApp = null)
        {
            var result = new CertificateInspectionResult
            {
                Publisher = fallbackApp != null ? fallbackApp.Publisher : null
            };

            if (file == null)
            {
                result.State = PackageSigningState.MissingFile;
                result.StatusSummary = "Package file not found locally.";
                return result;
            }

            result.FileName = file.Name;
            result.Extension = (Path.GetExtension(file.Name) ?? string.Empty).ToLowerInvariant();
            result.IsWindowsAppPackage = IsWindowsAppPackage(file);

            try
            {
                var props = await file.GetBasicPropertiesAsync();
                result.FileSizeBytes = props.Size;
            }
            catch
            {
                result.FileSizeBytes = 0;
            }

            if (!result.IsWindowsAppPackage)
            {
                result.State = PackageSigningState.NonPackageFile;
                result.StatusSummary = "Non-Appx installer; WinRT certificate pre-check skipped.";
                return result;
            }

            if (string.IsNullOrWhiteSpace(result.Publisher))
            {
                result.Publisher = TryInferPublisherFromName(file.Name);
            }

            result.State = PackageSigningState.PackageFile;
            result.StatusSummary =
                "App package verified by extension. Full Authenticode & Root store check runs via NeonStore.Helper.";
            return result;
        }

        public static async Task<bool> ConfirmSideloadInspectionAsync(CertificateInspectionResult info, string actionLabel)
        {
            if (info == null)
                return true;

            double sizeMb = info.FileSizeBytes / 1024d / 1024d;
            string message = string.Format(
                "Package: {0}\n" +
                "Type: {1} ({2:F2} MB)\n" +
                "Publisher: {3}\n\n" +
                "{4}\n\n" +
                "Proceed with {5}?",
                info.FileName ?? "Unknown",
                string.IsNullOrEmpty(info.Extension) ? "file" : info.Extension,
                sizeMb,
                string.IsNullOrWhiteSpace(info.Publisher) ? "Not embedded in filename" : info.Publisher,
                info.StatusSummary,
                actionLabel ?? "sideload");

            var dialog = new MessageDialog(message, "Package Signing Check");
            dialog.Commands.Add(new UICommand("Continue"));
            dialog.Commands.Add(new UICommand("Cancel"));

            var chosen = await dialog.ShowAsync();
            return chosen != null && chosen.Label == "Continue";
        }

        public static async Task ShowInstallCertificateDialogAsync(StorageFile file, string publisher)
        {
            string pubText = string.IsNullOrWhiteSpace(publisher) ? "the package publisher" : publisher;
            string fileName = file != null ? file.Name : "the package";

            var dialog = new MessageDialog(
                string.Format(
                    "Windows blocked \"{0}\" because its signing certificate is not yet trusted in LocalMachine\\Root.\n\n" +
                    "Expected publisher: {1}\n\n" +
                    "Run NeonStore.Helper with the trust action (UAC prompt) to inspect and install the certificate, then retry.",
                    fileName,
                    pubText),
                "Certificate Trust Required");

            dialog.Commands.Add(new UICommand("OK"));
            await dialog.ShowAsync();
        }

        private static string TryInferPublisherFromName(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                return null;

            var match = Regex.Match(fileName, @"CN=([^_;,]+)", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value.Trim() : null;
        }
    }
}