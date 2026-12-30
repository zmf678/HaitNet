# HaitNet · 河南工学院校园网助手

HaitNet 是一款 Windows 和 Android 应用。可查看附近 Wi-Fi，连接学生网络，并使用已保存的账号完成校园网 Portal 认证。

[下载 Windows 和 Android 版](https://github.com/zmf678/HaitNet/releases/latest) · [使用说明](HaitNet-校园网助手.md) · [MIT 许可证](LICENSE)

![HaitNet Windows 主界面](docs/preview_windows.png)

<img src="docs/preview_android_phone.png" width="320" alt="HaitNet Android 主界面" />

## 使用

1. 输入学号、校园网密码并选择运营商，再点「一键连接」。已连接任何受支持的 `HAIT-Student` 网络时，应用会识别当前 Wi-Fi 并从该网卡发起认证。
2. 需要加入其他网络时，可点击「查找 Wi-Fi」并选择具体网络。也可以保存常用 Wi-Fi 前缀，供应用查找可连接的网络。Android 可能弹出系统确认，受保护的 Wi-Fi 由系统界面处理。
3. Windows 勾选「开机启动」和「自动登录」后点击「保存设置」。下次登录 Windows 时，HaitNet 会最小化启动，等待校园 Wi-Fi 和 IPv4 就绪后使用所选账号认证。

Windows 版识别已连接的校园 Wi-Fi 和自动认证都无需定位权限。查找附近网络仍可能受系统定位设置限制。建议在 Windows 的校园 Wi-Fi 设置中勾选「自动连接」，由系统在开机时接入已保存的网络。

Windows v1.3.4 将一轮外网检测限制在 3 秒，支持手动连接优先、网关异常诊断和有条件的 DHCP 自动续租。只有手动选择「重连 Wi-Fi」并确认后，才会尝试断开重连。

Android 可通过「保存并启动」开启自动登录。退出应用后，设备继续使用已经连上的 Wi-Fi。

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
