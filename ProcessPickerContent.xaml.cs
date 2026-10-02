using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;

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

		private void LoadAllProcesses()
		{
			_allWindows = WindowsList.GetOpenWindows()
				.Where(p => p.ProcessName != "textinputhost.exe")
				.OrderBy(p => p.Title)
				.ToList();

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