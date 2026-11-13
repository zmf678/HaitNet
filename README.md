# HaitNet · 河南工学院校园网助手

HaitNet 是一款 Windows 和 Android 应用。可查看附近 Wi-Fi，连接学生网络，并使用已保存的账号完成校园网 Portal 认证。

[下载 Windows 和 Android 版](https://github.com/zmf678/HaitNet/releases/latest) · [使用说明](HaitNet-校园网助手.md) · [MIT 许可证](LICENSE)

![HaitNet Windows 主界面](docs/preview_windows.png)

<img src="docs/preview_android_phone.png" width="320" alt="HaitNet Android 主界面" />

## 使用

1. 点击「查找 Wi-Fi」查看附近网络。选择 `HAIT-Student-5G-13` 或 `HAIT-Student`。Android 可能弹出系统确认，受保护的 Wi-Fi 由系统界面处理。
2. 输入学号、校园网密码并选择运营商，再点「一键连接」。账号和 Wi-Fi 前缀都可以输入后保存，也可以点输入框右侧下拉箭头切换。切换账号会载入对应密码和运营商。
3. 密码默认隐藏，点密码框右侧可切换显示。退出时 Windows 会关闭应用，Android 会停止应用的连接服务和通知，设备继续使用已经连上的 Wi-Fi。

应用通过校园 Wi-Fi 的 IPv4 获取认证会话，连接状态会显示当前进度。Windows 支持在登录系统时启动，Android 可在应用内开启自动登录。

本机验证了 Windows 校园网的门户读取，以及 Android 模拟器上的账号和界面操作。真实账号认证和冷启动耗时仍需现场验证。

## 构建

### Windows

```powershell
powershell -ExecutionPolicy Bypass -File windows\build.ps1
```

使用系统自带 `csc.exe`（.NET Framework 4.8），无需安装 Visual Studio 或 .NET SDK。

### Android

```bash
cd android
gradle assembleDebug
# APK 位于 app/build/outputs/apk/debug/app-debug.apk
```

要求：JDK 17–21、Android SDK 34、Gradle 8.7。
