using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SmartFnKeys
{
	public sealed partial class ProcessPickerContent : UserControl
	{
		// Полный список держим отдельно: фильтровать надо всегда по нему, иначе после
		// первого сужения искать будет уже не в чем.
		private List<WindowInfo> _allWindows = new();

		public ProcessPickerContent()
		{
			this.InitializeComponent();
			LoadAllProcesses();
		}

		// Перечисление окон дёргает Process.GetProcessById и вытаскивает иконку из каждого
		// exe — на полсотни окон это заметная пауза, поэтому всё тяжёлое уходит в Task.Run.
		// BitmapImage создаём уже на UI-потоке, он к нему привязан.
		private async void LoadAllProcesses()
		{
			var windows = await Task.Run(() => {
				var list = WindowsList.GetOpenWindows()
					.Where(p => p.ProcessName != "textinputhost.exe")
					.OrderBy(p => p.Title)
					.ToList();

				foreach (var window in list)
					IconCache.Store(window.ProcessName, window.FullPath);

				return list;
			});

			foreach (var window in windows)
				window.AppIcon = IconCache.Load(window.ProcessName, window.FullPath);

			_allWindows = windows;
			AllProcessesListView.ItemsSource = _allWindows;
		}

		private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
		{
			var query = SearchBox.Text.Trim();

			AllProcessesListView.ItemsSource = string.IsNullOrEmpty(query)
				? _allWindows
				: _allWindows.Where(w =>
					w.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
					w.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
		}

		// Метод для получения выбранного пользователем процесса
		public WindowInfo SelectedProcess => (WindowInfo)AllProcessesListView.SelectedItem;
	}
}