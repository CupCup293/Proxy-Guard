$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$csc=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
New-Item -ItemType Directory -Force build | Out-Null
function Compile($name,$target,$sources,$extra=@()) {
    & $csc /nologo /optimize+ /platform:x64 /codepage:65001 "/target:$target" "/out:build\$name.exe" /r:System.Runtime.Serialization.dll /r:System.Xml.Linq.dll /r:System.Management.dll /r:System.Security.dll /r:System.ServiceProcess.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll @extra @sources
    if($LASTEXITCODE -ne 0){throw "Compilation failed: $name"}
}
$core='src\Common.cs'
$net=@($core,'src\Upstream.cs','src\Route.cs')
Compile RouteService exe ($net+'src\Service.cs')
Compile Guest winexe @($core,'src\Mail.cs','src\Guest.cs')
Compile ProxyGuard winexe ($net+@('src\Mail.cs','src\Session.cs','src\UI.cs'))
Copy-Item policies.json build -Force
$resources=@('/win32manifest:setup.manifest')
foreach($file in 'ProxyGuard.exe','RouteService.exe','Guest.exe','policies.json'){$resources+="/resource:build\$file,$file"}
Compile ProxyGuard-Setup-x64 winexe @('src\Setup.cs') $resources
Compile Tests exe ($net+@('src\Mail.cs','src\Session.cs','tests\Tests.cs'))
& .\build\Tests.exe
if($LASTEXITCODE -ne 0){throw 'Tests failed'}
$sum=(Get-FileHash build\ProxyGuard-Setup-x64.exe -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$PSScriptRoot/build\SHA256SUMS.txt","$sum  ProxyGuard-Setup-x64.exe"+[Environment]::NewLine)

