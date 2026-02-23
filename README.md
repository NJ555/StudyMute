<h1 align="center">🎧 StudyMute</h1>

<div align="center">

A Windows desktop application that automatically lowers music volume when study applications become active.

<br/>

![C#](https://img.shields.io/badge/C%23-239120?style=for-the-badge&logo=c-sharp&logoColor=white)
![.NET 8](https://img.shields.io/badge/.NET_8-5C2D91?style=for-the-badge&logo=.net&logoColor=white)
![WPF](https://img.shields.io/badge/WPF-0078D4?style=for-the-badge&logo=windows&logoColor=white)
![Platform](https://img.shields.io/badge/Platform-Windows-lightgrey?style=for-the-badge)
![Release](https://img.shields.io/github/v/release/NJ555/StudyMute?style=for-the-badge)

</div>

---

## 📌 Overview

**StudyMute** is a Windows desktop application that monitors audio activity from selected study applications (e.g., Zoom, Teams, Chrome) and automatically reduces the volume of configured music applications (e.g., Spotify).

When study audio stops, original music volume levels are restored smoothly.

The application integrates directly with the Windows Core Audio API via managed interop.

---

## ✨ Features

- Real-time audio session monitoring  
- Automatic volume fading with configurable duration  
- Target volume percentage control  
- Smooth volume restoration  
- Self-healing audio session reattachment  
- Clean uninstall support  
- MVVM-based WPF user interface  

---

## 🏗 Architecture

The solution follows a layered architecture:

```
StudyMute/
├── src/
│   ├── StudyMute.Core/             # Domain logic & interfaces
│   ├── StudyMute.Infrastructure/   # Windows CoreAudio integration & services
│   └── StudyMute.UI/               # WPF MVVM application
```

### Core
- Domain models  
- Interfaces  
- Application contracts  

### Infrastructure
- NAudio CoreAudio integration  
- Activity detection  
- Volume control services  
- Audio session monitoring  

### UI
- WPF (.NET 8 Windows Desktop)  
- MVVM pattern  
- Thread-safe background monitoring  

---

## 💻 Tech Stack

- **Language:** C# 12  
- **Framework:** .NET 8 (Windows Desktop)  
- **UI:** WPF (MVVM)  
- **Audio Interop:** NAudio.CoreAudioApi  
- **Logging:** Serilog  
- **Concurrency:** Task, CancellationTokenSource, ConcurrentDictionary  
- **Installer:** Inno Setup  

---

## 🖥 System Requirements

- Windows 10 / 11 (64-bit)  
- x64 architecture  
- Audio output device  

---

## 🚀 Installation (Recommended)

### Windows Installer

1. Go to:
   👉 https://github.com/NJ555/StudyMute/releases

2. Download the latest installer:
   ```
   StudyMute_vX.X.X_Setup.exe
   ```

3. Double-click the installer

4. Click:
   ```
   Next → Install → Finish
   ```

The installer will:
- Install StudyMute into Program Files
- Create a Start Menu shortcut
- Optionally create a Desktop shortcut
- Register clean uninstall support

---

## 🛠 Build From Source

```bash
git clone https://github.com/NJ555/StudyMute.git
cd StudyMute
dotnet publish src/StudyMute.UI/StudyMute.UI.csproj -c Release -r win-x64 --self-contained true
```

Executable location:

```
src/StudyMute.UI/bin/Release/net8.0-windows/win-x64/publish/StudyMute.UI.exe
```

---

## 📖 Usage

1. Launch **StudyMute**
2. Add study applications (e.g., zoom, teams, chrome)
3. Add music applications (e.g., spotify)
4. Set fade duration and target volume
5. Start monitoring

When study audio is detected:
→ Music volume fades down

When study audio stops:
→ Music volume restores automatically

---

## 📦 Distribution

Each GitHub release includes:

- Windows installer (.exe)
- Versioned release notes
- Production-ready build
- Clean uninstall support

---

## 📄 License

MIT License