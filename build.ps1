param(
    [string]$Output = "$PSScriptRoot\..\outputs\Cocorico MD.exe",
    [string]$Version = '1.13.0.0',
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d{1,5}(\.\d{1,5}){3}$' -or
    ($Version.Split('.') | Where-Object { [int]$_ -gt 65534 })) {
    throw 'Version debe tener cuatro números entre 0 y 65534.'
}
$Version = ([version]$Version).ToString()
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$refs = 'PresentationFramework','PresentationCore','WindowsBase' | ForEach-Object {
    '/reference:' + (Join-Path $framework "WPF\$_.dll")
}
$icon = Join-Path $PSScriptRoot 'rooster.ico'
$tempBase = (Resolve-Path -LiteralPath $PSScriptRoot).ProviderPath
$temp = (New-Item -ItemType Directory -Path (Join-Path $tempBase ("cc-" + [guid]::NewGuid().ToString('N').Substring(0, 12)))).FullName
try {
    $info = Join-Path $temp 'AssemblyInfo.cs'
    @"
using System.Reflection;
[assembly: AssemblyVersion("$Version")]
[assembly: AssemblyFileVersion("$Version")]
"@ | Set-Content -LiteralPath $info -Encoding UTF8
    $sources = Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | ForEach-Object { $_.FullName }
    if ($Test) {
        $Output = Join-Path $temp 'Cocorico MD Tests.exe'
    } else {
        $Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Output)) | Out-Null
    }
    $arguments = @('/nologo','/warn:4','/optimize+','/langversion:5','/target:winexe','/platform:anycpu',"/out:$Output") + $refs +
        '/reference:System.Xaml.dll','/reference:System.Windows.Forms.dll','/reference:System.Xml.Linq.dll','/reference:System.IO.Compression.dll','/reference:System.Web.Extensions.dll',
        "/resource:$PSScriptRoot\Main.xaml,Main.xaml","/resource:$PSScriptRoot\dist\rooster.svg,rooster.svg"
    if (Test-Path -LiteralPath $icon) { $arguments += "/win32icon:$icon" }
    $previews = Join-Path $PSScriptRoot 'previews.xml'
    if (Test-Path -LiteralPath $previews) { $arguments += "/resource:$previews,previews.xml" }
    if ($Test) { $arguments += '/define:VERIFY' }
    $arguments += @($sources) + $info
    & $compiler @arguments
    if ($LASTEXITCODE -ne 0) { throw "Compilación fallida ($LASTEXITCODE)." }
    if ($Test) {
        $fixture = (New-Item -ItemType Directory -Path (Join-Path $temp 'v')).FullName
        $process = Start-Process -FilePath $Output -ArgumentList @('--verify', ('"' + $fixture + '"')) -WindowStyle Hidden -PassThru
        if (!$process.WaitForExit(55000)) {
            Stop-Process -Id $process.Id
            throw 'La prueba superó el tiempo límite.'
        }
        $passed = Join-Path $fixture 'passed.txt'
        if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $passed)) {
            $failure = Join-Path $fixture 'failure.txt'
            if (Test-Path -LiteralPath $failure) { Get-Content -LiteralPath $failure }
            throw 'No se completaron las pruebas.'
        }
        Get-Content -LiteralPath $passed
    } else {
        Get-Item -LiteralPath $Output
    }
} finally {
    $actualTemp = (Resolve-Path -LiteralPath $temp).ProviderPath
    if ([IO.Path]::GetDirectoryName($actualTemp) -eq $tempBase -and
        [IO.Path]::GetFileName($actualTemp) -match '^cc-[a-f0-9]{12}$') {
        Remove-Item -LiteralPath $actualTemp -Recurse -Force
    }
}
