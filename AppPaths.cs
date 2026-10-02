using System;
using System.IO;

namespace SmartFnKeys
{
	/// <summary>
	/// Единственное место, где задан каталог данных приложения. Раньше корень вычислялся
	/// в трёх местах независимо, и настройки с логом разъехались по разным папкам.
	/// </summary>
	internal static class AppPaths
	{
		public static readonly string DataDirectory = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
			"Igor Zviagintsev", "SmartFnKeys");

		public static readonly string IconCacheDirectory = Path.Combine(DataDirectory, "icons");

		public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");

		public static string DecisionLogFile => Path.Combine(DataDirectory, "decision-log.jsonl");
	}
}
