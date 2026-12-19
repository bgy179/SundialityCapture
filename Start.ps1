$ErrorActionPreference = 'Stop'

try {
    Add-Type -AssemblyName System.Windows.Forms
    Add-Type -AssemblyName System.Drawing
    $source = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'SundialityCapture.cs') -Raw -Encoding UTF8
    Add-Type -TypeDefinition $source -ReferencedAssemblies System.Windows.Forms, System.Drawing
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
