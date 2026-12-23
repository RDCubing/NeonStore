using System;
using System.Reflection;
using Microsoft.Win32;

namespace NeonStore.Helper
{
    public static class ProtocolRegistrar
    {
        private const string Scheme = "neonstore-helper";
        private const string BaseKeyPath = @"Software\Classes\" + Scheme;

        public static bool IsRegistered()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(BaseKeyPath))
                {
                    if (key == null) return false;

                    using (RegistryKey commandKey = key.OpenSubKey(@"shell\open\command"))
                    {
                        if (commandKey == null) return false;
                        string cmd = commandKey.GetValue("") as string;
                        return !string.IsNullOrWhiteSpace(cmd);
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        public static void EnsureRegistered()
        {
            string exePath = Assembly.GetExecutingAssembly().Location;

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(BaseKeyPath))
            {
                key.SetValue("", "URL:NeonStore Helper Protocol");
                key.SetValue("URL Protocol", "");

                using (RegistryKey commandKey = key.CreateSubKey(@"shell\open\command"))
                {
                    commandKey.SetValue("", string.Format("\"{0}\" \"%1\"", exePath));
                }
            }
        }

        public static void Unregister()
        {
            Registry.CurrentUser.DeleteSubKeyTree(BaseKeyPath, throwOnMissingSubKey: false);
        }
    }
}