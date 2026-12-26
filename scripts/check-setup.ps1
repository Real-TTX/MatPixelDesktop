# Installs, starts, updates and removes MatPixel for real and looks at what is there afterwards. For the CI: on a computer with an installed MatPixel it would remove that one.
param([Parameter(Mandatory)][string]$Setup)
$ErrorActionPreference = 'Stop'
$folder = "$env:LOCALAPPDATA\Programs\MatPixel"; $exe = "$folder\MatPixel.exe"
$link = [Environment]::GetFolderPath('Programs') + '\MatPixel.lnk'; $desktop = [Environment]::GetFolderPath('DesktopDirectory') + '\MatPixel.lnk'
$entry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\MatPixel'; $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function Assert($what, $isSo) { if (-not $isSo) { Get-Content "$env:LOCALAPPDATA\MatPixel\logs\*" -ErrorAction SilentlyContinue | Out-Host; throw "Not so: $what" }; "ok  $what" }
function Invoke-MatPixel($file, [string[]]$with) { $p = Start-Process $file $with -PassThru; $null = $p.Handle; if (-not $p.WaitForExit(90000)) { throw "$with does not end" }; Assert "$with ends with 0" ($p.ExitCode -eq 0) }
$wrong = Start-Process $Setup '--quiet', '--autostart=maybe' -PassThru; $null = $wrong.Handle
Assert 'an option it does not know ends with 2' ($wrong.WaitForExit(60000) -and $wrong.ExitCode -eq 2 -and -not (Test-Path $folder))
function Get-MatPixel { Get-Process MatPixel -ErrorAction SilentlyContinue | Where-Object Path -eq $exe }
$classes = 'HKCU:\Software\Classes'
function Get-Default($key) { Get-Item $key -ErrorAction SilentlyContinue | ForEach-Object { $_.GetValue('') } }
Assert 'no MatPixel is installed' (-not (Test-Path $folder))

Invoke-MatPixel $Setup '--quiet', '--start'
Assert 'the program is there' (Test-Path $exe)
Assert 'both shortcuts are there' ((Test-Path $link) -and (Test-Path $desktop))
Assert 'it does not start with the computer' (-not (Get-ItemProperty $run).MatPixel)
Assert '.matpixel is opened by it' ((Get-Default "$classes\.matpixel") -eq 'MatPixel.matpixel' -and (Get-Default "$classes\MatPixel.matpixel\shell\open\command") -like "*$exe*")
Assert 'pictures offer it and keep their program' ((Get-Item "$classes\.png\OpenWithProgids").GetValueNames() -contains 'MatPixel.Picture' -and (Get-Default "$classes\.png") -ne 'MatPixel.Picture')
Assert 'Windows lists it' ((Get-ItemProperty $entry).DisplayName -eq 'MatPixel')
Start-Sleep 8; $first = Get-MatPixel
Assert 'it runs' (@($first).Count -eq 1)

Remove-Item $desktop
Invoke-MatPixel $Setup '--update', '--start'
Start-Sleep 8; $second = Get-MatPixel
Assert 'the old one ended and a new one runs' (@($second).Count -eq 1 -and $second.Id -ne $first.Id)
Assert 'an update does not bring the shortcut back' (-not (Test-Path $desktop))

Invoke-MatPixel $exe '--configure', '--autostart=yes', '--file-types=none'
Assert 'the options of an installed one can be changed' ((Get-ItemProperty $run).MatPixel -like '*--autostart' -and (Get-Default "$classes\.matpixel") -ne 'MatPixel.matpixel')

Invoke-MatPixel $exe '--uninstall', '--quiet'
Start-Sleep 10
Assert 'nothing runs' (-not (Get-MatPixel))
Assert 'the program is gone' (-not (Test-Path $folder))
Assert 'shortcut, entry, file types and the start at sign-in are gone' (-not (Test-Path $link) -and -not (Test-Path $entry) -and -not (Test-Path "$classes\MatPixel.Picture") -and -not (Get-ItemProperty $run).MatPixel)
