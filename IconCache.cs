using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

using Microsoft.UI.Xaml.Media.Imaging;

namespace SmartFnKeys
{
	/// <summary>
	/// Иконки приложений, сохранённые рядом с настройками. Путь к exe из правила может
	/// оказаться недоступным (приложение удалили, диск отключили), поэтому иконка один раз
	/// извлекается в PNG и дальше читается из кеша.
	/// </summary>
	internal static class IconCache
	{
		private static readonly string CacheDirectory = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
			"Igor Zviagintsev", "SmartFnKeys", "icons");

		private static string CachePathFor(string processName) {
			var name = new string(processName.ToLowerInvariant()
				.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)
				.ToArray());

			return Path.Combine(CacheDirectory, name + ".png");
		}

		/// <summary>Кладёт иконку exe в кеш, если её там ещё нет.</summary>
		public static void Store(string? processName, string? exePath) {
			if (string.IsNullOrWhiteSpace(processName) || string.IsNullOrWhiteSpace(exePath))
				return;

			var cachePath = CachePathFor(processName);

			if (File.Exists(cachePath) || !File.Exists(exePath))
				return;

			try {
				Directory.CreateDirectory(CacheDirectory);

				using var icon = Icon.ExtractAssociatedIcon(exePath);
				if (icon is null)
					return;

				using var bitmap = icon.ToBitmap();
				bitmap.Save(cachePath, ImageFormat.Png);
			} catch (Exception ex) {
				Debug.WriteLine($"[icon-cache] Не удалось сохранить иконку для {processName}: {ex.Message}");
			}
		}

		/// <summary>
		/// Отдаёт иконку из кеша. Если её там нет, но exe на месте — извлекает и кеширует.
		/// Вызывать из UI-потока: BitmapImage привязан к нему.
		/// </summary>
		public static BitmapImage? Load(string? processName, string? exePath) {
			if (string.IsNullOrWhiteSpace(processName))
				return null;

			var cachePath = CachePathFor(processName);

			if (!File.Exists(cachePath))
				Store(processName, exePath);

			if (!File.Exists(cachePath))
				return null;

			try {
				return new BitmapImage(new Uri(cachePath));
			} catch (Exception ex) {
				Debug.WriteLine($"[icon-cache] Не удалось прочитать иконку {cachePath}: {ex.Message}");
				return null;
			}
		}
	}
}
