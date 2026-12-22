$ErrorActionPreference = 'Stop'

try {
    Add-Type -AssemblyName System.Windows.Forms
    Add-Type -AssemblyName System.Drawing
    $files = 'SundialityCapture.cs', 'TerminalStitching.cs', 'TerminalCapture.cs', 'DeepSeekReport.cs', 'DeepSeekSettings.cs', 'WordReport.cs', 'DocxPictureSwap.cs', 'ImageHash.cs', 'TemplateSwapForm.cs'
    $source = ($files | ForEach-Object {
        Get-Content -LiteralPath (Join-Path $PSScriptRoot $_) -Raw -Encoding UTF8
    }) -join "`n"
    Add-Type -TypeDefinition $source -ReferencedAssemblies System.Windows.Forms, System.Drawing, System.Security, System.Web.Extensions, System.IO.Compression, System.Xml, System.Core, WindowsBase, UIAutomationClient, UIAutomationTypes
    [SundialityCapture.Program]::Run()
}
catch {
    $message = $_.Exception.ToString()
    try {
        [System.Windows.Forms.MessageBox]::Show($message, 'Sundiality Capture') | Out-Null
    }
    catch {
        Write-Error $message
    }
    exit 1
}
