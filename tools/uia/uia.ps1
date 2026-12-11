# Обёртка над UI Automation: найти окно приложения, посмотреть дерево элементов,
# измерить их координаты, снять скриншот. Подключается через dot-source:
#
#   . tools\uia\uia.ps1
#   $win = Get-AppWindow
#   Show-Tree $win
#
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing

$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]

<#
.SYNOPSIS
Ждёт появления главного окна и возвращает его элемент автоматизации.
.DESCRIPTION
Ищет по идентификатору процесса, а не по заголовку: заголовок меняется на лету
(«Smart Fn Keys | Status: On»), да и у постороннего окна — например, у сессии
редактора с названием проекта — он может совпасть.
#>
function Get-AppWindow {
    param(
        [string] $ProcessName = 'SmartFnKeys',
        [int] $TimeoutSeconds = 15
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        $proc = Get-Process $ProcessName -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($proc) {
            $cond = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, [int]$proc.Id)
            $w = $AE::RootElement.FindFirst($TS::Children, $cond)
            if ($w) { return $w }
        }
        Start-Sleep -Milliseconds 500
    }

    throw "Окно процесса $ProcessName не найдено за $TimeoutSeconds с"
}

<#
.SYNOPSIS
Печатает дерево элементов с типом, AutomationId, именем и прямоугольником.
#>
function Show-Tree {
    param($Root, [int] $Depth = 0, [int] $MaxDepth = 6)

    if ($Depth -gt $MaxDepth) { return }

    foreach ($e in $Root.FindAll($TS::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
        $r = $e.Current.BoundingRectangle
        $rect = if ($r.IsEmpty -or $r.Width -eq 0) { '-' }
                else { '{0},{1} {2}x{3}' -f [int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height }

        '{0}- [{1}] id={2} name="{3}" rect={4}' -f ('  ' * $Depth),
            $e.Current.ControlType.ProgrammaticName.Replace('ControlType.', ''),
            $e.Current.AutomationId, $e.Current.Name, $rect

        Show-Tree -Root $e -Depth ($Depth + 1) -MaxDepth $MaxDepth
    }
}

<#
.SYNOPSIS
Ищет элемент по AutomationProperties.AutomationId.
#>
function Find-ById {
    param($Root, [string] $Id)

    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $Id)
    $Root.FindFirst($TS::Descendants, $cond)
}

<#
.SYNOPSIS
Выводит окно приложения на передний план.
.DESCRIPTION
Нужно перед снимком экрана. SetForegroundWindow из фонового процесса Windows
обычно игнорирует, а AppActivate по идентификатору процесса срабатывает.
#>
function Show-AppWindow {
    param($Window)

    $id = $Window.Current.ProcessId
    (New-Object -ComObject WScript.Shell).AppActivate($id) | Out-Null
    Start-Sleep -Milliseconds 800
}

<#
.SYNOPSIS
Сохраняет снимок окна в PNG.
.DESCRIPTION
Снимает с экрана по координатам окна, поэтому окно сначала выводится вперёд:
иначе в файл попадёт то, что лежит поверх.
#>
function Save-WindowShot {
    param($Window, [string] $Path)

    Show-AppWindow $Window

    $r = $Window.Current.BoundingRectangle
    $bmp = New-Object Drawing.Bitmap([int]$r.Width), ([int]$r.Height)
    $g = [Drawing.Graphics]::FromImage($bmp)
    try {
        $g.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $bmp.Size)
        $bmp.Save($Path, [Drawing.Imaging.ImageFormat]::Png)
    } finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}
