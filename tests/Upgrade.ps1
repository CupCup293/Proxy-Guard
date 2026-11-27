# Run on an isolated elevated CI machine.
$ErrorActionPreference='Stop'
$root=Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Proxy Guard'
$key='HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ProxyGuardRoute'
if((Test-Path $root) -or (Test-Path $key) -or (Get-Service ProxyGuardRoute -ErrorAction Ignore)){throw 'Clean CI machine required'}
$baseline=Join-Path $env:RUNNER_TEMP 'ProxyGuard-0.1.1.exe'
Invoke-WebRequest 'https://github.com/CupCup293/Proxy-Guard/releases/download/v0.1.1/ProxyGuard-Setup-x64.exe' -OutFile $baseline -UseBasicParsing
if((Get-FileHash $baseline).Hash -ne '0cafcd89d36ed502685708d5efbb79631d36c22d0de7bd394deb05923082e588'){throw 'Unexpected baseline installer'}
# Materialize exactly the files and SCM/registry identity created by the legacy installer.
New-Item $root -ItemType Directory | Out-Null
$old=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($baseline))
foreach($name in $old.GetManifestResourceNames()){
    $inputStream=$old.GetManifestResourceStream($name);$outputStream=[IO.File]::Create((Join-Path $root $name))
    try{$inputStream.CopyTo($outputStream)}finally{$inputStream.Dispose();$outputStream.Dispose()}
}
Copy-Item $baseline (Join-Path $root 'Uninstall.exe')
New-Service ProxyGuardRoute -BinaryPathName ('"'+$root+'\RouteService.exe"') -StartupType Automatic | Out-Null
New-Item $key | Out-Null
New-ItemProperty $key -Name InstallLocation -Value $root | Out-Null
New-ItemProperty $key -Name DisplayVersion -Value '0.1.1' | Out-Null
Start-Service ProxyGuardRoute
$original=@{}
Get-ChildItem $root -File | ForEach-Object {$original[$_.Name]=(Get-FileHash $_.FullName).Hash}
$installer=(Resolve-Path build/ProxyGuard-Setup-x64.exe).Path
function RunSetup(){
    $p=Start-Process $installer '/quiet' -PassThru -Wait -WindowStyle Hidden
    return $p.ExitCode
}
# Deny replacement of the third file, after GUI and service have been replaced.
$lock=[IO.File]::Open((Join-Path $root 'Guest.exe'),'Open','Read','Read')
try {if((RunSetup) -eq 0){throw 'Expected locked-file failure'}}finally{$lock.Dispose()}
foreach($name in $original.Keys){if((Get-FileHash (Join-Path $root $name)).Hash -ne $original[$name]){throw "Rollback mismatch for $name"}}
if((Get-Service ProxyGuardRoute).Status -ne 'Running'){throw 'Rollback did not restore service'}
if((Get-ItemProperty $key).DisplayVersion -ne '0.1.1'){throw 'Rollback changed version'}
if((RunSetup) -ne 0){throw 'Legacy in-place upgrade failed'}
foreach($name in 'ProxyGuard.exe','RouteService.exe','Guest.exe','policies.json'){
    if((Get-FileHash (Join-Path $root $name)).Hash -ne (Get-FileHash "build/$name").Hash){throw "Upgrade mismatch for $name"}
}
if((Get-ItemProperty $key).DisplayVersion -ne (Get-Content VERSION -Raw).Trim()){throw 'Wrong installed version'}
if((Get-Service ProxyGuardRoute).Status -ne 'Running'){throw 'Upgraded service not running'}
$login=(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run').'ProxyGuard.Desktop.9B74A69E'
if($login -ne ('"'+$root+'\ProxyGuard.exe" /login')){throw 'Missing background startup entry'}
if((RunSetup) -ne 0){throw 'Repeated install failed'}
Write-Host 'PASS legacy migration, locked-file rollback, service restart and repeat installation'

