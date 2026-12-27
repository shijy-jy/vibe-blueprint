param([string]$Data='D:\unity\unityInstallLocation\2022.3.62f1c1\Editor\Data')
$ErrorActionPreference='Stop'
$compiler="$Data\DotNetSdkRoslyn"
$dotnet="$Data\NetCoreRuntime"
$runtime=Get-ChildItem "$dotnet\shared\Microsoft.NETCore.App" -Directory|Sort-Object Name -Descending|Select-Object -First 1
$refs=Get-ChildItem $runtime.FullName -Filter *.dll |Where-Object {$_.Name -notmatch 'Native' -and $_.Name -match '^(System\.|netstandard|mscorlib|Microsoft.CSharp)'}|ForEach-Object {"/r:"+$_.FullName}
$cs=(Get-ChildItem $PSScriptRoot -Filter *.cs).FullName
& "$dotnet\dotnet.exe" "$compiler\csc.dll" /nologo /nostdlib /noconfig /target:exe /langversion:10 /deterministic /optimize+ "/out:$PSScriptRoot\VibeIndex.dll" "/r:$compiler\Microsoft.CodeAnalysis.dll" "/r:$compiler\Microsoft.CodeAnalysis.CSharp.dll" @refs "$PSScriptRoot\..\Editor\Source\Schema.cs" @cs
if($LASTEXITCODE){throw 'Analyzer compile failed'}


