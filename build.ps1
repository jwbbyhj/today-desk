$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$sourcePath = Join-Path $root "src\TodayDesk.cs"
$exeName = (-join @([char]0x4ECA, [char]0x65E5, [char]0x8BFE, [char]0x684C)) + ".exe"
$outputPath = Join-Path $root $exeName

if (-not (Test-Path -LiteralPath $sourcePath)) {
    throw "Source file not found: $sourcePath"
}

$assemblyNames = @(
    "System",
    "System.Core",
    "System.Drawing",
    "System.Windows.Forms",
    "System.Web.Extensions",
    "PresentationFramework",
    "PresentationCore",
    "WindowsBase",
    "System.Xaml"
)

$references = New-Object System.Collections.Generic.List[string]
foreach ($name in $assemblyNames) {
    try {
        Add-Type -AssemblyName $name -ErrorAction Stop
        $assembly = [AppDomain]::CurrentDomain.GetAssemblies() |
            Where-Object { $_.GetName().Name -eq $name } |
            Select-Object -First 1
        if ($assembly -and $assembly.Location) {
            $references.Add($assembly.Location)
        }
    }
    catch {
        if ($name -notin @("System", "System.Core")) {
            throw "Unable to load build dependency '$name'. $($_.Exception.Message)"
        }
    }
}

if (Test-Path -LiteralPath $outputPath) {
    Remove-Item -LiteralPath $outputPath -Force
}

$source = [IO.File]::ReadAllText($sourcePath, [Text.Encoding]::UTF8)
Add-Type `
    -TypeDefinition $source `
    -Language CSharp `
    -OutputAssembly $outputPath `
    -OutputType WindowsApplication `
    -ReferencedAssemblies $references.ToArray()

$result = Get-Item -LiteralPath $outputPath
Write-Host ("Built: {0} ({1:N0} bytes)" -f $result.FullName, $result.Length) -ForegroundColor Green
