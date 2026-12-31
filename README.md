# HaitNet · 河南工学院校园网助手

HaitNet 为河南工学院学生网提供校园网 Portal 认证，支持 Windows、Android、iPhone、iPad 和 Mac。

[下载 Windows 和 Android 版](https://github.com/zmf678/HaitNet/releases/latest) · [下载 Apple 预览版](https://github.com/zmf678/HaitNet/releases/tag/apple-v1.0.0) · [Apple 版安装与签名](apple/README.md) · [使用说明](HaitNet-校园网助手.md) · [MIT 许可证](LICENSE)

![HaitNet Windows 主界面](docs/preview_windows.png)

<img src="docs/preview_android_phone.png" width="320" alt="HaitNet Android 主界面" />

## iPhone / iPad 快捷指令

不安装 App 即可使用，无需个人签名。用 Safari 下载 [校园网登录](https://github.com/zmf678/HaitNet/releases/download/shortcuts-v1.0.0/HaitNet-Login.shortcut) 或 [学校认证页入口](https://github.com/zmf678/HaitNet/releases/download/shortcuts-v1.0.0/HaitNet-Portal.shortcut)，在「文件」中点开并添加。登录版每次手动输入账号和密码。学校使用 HTTP，请只在可信校园网操作。[添加步骤、二维码与隐私说明](shortcuts/README.md)

## iPhone、iPad 与 Mac 原生应用

Apple 版使用当前 Wi-Fi 的 IPv4 核对学校门户会话，支持一键认证、保存账号到钥匙串和可选自动登录。iOS / iPadOS 16 及以上在前台运行，macOS 13 及以上兼容 Intel 和 Apple 芯片。iOS 真机需要签名，详情见 [Apple 安装说明](apple/README.md)。

<img src="docs/preview_iphone.png" width="320" alt="Apple 版在 iPhone 模拟器中的界面" />

## Windows 与 Android 使用方法

1. 输入学号、校园网密码并选择运营商，再点「一键连接」。已连接任何受支持的 `HAIT-Student` 网络时，应用会识别当前 Wi-Fi 并从该网卡发起认证。
2. 需要加入其他网络时，可点击「查找 Wi-Fi」并选择具体网络。也可以保存常用 Wi-Fi 前缀，供应用查找可连接的网络。Android 可能弹出系统确认，受保护的 Wi-Fi 由系统界面处理。
3. Windows 勾选「开机启动」和「自动登录」后点击「保存设置」。下次登录 Windows 时，HaitNet 会最小化启动，等待校园 Wi-Fi 和 IPv4 就绪后使用所选账号认证。

Windows 版识别已连接的校园 Wi-Fi 和自动认证都无需定位权限。查找附近网络仍可能受系统定位设置限制。建议在 Windows 的校园 Wi-Fi 设置中勾选「自动连接」，由系统在开机时接入已保存的网络。

**Windows v1.3.5** 在开启自动登录后，遇到持续的网关故障会先续租 DHCP。若两轮复查仍显示网关不可达，外网和校园门户都没有响应，助手会尝试断开并重连当前已保存的学生 Wi-Fi，可能短暂中断局域网连接。重连后立即复查，需要认证时再登录。每次运行中，同一次故障最多自动重连一次，至少间隔 15 分钟。可点击「暂停自动登录」停用自动修复。

上图为模拟故障和恢复过程的界面示例。

Android 可通过「保存并启动」开启自动登录。退出应用后，设备继续使用已经连上的 Wi-Fi。

本机验证了 Windows 校园网的门户读取，以及 Android 模拟器上的账号和界面操作。真实账号认证和冷启动耗时仍需现场验证。

## 构建

### Windows

```powershell
powershell -ExecutionPolicy Bypass -File windows\build.ps1
```

使用系统自带 `csc.exe`（.NET Framework 4.8），无需安装 Visual Studio 或 .NET SDK。构建命令末尾加 `-Test` 可运行离线恢复测试，不会断开或连接真实网络。

### Android

```bash
cd android
gradle assembleDebug
# APK 位于 app/build/outputs/apk/debug/app-debug.apk
```

要求：JDK 17–21、Android SDK 34、Gradle 8.7。
