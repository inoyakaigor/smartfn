# Синтетические клики мышью. Нужны там, где UI Automation бессильна: контекстное
# меню строки списка открывается только настоящим правым кликом по ней.
#
#   . tools\uia\mouse.ps1
#   [Mouse]::RightClick(310, 367)
#
# Координаты — экранные, в физических пикселях: при масштабе 200% окно шириной
# 1549 аппаратно-независимых пикселей занимает 3098.
Add-Type @"
using System;
using System.Runtime.InteropServices;

public static class Mouse {
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, IntPtr extra);

    // Пауза после перемещения: без неё окно иногда не успевает обработать наведение,
    // и клик уходит в элемент, который ещё не считает себя активным.
    static void Click(uint down, uint up, int x, int y) {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(150);
        mouse_event(down, 0, 0, 0, IntPtr.Zero);
        mouse_event(up, 0, 0, 0, IntPtr.Zero);
    }

    public static void LeftClick(int x, int y) { Click(0x0002, 0x0004, x, y); }
    public static void RightClick(int x, int y) { Click(0x0008, 0x0010, x, y); }
}
"@
