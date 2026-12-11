param([string]$GraphicsRoot, [string]$PortraitPack)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$root = Join-Path $PSScriptRoot ('fixture-' + [Guid]::NewGuid().ToString('N'))
$fullTestDirectory = [IO.Path]::GetFullPath($PSScriptRoot)
$root = [IO.Path]::GetFullPath($root)
if ([IO.Path]::GetDirectoryName($root) -ne $fullTestDirectory) { throw 'Invalid fixture path' }

Add-Type -Path @(
    (Join-Path $project 'src/PaMailArchive.cs'),
    (Join-Path $project 'src/PaSaveBarrier.cs'),
    (Join-Path $project 'src/PaSnapshotFile.cs'),
    (Join-Path $project 'src/PaPortraitIndex.cs'),
    (Join-Path $project 'src/PaBindingDisplayName.cs'),
    (Join-Path $project 'src/PaToastMotion.cs'),
    (Join-Path $project 'src/PaStoryRules.cs'),
    (Join-Path $project 'src/PaStoryEvidenceFile.cs'),
    (Join-Path $PSScriptRoot 'StoryChecks.cs'),
    (Join-Path $PSScriptRoot 'CandidateChecks.cs')
)
New-Item -ItemType Directory -Path $root | Out-Null
try {
    [CandidateChecks]::Run($root)
    if ($GraphicsRoot -and $PortraitPack) {
        'PASS 实装头像包有效映射 ' + [CandidateChecks]::CheckExistingPortraitPack($GraphicsRoot, $PortraitPack) + ' 条'
    }
}
finally { Remove-Item -LiteralPath $root -Recurse }

