# HaitNet · 校园网助手

> 河南工学院校园网 Dr.COM Portal 自动认证工具，支持 **Windows + Android** 双端。

![Windows 界面](docs/preview_windows.png)

<img src="docs/preview_android_phone.png" width="360" alt="Android 界面" />

## 适用设备和网络

| 平台 | 要求 | 下载 |
|---|---|---|
| Windows | Windows 10/11、.NET Framework 4.8 | [HaitNet.exe](https://github.com/zmf678/HaitNet/releases/latest/download/HaitNet.exe) |
| Android | Android 8.0 及以上 | [HaitNet-Android.apk](https://github.com/zmf678/HaitNet/releases/latest/download/HaitNet-Android.apk) |

应用会识别当前连接的 `HAIT-Student`、`HAIT-Student-编号` 和 `HAIT-Student-5G-编号`。例如保存了 `HAIT-Student-5G-13`，换到 `HAIT-Student-5G-8` 后，仍可用「一键连接」或自动登录完成认证。状态区会显示实际连接的 Wi-Fi，已保存的前缀可作为查找附近网络时的偏好。

## 一键连接与账号管理

1. 点击「查找 Wi-Fi」，从附近的网络中选择一个。Android 可能会弹出系统确认，受保护的 Wi-Fi 由系统界面处理。
2. 填写学号和校园网密码，选择本地账号或对应运营商。点「一键连接」后，应用会保存本次账号和 Wi-Fi 前缀。
3. 点账号框右侧箭头切换已保存账号，所选账号的密码和运营商会一同载入。新增账号可以选择「新增账号」，也可以直接输入不同学号。
4. 点 Wi-Fi 前缀框右侧箭头切换记录。可输入自定义前缀后保存。密码默认隐藏，点密码框右侧即可查看或隐藏。

切换账号后，下一次需要认证时使用新选择。校园网已在线时，一键连接会显示当前已联网。若要让另一账号接管现有会话，可先按学校页面的「断开」操作下线，再使用新账号认证。

### 开机和退出

- Windows 可勾选「开机启动」与「自动登录」，再点击「保存设置」。下次登录 Windows 时，HaitNet 会最小化启动，等校园 Wi-Fi、IPv4 和认证服务器就绪后使用所选账号认证。连接着其他 Wi-Fi 时，自动登录会等待校园网，不会主动切换网络。关闭窗口会结束 HaitNet 进程。
- Windows 版从 1.3.1 起通过系统的 `GetConnectedSsid()` 读取当前 Wi-Fi 名称，并按网卡标识匹配 IPv4。识别已连接的校园网和自动认证无需定位权限。系统允许扫描附近网络时，助手仍可尝试加入可用的校园网。若扫描受限，请在 Windows 中连接校园 Wi-Fi 并勾选「自动连接」。
- Android 可点「保存并启动」开启本次运行的自动登录。「退出」、返回退出或从最近任务划掉应用时，连接服务和通知会结束。
- 退出应用后，设备仍保留已建立的 Wi-Fi 连接。

## 认证页迟迟打不开

新版优先通过校园网网卡直接请求 `211.69.15.10:6060`，使用当前 Wi-Fi 的 IPv4 获取会话。Wi-Fi、IP 和认证服务器会分别显示状态，暂时无法访问时会自动重试。

| 状态 | 含义 |
|---|---|
| 等待校园网 Wi-Fi | 应用正在等校园 Wi-Fi 接通，或系统还未提供 Wi-Fi 名称 |
| 等待校园网 IP | Wi-Fi 已连接，正在等 DHCP 提供 IPv4 |
| 等待认证服务器 | 正在尝试访问校园 Portal 或获取会话 |
| 请检查账号或打开认证页 | 查看日志中的认证结果，处理账号、运营商或学校页面要求的额外操作 |

Windows 的「修复网络」只对已连接的校园网网卡尝试 DHCP 续租，「诊断」会记录 Wi-Fi、网卡、IPv4、网关和探测结果。两端的「打开认证页」都使用当前校园网 IPv4 构造直达链接。Android 内置页面可填入当前账号，由用户确认提交。

密码由 Windows DPAPI 或 Android Keystore 加密保存在本机。学校当前的 Portal 使用 HTTP，自动认证按学校页面使用的接口提交。

## 构建和验证

- Windows：在项目根目录执行 `powershell -ExecutionPolicy Bypass -File windows\build.ps1`。
- Android：在 `android` 目录执行 `gradle assembleDebug`，需要 JDK 17–21、Gradle 8.7、Android SDK 34。
- 本机在 `HAIT-Student-5G-13` 验证了网卡识别、直达认证页和会话读取。在 Android 14 模拟器验证了多账号保存、切换和删除。
- 现场仍需用真实账号验证两种 Wi-Fi 的首次认证，以及冷启动后从 Wi-Fi 连接到认证完成的耗时。

[协议与实现](docs/协议与实现.md) · [河南工学院学生入网手册](https://xxhnew.hait.edu.cn/info/1044/1477.htm)
