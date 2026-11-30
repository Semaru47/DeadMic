# DeadMic

**A free control panel for your microphone on Windows. Designed for the RØDE NT-USB, works with any mic.**

by **Semaru** · [Dead Community](https://deadcommunity.com) · [Türkçe ↓](#türkçe)

![DeadMic panel](docs/panel.png)

> **Unofficial fan project.** DeadMic is not affiliated with, made, endorsed or supported by RØDE Microphones.
> RØDE and NT-USB are trademarks of RØDE Microphones and are used here only to name the compatible device.

## Download

Get **`DeadMic-Setup-x.y.z.exe`** from the [latest release](https://github.com/Semaru47/DeadMic/releases/latest) and run it.

- No admin rights needed. It installs to your user folder and adds a Start menu entry.
- Remove it any time from **Settings › Apps**.
- Windows SmartScreen may warn about an unrecognized app, because the installer is not code-signed.
  Click **More info → Run anyway**.

Requires Windows 10 or 11 (.NET Framework 4.x, already part of Windows).

## Features

- **Gain and mute:** a rotary gain knob, a mute button, global shortcuts and mouse side buttons, plus a mute pill on screen.
- **Push-to-talk and toggle modes:** profiles for game, stream and night, with automatic switching by app or time of day.
- **Live meters:** an analog VU meter, a spectrum analyzer, and peak, average and room-noise readouts with clip and pop (P) detection.
- **Voice report:** record 5 seconds and get loudness (LUFS), noise, plosive and sibilance results with advice. There is also a quick record-and-play test.
- **Default-device guard:** keeps your mic as the Windows default and communications device. NVIDIA Broadcast is supported.
- **Mic users:** shows which apps are using your mic right now, e.g. `NVIDIA Broadcast → Discord`.
- **Integrations:**
  - OBS sync through OBS WebSocket v5
  - a mini always-on-top meter
  - a live tray icon
  - usage statistics
  - settings backup
- **Languages:** 7 of them: English, Türkçe, Deutsch, Français, Español, Русский and 日本語.
- **Mic choice:** works with any microphone. Pick one under **Settings › Device**; **Auto** prefers the NT-USB.

| First launch | Settings | Installer |
|---|---|---|
| ![](docs/acilis.png) | ![](docs/ayarlar.png) | ![](docs/kurulum.png) |

## Build from source

No Visual Studio needed. The C# compiler that ships with Windows is enough:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

The script produces:
- `DeadMic.exe`, a portable build.
- `dist/DeadMic-Setup-x.y.z.exe`, the installer with the app embedded.

To run the built-in self-test, use `DeadMic.exe --selftest`. It writes its results to `%APPDATA%\DeadMic\selftest.txt`.

### Source map

| File | What it does |
|---|---|
| `App.cs` | Entry point, window, VU, spectrum, gain knob, mute, tray |
| `Audio.cs` | Windows Core Audio (COM), waveIn capture, device notifications, settings file |
| `Features.cs` | Shortcuts, profiles, mini window, notifications, install/uninstall, diagnostics |
| `Extras.cs` | OBS WebSocket, statistics, schedule, settings backup |
| `Analyzer.cs` | Voice report (LUFS, noise, plosives, sibilance) |
| `Hooks.cs` | Low-level keyboard/mouse hook for global shortcuts |
| `SettingsUi.cs` | Settings screen |
| `Logo.cs` | Hand-lettered logo and launch animation |
| `Lang.cs`, `LangTable.cs` | Translations |
| `SelfTest.cs` | `--selftest` |
| `setup/Setup.cs` | Installer |
| `ui.xaml` | Panel layout |

## License

[MIT](LICENSE) © 2026 Semaru · Dead Community.
The bundled *Yellowtail* font is licensed under Apache 2.0 ([fonts/Yellowtail-LICENSE.txt](fonts/Yellowtail-LICENSE.txt)).

---

## Türkçe

**Windows için ücretsiz mikrofon kontrol paneli. RØDE NT-USB için tasarlandı, her mikrofonla çalışır.**

> **Resmi değildir, hayran (fan) yapımıdır.** DeadMic'in RØDE Microphones ile bağlantısı yoktur; RØDE tarafından yapılmamış, onaylanmamış ya da desteklenmemektedir.
> RØDE ve NT-USB, RØDE Microphones'un ticari markalarıdır; burada yalnızca uyumlu cihazı belirtmek için geçer.

**İndir:** [son sürümden](https://github.com/Semaru47/DeadMic/releases/latest) `DeadMic-Setup-x.y.z.exe` dosyasını indirip çalıştır.

- Yönetici izni istemez.
- Kaldırmak için **Ayarlar › Uygulamalar**'ı kullan.
- SmartScreen uyarısı çıkarsa **Ek bilgi → Yine de çalıştır**'a tıkla. Kurulum dosyası dijital imzalı olmadığı için bu uyarı çıkar.

**Özellikler:**
- **Gain ve susturma:** gain düğmesi, susturma, kısayollar ve mouse yan tuşları.
- **Bas-konuş ve profiller:** oyun, yayın ve gece profilleri.
- **Göstergeler:** VU ibresi ve spektrum analizörü.
- **Ses raporu:** LUFS, gürültü ve "P" patlaması ölçümü.
- **Varsayılan mikrofon koruması:** NVIDIA Broadcast desteğiyle birlikte.
- **Mikrofonu kullananlar:** mikrofonu kullanan programların listesi.
- **Diğer:** OBS senkronu, mini pencere, istatistik ve 7 dil.
