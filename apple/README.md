# HaitNet · iPhone、iPad 与 Mac

本版使用河南工学院现行的 6060 认证门户。支持 iOS / iPadOS 16 及以上和 macOS 13 及以上。Mac 包同时包含 Apple 芯片与 Intel 版本。

## 安装

### iPhone 和 iPad

发布页的 `HaitNet-iOS-unsigned.ipa` 是供签名用的真机包，无法直接点开安装。使用自己的 Apple 账户在 Xcode 中安装时，下载 `HaitNet-Apple-Xcode.zip` 即可。

1. 在 Mac 上解压工程，使用 Xcode 16.4 或更高版本打开 `HaitNet.xcodeproj`。在 Xcode 设置里添加自己的 Apple 账户。
2. 选择 `HaitNet-iOS` 目标，在 Signing & Capabilities 中打开自动管理签名，选自己的 Team。将 Bundle Identifier 改成自己唯一的标识，例如 `com.example.yourname.haitnet`。
3. 连接并信任 iPhone 或 iPad，选择该设备作为运行目标。按系统提示启用开发者模式，点击 Run。
4. 免费个人团队的描述文件通常在 7 天后到期，届时需要重新运行安装。[Apple 个人团队说明](https://developer.apple.com/help/account/basics/about-your-developer-account/) · [开发者模式](https://developer.apple.com/documentation/xcode/enabling-developer-mode-on-a-device)

### Mac

下载并解压 `HaitNet-macOS-universal.zip`，将 HaitNet 拖入「应用程序」。这个测试包只有本地临时签名，没有 Developer ID 签名和 Apple 公证。若系统提示无法验证开发者，请先核对下载来源和 SHA-256，也可以直接在 Xcode 中选择 `HaitNet-macOS` 运行源码。[Apple 的应用安全说明](https://support.apple.com/zh-cn/102445)

## 连接

1. 在系统设置中连接学校的 HAIT-Student 学生网。助手读取 Wi-Fi 接口的 IPv4，无需扫描附近网络，也不会切换或断开 Wi-Fi。
2. 输入学号和校园网密码，选择本地、移动、联通或电信。确认当前网络可信后，点「一键连接」。外网已通时会跳过认证。
3. 保存账号为可选操作。点「保存到钥匙串」后，可开启自动登录。当前版本在本机保存一组账号，重新保存会替换原记录。「移除账号」会删除钥匙串记录并暂停自动登录。
4. 自动登录每 30 秒检查一次。iPhone 和 iPad 在前台及返回应用时检测，Mac 在助手窗口运行期间检测。自动登录需要两项检测都出现学校登录页，还要核对学校控制器标识和本机 IP。遇到明确拒绝、强制改密或无法确认的提交结果时，先停止自动提交。
5. 点「检测」可手动复查。需要验证码、额外选择或旧版门户时，使用「学校认证页」。网络切换后，等到显示新的 Wi-Fi 地址再重试。

学校的认证协议使用 HTTP，登录信息在传输过程中没有加密，仅在可信校园网操作。外网检测访问小米、微软和 Apple 的检测页，不附带账号或密码。应用只在界面保留最近十条状态，不展示登录 URL、密码和原始门户响应。

## 构建和验证

工程不依赖第三方库。在 macOS 上使用 Xcode 命令行工具，从本目录执行以下命令。

```bash
xcrun swiftc -parse-as-library HaitNet/Portal.swift Tests/PortalChecks.swift -o /tmp/haitnet-portal-tests
/tmp/haitnet-portal-tests
bash build.sh
```

可在 `build/export` 中找到通用 Mac 压缩包、待签名 iOS 包和校验文件。GitHub Actions 还会在干净的 macOS 构建机运行 `smoke.sh`，检查 Mac 进程与 iPhone 模拟器启动。隔离测试使用示例数据，无法替代真实校园网和个人设备上的登录验收。
