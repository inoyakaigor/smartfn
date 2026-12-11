# Пример сквозной проверки: открыть вкладку настроек, переключить галочку, убедиться,
# что вкладка с логами появилась, вернуть всё как было и снять скриншот.
#
#   pwsh -NoProfile -File tools\uia\check-settings-tab.ps1
#
# Приложение должно быть уже запущено.
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $PSCommandPath
. "$here\uia.ps1"

$win = Get-AppWindow

$tab = $win.FindFirst($TS::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Settings & Credits')))
if (-not $tab) { throw 'Вкладка Settings & Credits не найдена' }
$tab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
Start-Sleep -Seconds 1

$checkbox = Find-ById $win 'ShowLogsTabCheckBox'
if (-not $checkbox) { throw 'Чекбокс ShowLogsTabCheckBox не найден' }
$toggle = $checkbox.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
$before = $toggle.Current.ToggleState
"галочка «Show logs tab»: $before"

Show-AppWindow $win
$toggle.Toggle()
Start-Sleep -Seconds 1

$logs = $win.FindFirst($TS::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Logs')))
$shown = [bool]$logs
"после переключения вкладка Logs в дереве: $shown"

if ($shown -eq ($before -eq 'On')) {
    throw "Вкладка не отреагировала на переключение: было $before, вкладка видна = $shown"
}

# Возвращаем исходное состояние, иначе проверка меняет настройки пользователя.
$toggle.Toggle()
Start-Sleep -Seconds 1
"галочка возвращена в: $($toggle.Current.ToggleState)"

$shot = Join-Path ([System.IO.Path]::GetTempPath()) 'smartfnkeys-settings-tab.png'
Save-WindowShot $win $shot
"скриншот: $shot"
