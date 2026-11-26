param(
    [Parameter(Mandatory)]
    [ValidateSet('Windows','Web','Android')]
    [string]$Target,
    [string]$RuntimeIdentifier
)
$ErrorActionPreference='Stop'
$projectName='MyCoolPlayer'
$output=Join-Path $PSScriptRoot "publish\$Target"
$project=Join-Path $PSScriptRoot "$projectName\$projectName.csproj"
$arguments=@('publish',$project,'-c','Release')
switch($Target){
    'Windows'{if(!$RuntimeIdentifier){$RuntimeIdentifier='win-x64'};$arguments+=@('-f','net10.0-windows10.0.19041.0','-r',$RuntimeIdentifier);$output=Join-Path $output $RuntimeIdentifier}
    'Android'{if(!$RuntimeIdentifier){$RuntimeIdentifier='android-arm64'};$arguments+=@('-f','net10.0-android','-r',$RuntimeIdentifier,'-p:AndroidPackageFormat=apk');$output=Join-Path $output $RuntimeIdentifier}
    'Web'{$arguments[1]=Join-Path $PSScriptRoot "$projectName.Web\$projectName.Web.csproj"}
}
$arguments+=@('-o',$output)
& dotnet @arguments
if($LASTEXITCODE-ne0){throw "Publishing $Target failed with exit code $LASTEXITCODE."}
Write-Output $output
