$ErrorActionPreference = 'Stop'

try {
    Add-Type -AssemblyName System.Windows.Forms
    Add-Type -AssemblyName System.Drawing
    $files = 'SundialityCapture.cs', 'TerminalStitching.cs', 'TerminalCapture.cs', 'DeepSeekReport.cs'
    $source = ($files | ForEach-Object {
        Get-Content -LiteralPath (Join-Path $PSScriptRoot $_) -Raw -Encoding UTF8
    }) -join "`n"
    Add-Type -TypeDefinition $source -ReferencedAssemblies System.Windows.Forms, System.Drawing, System.Web.Extensions, WindowsBase, UIAutomationClient, UIAutomationTypes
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
