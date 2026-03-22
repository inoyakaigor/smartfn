using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;
using System.Linq;

namespace SmartFnKeys
{
	public sealed partial class ProcessPickerContent : UserControl
	{
		public ProcessPickerContent()
		{
			this.InitializeComponent();
			LoadAllProcesses();
		}

		private void LoadAllProcesses()
		{
			// Получаем все уникальные процессы, у которых есть заголовок окна
			var processes = Process.GetProcesses()
				.Where(p => !string.IsNullOrEmpty(p.MainWindowTitle))
				.Select(p => new WindowInfo
				{
					ProcessName = p.ProcessName,
					Title = p.MainWindowTitle
				})
				.OrderBy(p => p.ProcessName)
				.ToList();

			//AllProcessesListView.ItemsSource = processes;

			var windows = WindowsList.GetOpenWindows()
				.Where(p => p.ProcessName != "textinputhost.exe")
				.OrderBy(p => p.Title)
				.ToList();
			AllProcessesListView.ItemsSource = windows;

		}

		// Метод для получения выбранного пользователем процесса
		public WindowInfo SelectedProcess => (WindowInfo)AllProcessesListView.SelectedItem;
	}
}