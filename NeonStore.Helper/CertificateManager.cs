using System;
using System.IO;
using System.Security.Cryptography.X509Certificates;

namespace NeonStore.Helper
{
    public sealed class CertCheckReport
    {
        public bool HasCertificate { get; set; }
        public string Subject { get; set; }
        public string Thumbprint { get; set; }
        public bool IsInLocalMachineRoot { get; set; }
        public bool ChainValid { get; set; }
        public string Summary { get; set; }
    }

    public static class CertificateManager
    {
        public static bool IsCertificateTrusted(string packagePath)
        {
            if (!File.Exists(packagePath))
                throw new FileNotFoundException("AppX file not found.", packagePath);

            X509Certificate2 cert = new X509Certificate2(packagePath);
            return IsThumbprintInStore(StoreName.Root, StoreLocation.LocalMachine, cert.Thumbprint);
        }

        public static void TrustPackageCertificate(string packagePath)
        {
            if (!File.Exists(packagePath))
                throw new FileNotFoundException("AppX file not found.", packagePath);

            X509Certificate2 cert = new X509Certificate2(packagePath);

            // In .NET 4.5.2, X509Store does not implement IDisposable
            X509Store store = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
            try
            {
                store.Open(OpenFlags.ReadWrite);

                X509Certificate2Collection matches = store.Certificates.Find(
                    X509FindType.FindByThumbprint,
                    cert.Thumbprint,
                    false
                );

                if (matches.Count == 0)
                {
                    store.Add(cert);
                }
            }
            finally
            {
                store.Close();
            }
        }

        public static CertCheckReport InspectPackageCertificate(string packagePath)
        {
            var report = new CertCheckReport();

            if (!File.Exists(packagePath))
            {
                report.HasCertificate = false;
                report.Summary = "AppX file not found.";
                return report;
            }

            try
            {
                X509Certificate2 cert = new X509Certificate2(packagePath);
                report.HasCertificate = true;
                report.Subject = cert.Subject;
                report.Thumbprint = cert.Thumbprint;
                report.IsInLocalMachineRoot = IsThumbprintInStore(
                    StoreName.Root,
                    StoreLocation.LocalMachine,
                    cert.Thumbprint);

                var chain = new X509Chain();
                chain.ChainPolicy.RevocationMode = X509RevocationMode.Online;
                chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
                report.ChainValid = chain.Build(cert);

                if (report.ChainValid)
                    report.Summary = "Trusted chain";
                else if (report.IsInLocalMachineRoot)
                    report.Summary = "In Root store (chain warning)";
                else
                    report.Summary = "Untrusted / missing root cert";
            }
            catch (Exception ex)
            {
                report.HasCertificate = false;
                report.Summary = "Unsigned or unreadable: " + ex.Message;
            }

            return report;
        }

        private static bool IsThumbprintInStore(StoreName name, StoreLocation location, string thumbprint)
        {
            if (string.IsNullOrEmpty(thumbprint))
                return false;

            X509Store store = new X509Store(name, location);
            try
            {
                store.Open(OpenFlags.ReadOnly);
                X509Certificate2Collection matches = store.Certificates.Find(
                    X509FindType.FindByThumbprint,
                    thumbprint,
                    false
                );
                return matches.Count > 0;
            }
            finally
            {
                store.Close();
            }
        }
    }
}