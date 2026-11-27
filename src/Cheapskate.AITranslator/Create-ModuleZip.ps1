param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$ProjectDir,
    [Parameter(Mandatory)][string]$OutputPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$stagingRoot = Join-Path $ProjectDir ("obj\_module_staging\" + $Version + "-" + [guid]::NewGuid().ToString("N"))
$versionDir = Join-Path $stagingRoot $Version
$clientResourcesSrc = Join-Path $ProjectDir 'ClientResources'
$clientResourcesDst = Join-Path $versionDir 'ClientResources'
if (-not [System.IO.Path]::IsPathRooted($OutputPath)) {
  $OutputPath = Join-Path $ProjectDir $OutputPath
}

New-Item $clientResourcesDst -ItemType Directory -Force | Out-Null
try {
  Copy-Item (Join-Path $clientResourcesSrc '*') $clientResourcesDst -Recurse -Force

  $moduleConfig = @"
<?xml version="1.0" encoding="utf-8"?>
<module name="Cheapskate.AITranslator" clientResourceRelativePath="$Version">
  <assemblies>
    <add assembly="Cheapskate.AITranslator" />
  </assemblies>
  <dojo>
    <packages>
      <add name="cheapskate" location="ClientResources" />
    </packages>
  </dojo>
  <clientModule initializer="cheapskate/LanguageVersionCreatorInitializer">
    <moduleDependencies>
      <add dependency="Shell" />
      <add dependency="CMS" type="RunAfter" />
    </moduleDependencies>
  </clientModule>
</module>
"@
  $moduleConfig | Set-Content (Join-Path $stagingRoot 'module.config') -Encoding UTF8

  $expectedEntries = Get-ChildItem -LiteralPath $clientResourcesSrc -Recurse -File | ForEach-Object {
    $relativePath = [System.IO.Path]::GetRelativePath($clientResourcesSrc, $_.FullName).Replace('\', '/')
    "$Version/ClientResources/$relativePath"
  }

  if (Test-Path $OutputPath) { Remove-Item $OutputPath -Force }
  Compress-Archive -Path (Join-Path $stagingRoot '*') -DestinationPath $OutputPath -Force

  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $archive = [System.IO.Compression.ZipFile]::OpenRead($OutputPath)
  try {
    $archiveEntryNames = @($archive.Entries | ForEach-Object FullName)
    $missingEntries = @($expectedEntries | Where-Object { $_ -notin $archiveEntryNames })
    if ($missingEntries.Count -gt 0) {
      throw "Client resources are missing from the module ZIP: $($missingEntries -join ', ')"
    }
  }
  finally {
    $archive.Dispose()
  }

  Write-Host "Cheapskate.AITranslator.zip created at $OutputPath (version $Version)"
}
finally {
  if (Test-Path $stagingRoot) { Remove-Item $stagingRoot -Recurse -Force }
}
