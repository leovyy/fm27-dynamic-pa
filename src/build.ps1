param(
    [Alias('Game')][string]$GameDir = 'C:/Program Files (x86)/Steam/steamapps/common/Football Manager 27',
    [string]$Runtime,
    [string]$Source = $PSScriptRoot,
    [string]$Output = (Join-Path (Split-Path -Parent $PSScriptRoot) 'dist/FM27DynamicPA.dll')
)

$ErrorActionPreference = 'Stop'
$pwsh = Split-Path -Parent (Get-Process -Id $PID).Path
[void][Reflection.Assembly]::LoadFrom((Join-Path $pwsh 'Microsoft.CodeAnalysis.dll'))
[void][Reflection.Assembly]::LoadFrom((Join-Path $pwsh 'Microsoft.CodeAnalysis.CSharp.dll'))

if (!$Runtime) {
    $dotnet = Get-Command dotnet -ErrorAction Stop
    $pattern = '^Microsoft\.NETCore\.App (6\.\d+\.\d+) \[(.+)\]$'
    $runtimes = foreach ($line in (& $dotnet.Source --list-runtimes)) {
        if ($line -match $pattern) {
            [pscustomobject]@{ Version = [version]$Matches[1]; Path = Join-Path $Matches[2] $Matches[1] }
        }
    }
    $Runtime = $runtimes | Sort-Object Version -Descending | Select-Object -First 1 -ExpandProperty Path
    if (!$Runtime) { throw 'Install .NET 6 x64 or pass -Runtime with the .NET 6 assembly directory.' }
}

$core = Join-Path $GameDir 'BepInEx/core'
$interop = Join-Path $GameDir 'BepInEx/interop'
$coreNames = @('BepInEx.Core.dll','BepInEx.Unity.IL2CPP.dll','Il2CppInterop.Runtime.dll','0Harmony.dll','BepInEx.Unity.Common.dll')
$interopNames = @(
    'Il2Cppmscorlib.dll','UnityEngine.CoreModule.dll','UnityEngine.IMGUIModule.dll',
    'UnityEngine.TextCoreFontEngineModule.dll','UnityEngine.TextCoreTextEngineModule.dll',
    'UnityEngine.TextRenderingModule.dll','UnityEngine.UIElementsModule.dll',
    'UnityEngine.InputLegacyModule.dll','UnityEngine.InputModule.dll','Unity.InputSystem.dll','SI.UI.dll',
    'UnityEngine.JSONSerializeModule.dll','UnityEngine.ImageConversionModule.dll','SI.Core.dll',
    'SI.Interop.dll','SI.Bindable.dll','SI.Bindable.Reference.Core.dll','FM.GamePlugin.dll','FM.UI.dll'
)
$paths = @(Get-ChildItem -LiteralPath $Runtime -Filter '*.dll' |
    Where-Object { $_.Name -match '^(System|netstandard|mscorlib|Microsoft\.Win32)' -and $_.Name -notmatch '\.Native\.' } |
    ForEach-Object FullName)
$paths += @($coreNames | ForEach-Object { Join-Path $core $_ })
$paths += @($interopNames | ForEach-Object { Join-Path $interop $_ } | Where-Object { Test-Path -LiteralPath $_ })

$refs = [Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
foreach ($path in $paths) {
    $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($path))
}

$trees = [Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
Get-ChildItem -LiteralPath $Source -Filter '*.cs' |
    Sort-Object Name | ForEach-Object {
        $source = [IO.File]::ReadAllText($_.FullName)
        $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($source, $null, $_.FullName))
    }

$options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new(
    [Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary
).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release).WithDeterministic($true)
$build = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create(
    [IO.Path]::GetFileNameWithoutExtension($Output), $trees, $refs, $options)
$binary = [IO.MemoryStream]::new()
try {
    $result = $build.Emit($binary)
    $result.Diagnostics | Where-Object Severity -eq Error | ForEach-Object ToString
    if (!$result.Success) { throw 'Plugin build failed' }
    $out = [IO.Path]::GetFullPath($Output)
    New-Item -ItemType Directory -Path (Split-Path -Parent $out) -Force | Out-Null
    [IO.File]::WriteAllBytes($out, $binary.ToArray())
} finally {
    $binary.Dispose()
}
Get-FileHash -LiteralPath $out -Algorithm SHA256

