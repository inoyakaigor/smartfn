using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SmartFnKeys
{
	class Settings
	{
		private static JsonSerializerOptions _JSONoptions => CreateJsonOptions();

		private static JsonSerializerOptions CreateJsonOptions()
		{
			var options = new JsonSerializerOptions(SettingsContext.Default.Options)
			{
				WriteIndented = true,
				Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
				TypeInfoResolver = SettingsContext.Default
			};
			return options;
		}

	    private static string _saveDirectory => AppPaths.DataDirectory;

        private static string SaveFileName => AppPaths.SettingsFile;

		/// <summary>Версия формата, которую понимает эта сборка.</summary>
		public const int CurrentVersion = 1;

		/// <summary>
		/// Галочка «Show logs tab». Живёт здесь, а не в MainWindow: сохраняется тем же
		/// файлом, что и правила, и должна быть известна до того, как окно их отрисует.
		/// </summary>
		public static bool ShowLogsTab { get; set; }

		private static readonly TimeSpan SaveDebounce = TimeSpan.FromMilliseconds(500);
		private static CancellationTokenSource? _pendingSave;

		/// <summary>
		/// Сохраняет настройки не раньше чем через полсекунды после последнего вызова.
		/// Заголовок правила редактируется в TextBox с обработчиком TextChanged, то есть
		/// без задержки файл переписывался бы на каждый введённый символ.
		/// </summary>
		public static void SaveSettingsDebounced(List<WindowInfo> list) {
			_pendingSave?.Cancel();
			_pendingSave = new CancellationTokenSource();

			var token = _pendingSave.Token;
			var snapshot = list.ToList();

			_ = Task.Run(async () => {
				try {
					await Task.Delay(SaveDebounce, token);
					await SaveSettings(snapshot);
				} catch (TaskCanceledException) {
					// Пришёл следующий вызов — сохранит он.
				}
			});
		}

		public static async Task SaveSettings(List<WindowInfo> list) {
			try
			{
				if (!Directory.Exists(_saveDirectory))
				{
					Directory.CreateDirectory(_saveDirectory);
				}

				var settings = list.Select(w => new SettingsData(
					w.Title,
					w.ProcessName,
					w.IsFnActive,
					w.IsRuleActive,
					w.FullPath
				)).ToList();

				// Иконку складываем в кеш, пока путь к exe заведомо живой: к следующему
				// запуску приложение могут удалить, а иконка в списке правил нужна всё равно.
				foreach (var w in list)
					IconCache.Store(w.ProcessName, w.FullPath);

				string json = JsonSerializer.Serialize(new SettingsFile(CurrentVersion, ShowLogsTab, settings), _JSONoptions);

				// Пишем через временный файл: прямая перезапись оставила бы обрезанный
				// settings.json, если приложение закроют или оно упадёт посреди записи.
				var tempFile = SaveFileName + ".tmp";
				await File.WriteAllTextAsync(tempFile, json);
				File.Move(tempFile, SaveFileName, true);
			}
			catch (Exception ex) {
				Debug.WriteLine(ex);
			}
		}

        public static async Task<List<WindowInfo>?> LoadSettings()
        {
            if (!File.Exists(SaveFileName))
            {
                return null;
            }

            string json = await File.ReadAllTextAsync(SaveFileName);
            List<SettingsData>? savedSettings;

            try
            {
                if (json.TrimStart().StartsWith('['))
                {
                    // Версия 0: файл был просто массивом правил, без настроек и без версии.
                    savedSettings = JsonSerializer.Deserialize<List<SettingsData>>(json, _JSONoptions);
                    ShowLogsTab = false;
                }
                else
                {
                    var file = JsonSerializer.Deserialize<SettingsFile>(json, _JSONoptions);

                    if (file == null) {
                        return null;
                    }

                    if (file.Version > CurrentVersion) {
                        throw new UnsupportedSettingsVersionException(file.Version, CurrentVersion);
                    }

                    savedSettings = file.Rules;
                    ShowLogsTab = file.ShowLogsTab;
                }

                if (savedSettings == null) {
                    return null;
                }

                // Правило без имени процесса сопоставить не с чем, а в ProcessWindows оно
                // роняло бы обработчик смены фокуса на ProcessName.Equals. Отбрасываем сразу:
                // settings.json правят руками, и пустое поле там вполне возможно.
                return savedSettings
                    .Where(s => !string.IsNullOrWhiteSpace(s.ProcessName))
                    .Select(s => new WindowInfo
                {
                    ProcessName = s.ProcessName,
                    IsFnActive = s.IsFnActive,
                    Title = s.Title ?? string.Empty,
                    IsRuleActive = s.IsRuleActive,
                    FullPath = s.FullPath ?? string.Empty,
                    AppIcon = IconCache.Load(s.ProcessName, s.FullPath)
                }).ToList();
            } catch (JsonException ex)
            {
                Debug.WriteLine(ex);
                return null;
            }
        }
    }
}
