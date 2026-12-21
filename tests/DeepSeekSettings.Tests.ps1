$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$source = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\DeepSeekSettings.cs') -Raw -Encoding UTF8
$tests = @'
namespace SundialityCapture
{
    using System;
    using System.Security.Cryptography;
    using System.Text;
    using Microsoft.Win32;

    public static class DeepSeekSettingsTests
    {
        private static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        public static void Run()
        {
            string path = @"Software\SundialityCaptureTest-" + Guid.NewGuid().ToString("N");
            DeepSeekSettingsStore store = new DeepSeekSettingsStore(path);
            try
            {
                Assert(store.Load() == null, "A new store should not contain a key.");
                Assert(store.Resolve(" environment-key ") == "environment-key", "Environment fallback failed.");
                bool rejected = false;
                try { store.Resolve(null); }
                catch (InvalidOperationException) { rejected = true; }
                Assert(rejected, "A missing key should be rejected.");

                rejected = false;
                try { store.Save("   "); }
                catch (ArgumentException) { rejected = true; }
                Assert(rejected, "An empty key should be rejected.");
                store.Save(" first-key ");
                Assert(store.Load() == "first-key", "Saving and loading failed.");
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(path, false))
                {
                    byte[] data = key.GetValue("DeepSeekApiKey") as byte[];
                    Assert(data != null && Convert.ToBase64String(data) !=
                        Convert.ToBase64String(Encoding.UTF8.GetBytes("first-key")), "The key was not protected.");
                }
                store.Save("second-key");
                Assert(new DeepSeekSettingsStore(path).Resolve("environment-key") == "second-key",
                    "The saved key must persist and take precedence.");

                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(path, true))
                    key.SetValue("DeepSeekApiKey", new byte[] { 1, 2, 3 }, RegistryValueKind.Binary);
                rejected = false;
                try { store.Resolve("environment-key"); }
                catch (CryptographicException) { rejected = true; }
                Assert(rejected, "Corrupted settings must not silently fall back.");

                store.Delete();
                store.Delete();
                Assert(store.Load() == null && store.Resolve("environment-key") == "environment-key",
                    "Deleting the key or environment fallback failed.");
            }
            finally
            {
                bool exists;
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(path, false))
                    exists = key != null;
                if (exists)
                    Registry.CurrentUser.DeleteSubKeyTree(path);
            }
        }
    }
}
'@
Add-Type -TypeDefinition ($source + "`n" + $tests) -ReferencedAssemblies System.Windows.Forms, System.Drawing, System.Security
[SundialityCapture.DeepSeekSettingsTests]::Run()
Write-Output 'DeepSeek settings tests passed.'
