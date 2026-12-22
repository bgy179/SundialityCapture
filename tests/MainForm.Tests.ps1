$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$files = 'SundialityCapture.cs', 'TerminalStitching.cs', 'TerminalCapture.cs', 'DeepSeekReport.cs',
    'DeepSeekSettings.cs', 'WordReport.cs', 'DocxPictureSwap.cs', 'ImageHash.cs', 'TemplateSwapForm.cs'
$source = ($files | ForEach-Object {
    Get-Content -LiteralPath (Join-Path $PSScriptRoot "..\$_") -Raw -Encoding UTF8
}) -join "`n"
$tests = @'
namespace SundialityCapture
{
    using System;
    using System.Drawing;
    using System.Reflection;
    using System.Windows.Forms;

    public static class MainFormTests
    {
        private static void Assert(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }

        private static void TestPlacement(FormWindowState state)
        {
            using (MainForm form = new MainForm())
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Bounds = new Rectangle(80, 90, 760, 580);
                IntPtr handle = form.Handle;
                form.WindowState = state;
                Rectangle expected = state == FormWindowState.Normal ? form.Bounds : form.RestoreBounds;
                Assert(expected == new Rectangle(80, 90, 760, 580), "The test window did not retain its initial placement.");
                BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                Type type = typeof(MainForm);
                type.GetMethod("BeginCapture", flags).Invoke(form, new object[] { false });
                ((Timer)type.GetField("captureTimer", flags).GetValue(form)).Stop();
                form.WindowState = FormWindowState.Normal;
                form.Bounds = new Rectangle(150, 160, 800, 600);
                type.GetMethod("RestoreCaptureWindowPlacement", flags).Invoke(form, null);
                Assert(form.WindowState == state, "Window state was not restored.");
                Rectangle actual = state == FormWindowState.Normal ? form.Bounds : form.RestoreBounds;
                Assert(actual == expected, "Window position or size was not restored.");
            }
        }

        public static void Run()
        {
            TestPlacement(FormWindowState.Normal);
            TestPlacement(FormWindowState.Maximized);
        }
    }
}
'@
Add-Type -TypeDefinition ($source + "`n" + $tests) -ReferencedAssemblies System.Windows.Forms, System.Drawing, System.Security, System.Web.Extensions, System.IO.Compression, System.Xml, System.Core, WindowsBase, UIAutomationClient, UIAutomationTypes
[SundialityCapture.MainFormTests]::Run()
Write-Output 'Main window placement tests passed.'
