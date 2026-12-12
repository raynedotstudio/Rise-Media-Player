param(
	[Parameter(Mandatory = $true)][string]$StagingDirectory,
	[string]$KeyPath = (Join-Path $env:USERPROFILE ".risems\signing\risems-release.key.b64")
)

# Writes a "files" hash map into manifest.json and signs the manifest with the release key.
# The private key is read from outside the repository and is never copied into the package.
$ErrorActionPreference = "Stop"

$manifestPath = Join-Path $StagingDirectory "manifest.json"
$manifest = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json

$root = [IO.Path]::GetFullPath($StagingDirectory).TrimEnd('\') + '\'
$files = [ordered]@{}
Get-ChildItem -LiteralPath $root -Recurse -File | ForEach-Object {
	$rel = $_.FullName.Substring($root.Length).Replace('\', '/')
	if ($rel -eq "manifest.json" -or $rel -eq "signature.sig") { return }
	$files[$rel] = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
}

$manifest | Add-Member -NotePropertyName "files" -NotePropertyValue $files -Force
$json = $manifest | ConvertTo-Json -Depth 10
[IO.File]::WriteAllText($manifestPath, $json, (New-Object System.Text.UTF8Encoding($false)))

$keyB64 = (Get-Content -Raw -LiteralPath $KeyPath).Trim()
$signature = & dotnet run --project (Join-Path $PSScriptRoot "SignTool\SignTool.csproj") -- $keyB64 $manifestPath
if ($LASTEXITCODE -ne 0) { throw "Signing failed." }
[IO.File]::WriteAllBytes((Join-Path $StagingDirectory "signature.sig"), [Convert]::FromBase64String($signature))
