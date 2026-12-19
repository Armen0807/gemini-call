# Builds ClaudeCall.exe with the C# compiler Windows ships, puts "Claude Call" on the desktop and starts it.
# Run it again after changing the code.
$ErrorActionPreference = 'Stop'

$exe = "$PSScriptRoot\AntigravityCall.exe"
$running = Get-Process AntigravityCall -ErrorAction SilentlyContinue
if ($running) { $running | Stop-Process; $running | Wait-Process -Timeout 5 }

$net = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
$libraries = 'PresentationCore', 'PresentationFramework', 'WindowsBase', 'System.Xaml', 'UIAutomationClient', 'UIAutomationTypes', 'System.Windows.Forms', 'System.Drawing' | ForEach-Object { "/r:$_.dll" }
& "$net\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize /out:"$exe" /win32icon:"$PSScriptRoot\icon.ico" /lib:"$net\WPF" $libraries "$PSScriptRoot\src\*.cs"
if ($LASTEXITCODE) { throw 'Antigravity Call did not compile' }

$path = "$([Environment]::GetFolderPath('Desktop'))\Antigravity Call.lnk"
$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($path)
$shortcut.TargetPath = $exe
$shortcut.Arguments = ''
$shortcut.WorkingDirectory = $PSScriptRoot
$shortcut.IconLocation = "$exe,0"
$shortcut.Save()

explorer.exe $path # started by the desktop, so it outlives this window
'Antigravity Call is running: its icon is by the clock. Double-click "Antigravity Call" on the desktop for the settings.'
