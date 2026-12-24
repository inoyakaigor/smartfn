using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

using H.NotifyIcon;

using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

using SmartFnKeys.Hardware;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

using WinRT.Interop;

namespace SmartFnKeys {
	public sealed partial class MainWindow : Window {
		// Держим ссылки: AppWindow.SetIcon не владеет HICON — если Icon соберёт GC,
		// его финализатор вызовет DestroyIcon и иконка окна отвалится. Трей-иконку держим
		// по той же причине и освобождаем вместе с окном.
		private Icon? _windowIcon;
		private Icon? _trayIcon;

		// Константы из Win32 API
		private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
		private const uint WINEVENT_OUTOFCONTEXT = 0;

		private readonly FnLockFeature _fnLock = new();

		private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

		private static WinEventDelegate _delegate;
		private static IntPtr _hookHandle;

		private IntPtr _previousFocusedWindow = IntPtr.Zero;
		private string _previousFocusedTitle = "Unknown"; // Добавь это поле в начало класса
		ObservableCollection<WindowInfo> _settings = new ObservableCollection<WindowInfo>();

		// Лог в UI держим ограниченным: приложение живёт в трее сутками, без лимита
		// туда набегают десятки тысяч строк.
		private const int LogBufferLimit = 2000;
		// Подрезаем буфер с запасом: иначе после выхода на лимит каждая строка требовала бы
		// полной пересборки текста в TextBox, а это ~200 КБ на строку.
		private const int LogBufferSlack = 200;
		private readonly Queue<string> _logBuffer = new();
		private ScrollViewer? _logScrollViewer;
		// Текст в TextBox отстал от буфера: вкладка была скрыта или буфер подрезали спереди.
		private bool _logTextStale;

		// Пользователь выбрал «Exit»: закрытие окна больше не нужно перехватывать.
		private bool _exiting;

		// Сквозной номер события — объединяет все decision-log записи одного действия
		// (смена фокуса, добавление правила, переключение тумблера в UI и т.п.), чтобы
		// агент/человек мог восстановить всю цепочку по одному eventId.
		private int _focusEventCounter;

		// Удалённые правила держим до истечения таймера: Undo возвращает их на те же места.
		// Стек, а не одно поле: два удаления подряд перетирали первое, и вернуть его было
		// уже нельзя, хотя тост на экране ещё висел.
		private readonly Stack<(WindowInfo Rule, int Index)> _deletedRules = new();
		private DispatcherTimer? _undoTimer;
		private const int UndoTimeoutSeconds = 7;

		private int NewEventId() => Interlocked.Increment(ref _focusEventCounter);

		private static readonly SemaphoreSlim DecisionLogLock = new(1, 1);
		private static readonly string DecisionLogDirectory = AppPaths.DataDirectory;
		private static readonly string DecisionLogPath = AppPaths.DecisionLogFile;
		private const long DecisionLogMaxBytes = 5 * 1024 * 1024;
		private static readonly JsonSerializerOptions DecisionLogJsonOptions = new(DecisionLogContext.Default.Options) {
			Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
			TypeInfoResolver = DecisionLogContext.Default
		};

		// Список классов окон Windows, которые мы полностью игнорируем
		private static readonly HashSet<string> SystemWindowClasses = new(StringComparer.OrdinalIgnoreCase)
		{
			"Shell_TrayWnd",          // Сама панель задач (Taskbar)
			"Shell_SecondaryTrayWnd", // Панель задач на втором/третьем мониторе
			"Progman",                // Главный слой Рабочего стола (Program Manager)
			"WorkerW",                // Живые обои или активный слой Рабочего стола
			"Windows.UI.Core.CoreWindow", // Меню Пуск, панель уведомлений, системные UI-контейнеры
			"EdgeUiInputTopWndClass", // Панели жестов Windows
			"Button",                  // Кнопка "Пуск" (в некоторых версиях Windows имеет свой хэндл)
			"MultitaskingViewFrame",      // Интерфейс "Представление задач" (Task View / Alt+Tab в Win 10/11)
			"TaskSwitcherWnd",            // Классический старый Alt+Tab контейнер
			"DirectUIHWND",                // Иногда используется в старых системных диалогах
			"NotifyIconOverflowWindow"  // окошко трея со всеми иконками
		};

		public ICommand TrayIconCommand { get; }
		public ICommand MenuOpenCommand { get; }
		public ICommand MenuHideCommand { get; }
		public ICommand MenuExitCommand { get; }

		public string AppVersion => $"Version {Assembly.GetExecutingAssembly().GetName().Version}";
		public MainWindow() {
			// Создаем команду, которая будет срабатывать при клике на иконку
			var command = new Microsoft.UI.Xaml.Input.StandardUICommand();
			command.ExecuteRequested += (s, e) => {
				DispatcherQueue.TryEnqueue(() => {
					this.Activate();
				});
			};
			TrayIconCommand = command;

			// --- ДОБАВЛЯЕМ КОМАНДУ "ОТКРЫТЬ ОКНО" ---
			var openCommand = new Microsoft.UI.Xaml.Input.StandardUICommand();
			openCommand.ExecuteRequested += (s, e) => {
				DispatcherQueue.TryEnqueue(() => {
					this.Activate(); // Принудительно выводим окно на экран
				});
			};
			MenuOpenCommand = openCommand;

			// --- ДОБАВЛЯЕМ КОМАНДУ "Закрыть ОКНО" ---
			var hideCommand = new Microsoft.UI.Xaml.Input.StandardUICommand();
			hideCommand.ExecuteRequested += (s, e) => {
				DispatcherQueue.TryEnqueue(() => {
					this.AppWindow.Hide();
				});
			};
			MenuHideCommand = hideCommand;

			// --- ДОБАВЛЯЕМ КОМАНДУ "ВЫХОД" ---
			var exitCommand = new Microsoft.UI.Xaml.Input.StandardUICommand();
			exitCommand.ExecuteRequested += (s, e) => {
				_exiting = true;
				StopListening(); // Снимаем хуки
				Microsoft.UI.Xaml.Application.Current.Exit(); // Корректно закрываем приложение
			};
			MenuExitCommand = exitCommand;

			// Крестик у видимого окна — это «свернуть в трей»: приложение продолжает работать.
			// Но закрытие уже спрятанного окна приходит не от пользователя: так просят
			// завершиться Restart Manager (CloseApplications=yes в инсталляторе) и «Снять
			// задачу». Раньше отменялось и это, поэтому установка поверх работающей копии
			// упиралась в занятый SmartFnKeys.exe, а build.ps1 приходилось звать Kill().
			AppWindow.Closing += (s, e) => {
				if (_exiting || !AppWindow.IsVisible) {
					StopListening();
					return;
				}

				e.Cancel = true;
				AppWindow.Hide();
			};

			// --- ДОБАВЬ ЭТОТ БЛОК НИЖЕ ДЛЯ ПЕРЕХВАТА КНОПКИ "СВЕРНУТЬ" ---
			AppWindow.Changed += (s, e) =>
			{
				// Проверяем, изменилось ли состояние отображения окна
				if (!e.DidPresenterChange) {
					return;
				}
				// Если окно попытались свернуть
				if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter overlappedPresenter &&
					overlappedPresenter.State == Microsoft.UI.Windowing.OverlappedPresenterState.Minimized) {
					// 1. Сначала восстанавливаем внутреннее состояние окна из "минимизированного",
					// чтобы при следующем открытии оно не появилось свернутым на панели задач.
					overlappedPresenter.Restore();

					// 2. Полностью скрываем его с экрана и панели задач в трей.
					AppWindow.Hide();

					LogDecision(NewEventId(), "window-minimized-to-tray", "Minimized to the tray.");
				}
			};

			InitializeComponent();
			// Тень рисуется только при ненулевом Z. В XAML это свойство не задать:
			// XamlCompiler из WindowsAppSDK 2.0 падает на Vector3 в атрибуте без диагностики.
			UndoDeleteBar.Translation = new System.Numerics.Vector3(0, 0, 32);

			// Ошибка записи настроек должна попадать на вкладку Logs и в decision-log:
			// Debug.WriteLine внутри Settings в релизной сборке не существует.
			Settings.ReportError = WriteLog;

			SetIcons();
			// ItemsSource назначает только LoadSettings: при двух назначениях подряд список
			// успевает построиться на пустой коллекции, и x:Bind не доставляет значение
			// в CheckBox.IsChecked (bool?) — чекбокс остаётся в неопределённом состоянии.
			LoadSettings();
			StartListening();
			// Подписываемся на закрытие окна
			Closed += MainWindow_Closed;
		}


		private void MainWindow_Closed(object sender, WindowEventArgs args) {
			// ОСТАНОВКА ХУКА: Обязательно снимаем системный хук при выходе
			StopListening();

			// Трей-иконку убираем раньше, чем освобождаем HICON: Shell_NotifyIcon держит
			// хендл, и без Dispose в области уведомлений остаётся мёртвый значок, который
			// исчезает только когда по нему проведут мышью.
			MyTrayIcon.Dispose();

			_windowIcon?.Dispose();
			_trayIcon?.Dispose();
		}

		private void SetIcons() {
			// Имя ресурса задаётся через LogicalName в csproj и регистрозависимо.
			const string iconResourceName = "SmartFn.ico";

			try {
				using var stream = typeof(App).Assembly.GetManifestResourceStream(iconResourceName)
					?? throw new InvalidOperationException($"Resource '{iconResourceName}' is missing from the assembly");

				_windowIcon = new Icon(stream);
				AppWindow.SetIcon(Win32Interop.GetIconIdFromIcon(_windowIcon.Handle));

				stream.Position = 0;

				_trayIcon = new Icon(stream, 16, 16);
				MyTrayIcon.Icon = _trayIcon;
			} catch (Exception ex) {
				LogDecision(NewEventId(), "icon-set-failed", $"Could not set the icon: {ex.Message}",
					new DecisionLogEntry { ExceptionType = ex.GetType().Name, ExceptionMessage = ex.Message });
			}
		}

		private async void LoadCurrentState() {
			if (WinRT.Interop.WindowNative.GetWindowHandle(this) == IntPtr.Zero) {
				return;
			}

			try {
				var state = await _fnLock.GetStateAsync();
				Title = $"Smart Fn Keys | Status: {state}";
			} catch (Exception ex) {
				// Окно уже закрывается — писать в Title нечего и некуда: обращение к
				// разрушенному окну бросит COMException прямо отсюда, из catch в async void,
				// то есть уронит процесс в крэш-диалог. Условие раньше было перевёрнуто,
				// и получалось ровно наоборот: при живом окне ошибка молча терялась.
				if (WinRT.Interop.WindowNative.GetWindowHandle(this) == IntPtr.Zero) {
					return;
				}

				Title = $"Smart Fn Keys | Error: {ex.Message}";
			}
		}

		[DllImport("user32.dll")]
		public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

		public void StartListening() {
			_delegate = new WinEventDelegate(WinEventProc);

			_hookHandle = SetWinEventHook(
				EVENT_SYSTEM_FOREGROUND,
				EVENT_SYSTEM_FOREGROUND,
				IntPtr.Zero,
				_delegate,
				0, 0,
				WINEVENT_OUTOFCONTEXT
			);

			if (_hookHandle == IntPtr.Zero) {
				// Без хука приложение не узнаёт о смене фокуса: висит в трее, показывает
				// правила и не делает ничего. Снаружи это неотличимо от «программа не
				// работает», а причина до сих пор была видна только под отладчиком.
				LogDecision(NewEventId(), "hook-failed",
					"Could not install the foreground window hook. Fn Lock will not switch automatically.");

				// 0x30 = MB_ICONWARNING. Диалог, а не только запись в логе: вкладка с логами
				// скрыта по умолчанию, и никто не пойдёт её включать, не зная, что что-то сломалось.
				App.MessageBox(IntPtr.Zero,
					"Smart Fn Keys could not install the system hook that tracks the focused window.\n\n" +
					"The app keeps running, but Fn Lock will not switch by itself. Restarting the app usually helps.\n\n" +
					$"Details: {DecisionLogPath}",
					"Smart Fn Keys", 0x30);

				return;
			}

			LogDecision(NewEventId(), "hook-started", $"Foreground window hook is active (handle {_hookHandle}).");
		}

		public void StopListening() {
			// Проверяем, что хук действительно был запущен
			if (_hookHandle != IntPtr.Zero) {
				// Говорим Windows: "Убери этот хук, мы закрываемся"
				bool success = UnhookWinEvent(_hookHandle);

				if (success) {
					Debug.WriteLine("Хук успешно снят.");
					_hookHandle = IntPtr.Zero; // Обнуляем, чтобы не снять повторно
				}
			}
		}

		[DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
		private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

		[DllImport("user32.dll", SetLastError = true)]
		private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

		private const int GWL_EXSTYLE = -20;
		private const int WS_EX_TOOLWINDOW = 0x00000080;

		private void WinEventProc(IntPtr hWinEventHook, uint eventType, IntPtr hWnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime) {
			// idObject == 0 означает, что событие произошло с самим окном, а не с его элементами
			if (idObject != 0) {
				return;
			}

			// Получаем хэндл главного окна вашего приложения (WinRT / WinUI 3 способ)
			IntPtr myWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);

			if (hWnd == myWindowHandle) {
				// Пользователь переключился на окно вашей утилиты. Игнорируем.
				LogDecision(NewEventId(), "own-window-skip", "[Skipped] Own window", new DecisionLogEntry { Hwnd = hWnd.ToInt64() });
				return;
			}

			if (eventType == EVENT_SYSTEM_FOREGROUND) {
				ProcessWindows(hWnd, NewEventId());
			}
		}

		// Импорт функций Windows API
		[DllImport("user32.dll")]
		private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

		[DllImport("user32.dll")]
		private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

		// Применяет состояние Fn, только если окно всё ещё в фокусе.
		// Без этой проверки обработчики гонятся: Disable() ждёт подтверждения от драйвера до ~500 мс,
		// и за это время следующее событие фокуса успевает записать своё состояние поверх.
		private async Task ApplyFnStateAsync(IntPtr hWnd, int eventId, bool enable, List<DecisionLogEntry> pending, bool force = false) {
			if (!force && WindowsList.GetForegroundWindow() != hWnd) {
				// Аномалия: пишем сразу, минуя буфер, даже если состояние не менялось.
				LogDecision(eventId, "stale-event", $"Window is no longer focused, leaving Fn as it is (enable={enable})",
					new DecisionLogEntry { Hwnd = hWnd.ToInt64(), IsFnActive = enable });
				return;
			}

			// Если Fn уже в нужном состоянии — ни драйвер не трогаем, ни лог не засоряем.
			// Сверяемся с самим драйвером, а не с запомненным значением: пользователь мог
			// переключить Fn вручную, мимо приложения.
			if (await _fnLock.GetCurrentState() == enable) {
				pending.Clear();
				return;
			}

			var confirmed = enable
				? await _fnLock.Enable()
				: await _fnLock.Disable();

			// Подтверждение от драйвера занимает до ~500 мс, за это время фокус мог уйти.
			// Переключение уже применено и откатывать его здесь нечем — следующее событие
			// поставит своё значение (обращения к драйверу сериализованы в FnLockFeature).
			// Но в логе это должно быть видно, иначе расхождение выглядит необъяснимым.
			if (!force && WindowsList.GetForegroundWindow() != hWnd) {
				LogDecision(eventId, "stale-after-apply",
					$"Focus moved away while the driver was confirming the switch (enable={enable})",
					new DecisionLogEntry { Hwnd = hWnd.ToInt64(), IsFnActive = enable });
			}

			if (!confirmed) {
				// Драйвер не подтвердил переключение за отведённые попытки. Пишем явно:
				// иначе в логе осталось бы rule-applied, и расхождение с реальной
				// клавиатурой выглядело бы необъяснимым.
				LogDecision(pending, eventId, "fn-state-not-confirmed",
					$"Driver did not confirm the Fn switch (enable={enable})",
					new DecisionLogEntry { Hwnd = hWnd.ToInt64(), IsFnActive = enable });
			}

			_ = AppendDecisionLogAsync(pending.ToArray());
			pending.Clear();
		}

		// async void: исключение отсюда поймать некому, оно уронит процесс. Драйвер Lenovo
		// может перестать отвечать в любой момент (а на не-Lenovo его нет вовсе), поэтому
		// вся работа идёт в Task-методе под try, а наружу торчит только эта обёртка.
		private async void ProcessWindows(IntPtr hWnd, int eventId, string reason = "focus-changed", bool forceRecheck = false) {
			try {
				await ProcessWindowsAsync(hWnd, eventId, reason, forceRecheck);
			} catch (Exception ex) {
				LogDecision(eventId, "process-windows-failed", $"Window handling stopped on an error: {ex.Message}",
					new DecisionLogEntry {
						Hwnd = hWnd.ToInt64(),
						Reason = reason,
						ExceptionType = ex.GetType().Name,
						ExceptionMessage = ex.Message
					});
			}
		}

		private async Task ProcessWindowsAsync(IntPtr hWnd, int eventId, string reason, bool forceRecheck) {
			// Записи этого события копятся здесь: в файл уйдут, только если состояние Fn изменится.
			var pending = new List<DecisionLogEntry>();


			StringBuilder titleBuilder = new StringBuilder(256);
			WindowsList.GetWindowText(hWnd, titleBuilder, 256);
			string title = titleBuilder.ToString();

			string titleShort = title.Trim();
			titleShort = titleShort.Length > 40 ? titleShort[..40] : titleShort;

			// Сравниваем не только хэндл, но и заголовок: у браузера вкладки живут в одном окне,
			// и при переключении вкладки правило нужно выбрать заново. По одному хэндлу мы
			// выходили раньше времени и оставляли Fn от предыдущего приложения.
			// forceRecheck нужен, когда правило меняется программно (например, только что добавлено)
			// и его нужно применить к уже сфокусированному окну, а не только к следующей смене фокуса.
			if (!forceRecheck && _previousFocusedWindow == hWnd && _previousFocusedTitle == titleShort) {
				LogDecision(pending, eventId, "same-window", $"Same window {titleShort}",
					new DecisionLogEntry { Hwnd = hWnd.ToInt64(), Title = titleShort, Reason = reason });
				return;
			}

			// Узнаём класс окна через Win32 API
			StringBuilder classBuilder = new StringBuilder(256);
			GetClassName(hWnd, classBuilder, classBuilder.Capacity);
			string className = classBuilder.ToString();

			// ФИЛЬТР 0: Служебные окна оболочки (трей, Alt+Tab, флайауты громкости и батареи)
			// помечены WS_EX_TOOLWINDOW и не имеют кнопки на панели задач. Состояние Fn не трогаем
			// вообще и не запоминаем такое окно как предыдущее: клик по трею не должен ничего менять,
			// а возврат в исходное окно должен обработаться как обычная смена фокуса.
			if ((GetWindowLong(hWnd, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0) {
				LogDecision(pending, eventId, "tool-window-skipped", $"[Skipped] Shell tool window: {className}",
					new DecisionLogEntry { Hwnd = hWnd.ToInt64(), Title = titleShort, ClassName = className, Reason = reason });

				// Забываем предыдущее окно, иначе возврат в него попадёт в проверку
				// same-window выше и выйдет, не применив правило, — то есть обещание в
				// комментарии не выполнялось.
				_previousFocusedWindow = IntPtr.Zero;
				_previousFocusedTitle = "Unknown";
				return;
			}

			_previousFocusedWindow = hWnd;

			// ФИЛЬТР 1: Если класс системный — мгновенно выходим, не тратя ресурсы на заголовки и процессы
			if (SystemWindowClasses.Contains(className)) {
				LogDecision(pending, eventId, "system-class-filtered", $"[Off] System class: {className}",
					new DecisionLogEntry { Hwnd = hWnd.ToInt64(), Title = titleShort, ClassName = className, Reason = reason });
				await ApplyFnStateAsync(hWnd, eventId, false, pending, forceRecheck);
				return;
			}

			// Фильтр В: Исключаем другие системные интерфейсы Windows 10/11
			string? processName = GetProcessNameByHWnd(hWnd);

			if (processName == null) {
				LogDecision(pending, eventId, "process-name-unavailable", "[Off] Process name is unavailable",
					new DecisionLogEntry { Hwnd = hWnd.ToInt64(), Title = titleShort, ClassName = className, Reason = reason });
				await ApplyFnStateAsync(hWnd, eventId, false, pending, forceRecheck);
				return;
			}

			if (processName.Equals("StartMenuExperienceHost.exe", StringComparison.OrdinalIgnoreCase) ||
				processName.Equals("SearchHost.exe", StringComparison.OrdinalIgnoreCase) ||
				processName.Equals("UserSSCtrl.exe", StringComparison.OrdinalIgnoreCase) ||
				processName.Equals("ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase)) {
				LogDecision(pending, eventId, "system-exe-filtered", $"[Off] System exe: {processName}",
					new DecisionLogEntry { Hwnd = hWnd.ToInt64(), ProcessName = processName, Title = titleShort, Reason = reason });
				await ApplyFnStateAsync(hWnd, eventId, false, pending, forceRecheck);
				return;
			}

			bool currentState = await _fnLock.GetCurrentState();

			LogDecision(pending, eventId, "focus-changed",
				$"\n[Focus changed] {processName} | Window: {_previousFocusedTitle} → {titleShort}; current state {currentState}",
				new DecisionLogEntry { Hwnd = hWnd.ToInt64(), ProcessName = processName, PreviousTitle = _previousFocusedTitle, Title = titleShort, CurrentFnLockOn = currentState, Reason = reason });

			_previousFocusedTitle = titleShort;

			GetWindowThreadProcessId(hWnd, out uint processId);

			string? exePath = null;

			try {
				using (Process proc = Process.GetProcessById((int)processId)) {
					processName = proc.MainModule?.ModuleName ?? processName;
					exePath = proc.MainModule?.FileName;
				}
			} catch {
				// Игнорируем процессы, к которым нет доступа (системные) — оставляем ранее определённое имя.
			}

			var resolution = RuleResolver.Resolve(_settings, processName, title);
			var rule = resolution.Rule;

			LogDecision(pending, eventId, "rule-lookup",
				$"Rule lookup for {processName}: {resolution.Candidates.Count} candidates, picked: {(string.IsNullOrEmpty(rule?.Title) ? "(no title)" : rule.Title)}",
				new DecisionLogEntry { ProcessName = processName, Title = titleShort, Candidates = resolution.Candidates.ToList(), MatchedRuleTitle = rule?.Title });

			if (rule is not null)
				BackfillRulePath(rule, exePath, eventId, pending);

			switch (resolution.Decision) {
				case FnDecision.LeaveAsIs:
					LogDecision(pending, eventId, "rule-inactive", $"Rule for {rule!.ProcessName} is switched off by the user (IsRuleActive == false)",
						new DecisionLogEntry { ProcessName = rule.ProcessName, RuleTitle = rule.Title });
					return;

				case FnDecision.Disable when rule is null:
					LogDecision(pending, eventId, "rule-not-found", $"No rule for {processName} -> turning Fn off",
						new DecisionLogEntry { ProcessName = processName, Title = titleShort });
					await ApplyFnStateAsync(hWnd, eventId, false, pending, forceRecheck);
					return;

				default:
					var enable = resolution.Decision == FnDecision.Enable;

					LogDecision(pending, eventId, "rule-applied",
						$"Applying rule: {rule!.ProcessName} | title=\"{rule.Title}\" | IsFnActive={rule.IsFnActive}",
						new DecisionLogEntry { ProcessName = rule.ProcessName, RuleTitle = rule.Title, IsFnActive = rule.IsFnActive });

					await ApplyFnStateAsync(hWnd, eventId, enable, pending, forceRecheck);
					break;
			}

			LoadCurrentState();
		}


		/// <summary>
		/// Правила, созданные до появления FullPath, хранят пустой путь: иконку взять неоткуда,
		/// и сами по себе они не вылечатся — путь заполняется только диалогом добавления правила.
		/// Окно в фокусе — момент, когда путь заведомо известен, поэтому дозаполняем здесь.
		/// </summary>
		private void BackfillRulePath(WindowInfo rule, string? exePath, int eventId, List<DecisionLogEntry> pending) {
			if (string.IsNullOrWhiteSpace(exePath) || !string.IsNullOrWhiteSpace(rule.FullPath))
				return;

			rule.FullPath = exePath;
			// Хук приходит на UI-поток, поэтому BitmapImage можно создавать прямо здесь.
			rule.AppIcon = IconCache.Load(rule.ProcessName, exePath);

			LogDecision(pending, eventId, "rule-path-backfilled",
				$"Path restored for rule {rule.ProcessName}: {exePath}",
				new DecisionLogEntry { ProcessName = rule.ProcessName, RuleTitle = rule.Title });

			Settings.SaveSettingsDebounced(_settings.ToList());
		}

		private void DeleteRule(object sender, RoutedEventArgs e) {
			if (sender is not FrameworkElement { DataContext: WindowInfo rule })
				return;

			_deletedRules.Push((rule, _settings.IndexOf(rule)));
			_settings.Remove(rule);

			ShowUndoBar();

			LogDecision(NewEventId(), "rule-deleted",
				$"Rule {rule.ProcessName} (title=\"{rule.Title}\") deleted by the user",
				new DecisionLogEntry { ProcessName = rule.ProcessName, RuleTitle = rule.Title });

			Settings.SaveSettingsDebounced(_settings.ToList());
		}

		/// <summary>
		/// InfoBar — не тост: сам он не закрывается и висел бы до клика по крестику.
		/// Поэтому прячем его по таймеру, и вместе с ним истекает возможность отменить.
		/// </summary>
		private void ShowUndoBar() {
			UndoDeleteBar.Message = _deletedRules.Count > 1
				? $"Deleted {_deletedRules.Count} rules"
				: $"Deleted rule for {_deletedRules.Peek().Rule.ProcessName}";

			UndoDeleteBar.IsOpen = true;

			_undoTimer ??= CreateUndoTimer();
			_undoTimer.Stop();
			_undoTimer.Start();
		}

		private DispatcherTimer CreateUndoTimer() {
			var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(UndoTimeoutSeconds) };

			timer.Tick += (s, e) => {
				timer.Stop();
				UndoDeleteBar.IsOpen = false;
				_deletedRules.Clear();
			};

			return timer;
		}

		private void UndoDelete(object sender, RoutedEventArgs e) {
			_undoTimer?.Stop();

			if (_deletedRules.Count == 0) {
				UndoDeleteBar.IsOpen = false;
				return;
			}

			var (rule, index) = _deletedRules.Pop();

			// Список мог измениться, пока бар был открыт, поэтому позицию ограничиваем.
			_settings.Insert(Math.Clamp(index, 0, _settings.Count), rule);

			LogDecision(NewEventId(), "rule-delete-undone",
				$"Deletion of rule {rule.ProcessName} undone by the user",
				new DecisionLogEntry { ProcessName = rule.ProcessName, RuleTitle = rule.Title });

			Settings.SaveSettingsDebounced(_settings.ToList());

			// Удалений могло быть несколько — оставляем бар, пока есть что возвращать.
			if (_deletedRules.Count > 0) {
				ShowUndoBar();
			} else {
				UndoDeleteBar.IsOpen = false;
			}
		}

		/// <summary>
		/// Порядок правил — это приоритет, а не оформление: среди правил одного процесса
		/// RuleResolver берёт первое подходящее по заголовку. Поэтому новый порядок надо
		/// сохранить так же, как любое другое изменение правила.
		/// </summary>
		private void RulesReordered(object sender, DragItemsCompletedEventArgs args) {
			if (args.DropResult != Windows.ApplicationModel.DataTransfer.DataPackageOperation.Move)
				return;

			var moved = args.Items.OfType<WindowInfo>().FirstOrDefault();

			LogDecision(NewEventId(), "rules-reordered",
				$"Rule {moved?.ProcessName} moved to position {(moved is null ? -1 : _settings.IndexOf(moved))}",
				new DecisionLogEntry { ProcessName = moved?.ProcessName, RuleTitle = moved?.Title });

			Settings.SaveSettingsDebounced(_settings.ToList());
		}

		public void WindowsListView_ToggleChanged(object sender, RoutedEventArgs e) {
			if (sender is not ToggleSwitch toggleSwitch)
				return;

			if (toggleSwitch.DataContext is WindowInfo rule) {
				rule.IsFnActive = toggleSwitch.IsOn;

				LogDecision(NewEventId(), "rule-fn-active-toggled",
					$"Fn state on match for rule {rule.ProcessName} is now: {(rule.IsFnActive ? "on" : "off")}",
					new DecisionLogEntry { ProcessName = rule.ProcessName, RuleTitle = rule.Title, IsFnActive = rule.IsFnActive });
			}

			Settings.SaveSettingsDebounced(_settings.ToList());
		}

		public void SaveSettings(object sender, TextChangedEventArgs e) {
			Settings.SaveSettingsDebounced(_settings.ToList());
		}

		private async void LoadSettings() {
			List<WindowInfo>? savedSettings;

			try {
				savedSettings = await Settings.LoadSettings();
			} catch (UnsupportedSettingsVersionException ex) {
				// Читать файл мы не умеем, а работа приложения означала бы запись в него:
				// любое изменение правила затёрло бы настройки более новой сборки.
				App.MessageBox(IntPtr.Zero,
					$"{ex.Message}\n\nUpdate Smart Fn Keys or remove {AppPaths.SettingsFile}.",
					"Smart Fn Keys", 0x10);

				Application.Current.Exit();
				return;
			} catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) {
				// Файл есть, но прочитать его не вышло. Продолжать нельзя по той же причине,
				// что и с неизвестной версией: пустой список на экране выглядел бы как
				// «правил нет», и первое же сохранение затёрло бы файл пользователя.
				App.MessageBox(IntPtr.Zero,
					$"Smart Fn Keys could not read its settings file:\n\n{AppPaths.SettingsFile}\n\n{ex.Message}\n\nFix or remove the file, then start the app again.",
					"Smart Fn Keys", 0x10);

				Application.Current.Exit();
				return;
			}

			_settings = new ObservableCollection<WindowInfo>(savedSettings ?? new List<WindowInfo>());
			WindowsListView.ItemsSource = _settings;

			ApplyShowLogsTab(Settings.ShowLogsTab);
		}

		private void ShowLogsTabChanged(object sender, RoutedEventArgs e) {
			var show = ShowLogsTabCheckBox.IsChecked == true;

			Settings.ShowLogsTab = show;
			ApplyShowLogsTab(show);

			LogDecision(NewEventId(), "show-logs-tab-changed",
				$"Logs tab is now {(show ? "visible" : "hidden")}");

			Settings.SaveSettingsDebounced(_settings.ToList());
		}

		private void ApplyShowLogsTab(bool show) {
			ShowLogsTabCheckBox.IsChecked = show;
			LogsTab.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

			// Скрытая вкладка может остаться выбранной, и тогда окно покажет пустоту.
			if (!show && ReferenceEquals(MainTabView.SelectedItem, LogsTab))
				MainTabView.SelectedItem = RulesTab;

			// Пока вкладка была скрыта, WriteLog копил строки только в буфере.
			if (show && _logTextStale)
				RenderWholeLog();
		}


		private async void AddRule(object sender, RoutedEventArgs e) {
			// Создаем экземпляр нашего списка процессов
			var picker = new ProcessPickerContent();

			// Создаем диалоговое окно
			ContentDialog dialog = new ContentDialog {
				Title = "Add new rule",
				Content = picker,
				PrimaryButtonText = "Add new rule",
				CloseButtonText = "Cancel",
				MinWidth = 1000,
				XamlRoot = Content.XamlRoot,
				FullSizeDesired = false
			};

			// ХАК: Переопределяем встроенные ограничения размера WinUI 3
			dialog.Resources["ContentDialogMaxWidth"] = 800; // Укажите нужную ширину
															 //dialog.Resources["ContentDialogMaxHeight"] = 800;  // Укажите нужную высоту

			var result = await dialog.ShowAsync();

			// Если нажата кнопка "Добавить" и процесс выбран
			if (result == ContentDialogResult.Primary && picker.SelectedProcess != null) {
				var newRule = picker.SelectedProcess;
				newRule.IsFnActive = true;
				newRule.IsRuleActive = true;

				_settings.Add(newRule);

				LogDecision(NewEventId(), "rule-added",
					$"Rule added: {newRule.ProcessName} (title=\"{newRule.Title}\")",
					new DecisionLogEntry { ProcessName = newRule.ProcessName, RuleTitle = newRule.Title, IsFnActive = newRule.IsFnActive, IsRuleActive = newRule.IsRuleActive });

				// Сохраняем новое правило на диск
				await Settings.SaveSettings(_settings.ToList());

				// Применяем правило к текущему окну, если оно соответствует новому правилу.
				// forceRecheck: true — иначе ProcessWindows сразу выйдет по проверке "то же самое окно",
				// т.к. _previousFocusedWindow уже равен текущему hWnd.
				if (_previousFocusedWindow != IntPtr.Zero) {
					ProcessWindows(_previousFocusedWindow, NewEventId(), "rule-added-recheck", forceRecheck: true);
				}
			}
		}

		// Биндинг IsChecked — TwoWay, как у ToggleSwitch в соседней колонке: он и пишет
		// значение в модель. Обработчик оставлен ради сохранения на диск, его присваивание
		// при этом холостое. С OneWay чекбокс после переиспользования строки списка
		// оставался со значением по умолчанию — а у IsChecked оно null, то есть
		// «неопределённое состояние». У ToggleSwitch IsOn имеет тип bool, третьего
		// состояния у него нет, поэтому та же ошибка на нём не видна.
		private void RuleStatus_Clicked(object sender, RoutedEventArgs e) {
			var checkbox = sender as CheckBox;
			// DataContext содержит твой объект WindowInfo для этой строки
			var rule = checkbox.DataContext as WindowInfo;

			if (rule == null) {
				LogDecision(NewEventId(), "rule-status-toggle-error", "Could not tell which rule the checkbox belongs to");
				return;
			}

			rule.IsRuleActive = checkbox.IsChecked == true;

			LogDecision(NewEventId(), "rule-active-toggled",
				$"Rule for {rule.ProcessName} is now IsRuleActive={rule.IsRuleActive}",
				new DecisionLogEntry { ProcessName = rule.ProcessName, RuleTitle = rule.Title, IsRuleActive = rule.IsRuleActive });

			Settings.SaveSettingsDebounced(_settings.ToList());
		}


		public void WriteLog(string message) {
			var line = $"[{DateTime.Now:HH:mm:ss}] {message}";

			DispatcherQueue.TryEnqueue(() => {
				_logBuffer.Enqueue(line);

				if (_logBuffer.Count > LogBufferLimit + LogBufferSlack) {
					while (_logBuffer.Count > LogBufferLimit) {
						_logBuffer.Dequeue();
					}

					_logTextStale = true;
				}

				// Вкладка скрыта по умолчанию. Пока её не видно, ни текст, ни разметку
				// трогать незачем: раньше каждая строка пересобирала весь буфер и дёргала
				// UpdateLayout ради TextBox, которого нет на экране.
				if (LogsTab.Visibility != Visibility.Visible) {
					_logTextStale = true;
					return;
				}

				if (_logTextStale) {
					RenderWholeLog();
				} else {
					LogsTextBox.Text = LogsTextBox.Text.Length == 0
						? line
						: LogsTextBox.Text + Environment.NewLine + line;

					ScrollLogToEnd();
				}
			});
		}

		private void RenderWholeLog() {
			LogsTextBox.Text = string.Join(Environment.NewLine, _logBuffer);
			_logTextStale = false;
			ScrollLogToEnd();
		}

		// Автоскролл: у ReadOnly TextBox без фокуса ни Select, ни ScrollIntoView не
		// двигают содержимое, поэтому берём ScrollViewer из его шаблона напрямую.
		// Шаблон применяется не сразу, так что ищем, пока не найдём.
		private void ScrollLogToEnd() {
			_logScrollViewer ??= FindScrollViewer(LogsTextBox);

			if (_logScrollViewer is null) {
				return;
			}

			// Без UpdateLayout ExtentHeight ещё не знает о только что заданном тексте.
			LogsTextBox.UpdateLayout();
			_logScrollViewer.ChangeView(null, _logScrollViewer.ExtentHeight, null, true);
		}

		private static ScrollViewer? FindScrollViewer(DependencyObject root) {
			int count = VisualTreeHelper.GetChildrenCount(root);

			for (int i = 0; i < count; i++) {
				DependencyObject child = VisualTreeHelper.GetChild(root, i);

				if (child is ScrollViewer scrollViewer) {
					return scrollViewer;
				}

				ScrollViewer? found = FindScrollViewer(child);

				if (found is not null) {
					return found;
				}
			}

			return null;
		}

		// Записывает один шаг принятия решения одновременно в UI-лог (человеку) и в
		// Лог собирается в любой конфигурации, не только в DEBUG. Раньше вся эта пара
		// методов компилировалась в пустоту вне отладочной сборки, то есть у пользователя
		// не было ни вкладки с содержимым, ни файла — ровно там, где разбирать проблему
		// нечем, кроме них. Вкладка и так скрыта по умолчанию, платить за неё нечем.
		//
		// ponytail: файл растёт без ограничения. Запись идёт только при смене состояния Fn,
		// так что это единицы мегабайт в год; появится жалоба — добавить ротацию по размеру.
		//
		// decision-log.jsonl на диске (для последующего разбора агентом/скриптом): одна
		// строка = один JSON-объект с eventId, stage и произвольными структурированными данными.
		// Все decision-log записи одного переключения фокуса используют общий eventId,
		// так что по нему можно восстановить всю цепочку "почему правило не сработало".
		// Запись в буфер события: уйдёт в файл только если событие изменит состояние Fn.
		private void LogDecision(List<DecisionLogEntry> pending, int eventId, string stage, string humanMessage, DecisionLogEntry? details = null) {
			WriteLog(humanMessage);

			pending.Add((details ?? new DecisionLogEntry()) with {
				Ts = DateTime.Now.ToString("O"),
				EventId = eventId,
				Stage = stage,
				Message = humanMessage
			});
		}

		private void LogDecision(int eventId, string stage, string humanMessage, DecisionLogEntry? details = null) {
			WriteLog(humanMessage);

			var entry = (details ?? new DecisionLogEntry()) with {
				Ts = DateTime.Now.ToString("O"),
				EventId = eventId,
				Stage = stage,
				Message = humanMessage
			};

			_ = AppendDecisionLogAsync(entry);
		}

		private Task AppendDecisionLogAsync(DecisionLogEntry entry) => AppendDecisionLogAsync(new[] { entry });

		private async Task AppendDecisionLogAsync(IReadOnlyList<DecisionLogEntry> entries) {
			if (entries.Count == 0)
				return;

			try {
				var json = string.Concat(entries.Select(e => JsonSerializer.Serialize(e, DecisionLogJsonOptions) + Environment.NewLine));

				await DecisionLogLock.WaitAsync().ConfigureAwait(false);
				try {
					Directory.CreateDirectory(DecisionLogDirectory);

					// Простая защита от бесконечного роста файла при работе в фоне неделями.
					if (File.Exists(DecisionLogPath) && new FileInfo(DecisionLogPath).Length > DecisionLogMaxBytes)
						File.Move(DecisionLogPath, DecisionLogPath + ".old", true);

					await File.AppendAllTextAsync(DecisionLogPath, json).ConfigureAwait(false);
				} finally {
					DecisionLogLock.Release();
				}
			} catch (Exception ex) {
				// Ошибку обязательно показываем в UI-логе, а не только в Debug.WriteLine —
				// иначе она видна только при запуске под отладчиком, а не в собранном exe.
				WriteLog($"[decision-log] Could not write to {DecisionLogPath}: {ex}");
			}
		}

		// Вспомогательный метод получения имени процесса по хэндлу окна
		private string? GetProcessNameByHWnd(IntPtr hwnd) {
			GetWindowThreadProcessId(hwnd, out uint processId);
			if (processId == 0) {
				return null;
			}

			try {
				using (Process proc = Process.GetProcessById((int)processId)) {
					return proc.MainModule?.ModuleName;
				}
			} catch {
				return null; // Для системных процессов без доступа к MainModule
			}
		}
	}
}
