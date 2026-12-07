# Claude Process Killer

[فارسی](#فارسی) | [English](#english)

---

<a id="فارسی"></a>
## فارسی

ابزار سبک و بومی ویندوز (نوشته‌شده با C# و .NET Framework 4.8) که هنگام بستن پنجره نرم‌افزار **Claude Desktop**، تمام پروسس‌ها و سرویس‌های باقی‌مانده آن را به‌صورت خودکار می‌بندد.

### مشکل چیست؟
وقتی پنجره **Claude Desktop** را در ویندوز می‌بندید (کلیک روی `X`)، برنامه به‌صورت کامل خارج نمی‌شود و چندین پروسس `claude.exe` به همراه سرویس `CoworkVMService` (`cowork-svc.exe`) همچنان در پس‌زمینه و Task Manager فعال باقی می‌مانند و بخش زیادی از حافظه رم را اشغال می‌کنند.

### این ابزار چطور کار می‌کند؟
**Claude Process Killer** به‌صورت بی‌سروصدا در کنار ساعت ویندوز (**System Tray**) اجرا می‌شود و وضعیت پنجره Claude Desktop را پایش می‌کند:

- تا زمانی که پنجره Claude باز است یا به **Taskbar** مینیمایز شده، دخالتی نمی‌کند.
- بلافاصله پس از بسته شدن پنجره (بعد از ۲ ثانیه تاخیر اطمینان پیش‌فرض)، موارد زیر را به‌طور کامل متوقف می‌کند:
  - تمام پروسس‌های `claude.exe` مربوط به نسخه دسکتاپ (`WindowsApps\Claude_...` یا مسیرهای نصبی دسکتاپ) — **بدون دست زدن به ابزار خط فرمان `claude` CLI در ترمینال**.
  - تمام پروسس‌های فرزند (Child/Descendant) و ابزارهای جانبی پکیج Claude Desktop.
  - سرویس `CoworkVMService` (`cowork-svc.exe`) — بدون نیاز به دسترسی Administrator.

### امکانات منوی System Tray
با راست‌کلیک روی آیکون برنامه کنار ساعت ویندوز به گزینه‌های زیر دسترسی دارید:
- **Kill Claude Processes Now:** بستن فوری تمام پروسس‌ها و سرویس کلاد
- **Pause Watching:** توقف موقت پایش خودکار
- **Stop CoworkVMService on Close:** فعال/غیرفعال کردن توقف سرویس `CoworkVMService` هنگام بسته شدن کلاد
- **Show Notifications:** نمایش اعلان ویندوز هنگام پاکسازی پروسس‌ها
- **Run at Windows Startup:** اجرای خودکار برنامه هنگام بالا آمدن ویندوز
- **Open Log File:** مشاهده فایل گزارش (`killer.log`)
- **Open App Folder:** باز کردن پوشه برنامه

### اجرا و گزینه‌های خط فرمان (CLI)
پس از دانلود از بخش Releases یا کامپایل پروژه، می‌توانید `ClaudeProcessKiller.exe` را مستقیماً اجرا کنید یا از فلگ‌های زیر استفاده کنید:

```powershell
.\ClaudeProcessKiller.exe --kill-now           # بستن فوری پروسس‌های کلاد و خروج
.\ClaudeProcessKiller.exe -k                   # معادل --kill-now
.\ClaudeProcessKiller.exe --headless           # اجرا در پس‌زمینه بدون آیکون System Tray
.\ClaudeProcessKiller.exe --install-startup    # فعال‌سازی اجرای خودکار در Startup ویندوز
.\ClaudeProcessKiller.exe --uninstall-startup  # غیرفعال‌سازی Startup ویندوز
```

### کامپایل از سورس (Build)
هیچ پیش‌نیاز اضافه‌ای لازم نیست؛ فقط با کامپایلر داخلی `.NET Framework 4` ویندوز بیلد می‌شود:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

---

<a id="english"></a>
## English

A lightweight native Windows utility (C# / .NET Framework 4.8) that automatically terminates leftover **Claude Desktop** background processes and services when you close its window.

### The Problem
When you close the **Claude Desktop** window on Windows (`X` button), the app does not fully exit—multiple `claude.exe` processes and the `CoworkVMService` (`cowork-svc.exe`) Windows service remain active in Task Manager, continuing to consume memory in the background.

### How It Works
**Claude Process Killer** runs quietly in the Windows System Tray with minimal resource usage and monitors Claude Desktop's top-level window state:

- While the Claude Desktop window is open or minimized to the **Taskbar**, it stays completely out of the way.
- Once the window is closed (after a configurable 2-second debounce delay), it automatically cleans up:
  - All `claude.exe` processes belonging to Claude Desktop (`WindowsApps\Claude_...` or desktop installer paths) — **without affecting standalone terminal `claude` CLI sessions**.
  - All descendant/child processes and Claude Desktop helper executables.
  - The `CoworkVMService` (`cowork-svc.exe`) service — without requiring Administrator privileges.

### System Tray Menu
Right-click the tray icon for quick controls:
- **Kill Claude Processes Now:** Immediately terminate all Claude Desktop processes and stop `CoworkVMService`
- **Pause Watching:** Temporarily pause automatic monitoring
- **Stop CoworkVMService on Close:** Toggle stopping `CoworkVMService` on close
- **Show Notifications:** Toggle balloon notifications on cleanup
- **Run at Windows Startup:** Toggle automatic launch on Windows sign-in (`HKCU\...\Run`)
- **Open Log File:** Open `killer.log`
- **Open App Folder:** Open the application directory

### CLI Options
Run `ClaudeProcessKiller.exe` directly for System Tray mode, or pass any of these flags:

```powershell
.\ClaudeProcessKiller.exe --kill-now           # Immediately kill Claude processes and exit
.\ClaudeProcessKiller.exe -k                   # Alias for --kill-now
.\ClaudeProcessKiller.exe --headless           # Run watcher in the background with no tray icon
.\ClaudeProcessKiller.exe --install-startup    # Register in Windows Startup
.\ClaudeProcessKiller.exe --uninstall-startup  # Remove from Windows Startup
```

### Building from Source
No external SDKs required — compiles using the built-in Windows `.NET Framework 4` C# compiler (`csc.exe`):

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

### Configuration
Settings are stored in `settings.ini` next to the executable (auto-created on first run):
- `PollIntervalMs=1000`
- `StartupGraceSeconds=25`
- `CloseDebounceSeconds=2`
- `StopCoworkService=True`
- `ShowNotifications=True`
- `EnableLogging=True`
