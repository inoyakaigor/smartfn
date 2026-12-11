# Smart Fn Keys for Lenovo

![Smart Fn Keys](docs/screenshot.png)

Lenovo laptops have one Fn Lock for the whole system: either the top row types F1–F12,
or it controls volume and brightness. The right answer depends on the window you are
looking at — an IDE wants F5, a browser wants the volume keys.

Smart Fn Keys watches which window has focus and flips Fn Lock for you.

## Rules

A rule is a process name, an optional window title, and the Fn state you want:

| Column | Meaning |
|---|---|
| **Rule** | Rule is on. Uncheck to keep it without applying it |
| **Process name** | `code.exe`, `chrome.exe` — the executable that owns the focused window |
| **Window title** | Optional. Matched as a substring, so `DevTools` covers every DevTools window |
| **Fn state** | What Fn Lock becomes while that window is focused |

A rule with a title wins over a rule for the same process without one, so you can set a
default for an application and override it for one of its windows. Focus a window that
no rule matches and Fn Lock turns off.

Drag rows to reorder them. Right-click a row to delete it — a toast offers Undo for
seven seconds.

## Install

Download the installer from [Releases](https://github.com/inoyakaigor/smartfn/releases)
and run it. It installs the .NET 10 Runtime and the Windows App Runtime 2.0 if they are
missing, and can register the app to start when you sign in.

Requirements:

- Windows 10 1809 or newer, x64
- A Lenovo laptop with Lenovo's power management driver — the app switches Fn Lock
  through the `\\.\EnergyDrv` device that driver exposes

Settings live in `%AppData%\Igor Zviagintsev\SmartFnKeys\settings.json`. **Settings &
Credits → Show logs tab** turns on a tab with the decision log, which also goes to
`decision-log.jsonl` next to the settings: it records why Fn Lock did or did not change.

## Build

```powershell
pwsh installer\build.ps1
```

Publishes the app and compiles the installer into `dist\`. Needs the .NET 10 SDK and
[Inno Setup 6](https://jrsoftware.org/isinfo.php). For the app alone:

```powershell
dotnet build SmartFnKeys.csproj -c Release -p:Platform=x64
```

Every push to `master` builds an installer in GitHub Actions, and the last successful
build of the day is published as a release.

---

Lenovo is a trademark of Lenovo Group Limited. This project is not affiliated with,
endorsed by, or supported by Lenovo.

## License

[GPLv3](https://www.gnu.org/licenses/gpl-3.0.html).
