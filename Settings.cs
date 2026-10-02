using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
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

	    private static string _saveDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Igor Zviagintsev\\SmartFnKeys"
        );

        private static string SaveFileName => Path.Combine(_saveDirectory, "settings.json");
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

				string json = JsonSerializer.Serialize(settings, _JSONoptions);
				await File.WriteAllTextAsync(SaveFileName, json);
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

            try
            {
                string json = await File.ReadAllTextAsync(SaveFileName);
                var savedSettings = JsonSerializer.Deserialize<List<SettingsData>>(json, _JSONoptions);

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
            } catch (Exception ex)
            {
                Debug.WriteLine(ex);
                return null;
            }
        }
    }
}
