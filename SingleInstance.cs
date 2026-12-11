using System;
using System.Threading;

namespace SmartFnKeys
{
	/// <summary>
	/// Пропускает в систему только один экземпляр приложения.
	/// </summary>
	/// <remarks>
	/// Два экземпляра не просто лишние: оба слушают смену фокуса, оба дёргают драйвер
	/// и оба пишут один settings.json — чьё сохранение победит, зависит от того, кто
	/// успел последним. Снаружи это выглядит как самопроизвольно пропадающие правила.
	/// </remarks>
	internal static class SingleInstance
	{
		// AppId инсталлятора: имя обязано совпадать у всех сборок приложения и ни с чем
		// больше в системе. Без префикса Global\ — область видимости сессии, так что
		// два пользователя на одной машине получают по своему экземпляру.
		private const string SignalName = "SmartFnKeys.SingleInstance.8F3C1A27-5B4E-4D1A-9E62-7C0B5A9D4E11";

		// Держим ссылку: если дескриптор соберёт GC, событие исчезнет и следующий
		// запуск решит, что он первый.
		private static EventWaitHandle? _signal;

		/// <summary>
		/// Занимает место единственного экземпляра.
		/// </summary>
		/// <param name="onSecondInstance">
		/// Вызывается в фоновом потоке, когда запустить приложение пытаются ещё раз.
		/// </param>
		/// <returns>
		/// <c>true</c>, если этот процесс первый. <c>false</c>, если приложение уже
		/// работает — тогда ему отправлен сигнал, а этот процесс должен завершиться.
		/// </returns>
		public static bool TryClaim(Action onSecondInstance)
		{
			// createdNew приходит из CreateEvent, то есть проверка и создание — одна
			// атомарная операция ядра. Два процесса, стартовавшие одновременно, не могут
			// оба получить true.
			_signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName, out bool createdNew);

			if (!createdNew)
			{
				_signal.Set();
				_signal.Dispose();
				_signal = null;
				return false;
			}

			var listener = new Thread(() => {
				while (true)
				{
					_signal.WaitOne();
					onSecondInstance();
				}
			}) {
				IsBackground = true,
				Name = "SingleInstance signal listener"
			};

			listener.Start();
			return true;
		}
	}
}
