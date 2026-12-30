# HaitNet · iPhone 和 iPad 快捷指令

在河南工学院学生网上使用。只需苹果自带的「快捷指令」，不用装 HaitNet App、配置开发者账号或每周重签。

[下载校园网登录](https://github.com/zmf678/HaitNet/releases/download/shortcuts-v1.0.0/HaitNet-Login.shortcut)　·　[下载学校认证页入口](https://github.com/zmf678/HaitNet/releases/download/shortcuts-v1.0.0/HaitNet-Portal.shortcut)　·　[发布页](https://github.com/zmf678/HaitNet/releases/tag/shortcuts-v1.0.0)

<img src="download.png" width="215" alt="用 iPhone 扫码打开 GitHub 发布页">

## 第一次添加

1. 建议先用可联网的网络下载。用 Safari 打开上面的链接，下载所需的 `.shortcut` 文件。两个文件可以单独使用。
2. 在 Safari 下载列表或「文件」App 的「下载项」中点开文件。检查动作，选择「添加快捷指令」。若弹出的是网页预览，请先在 Safari 下载原文件，确认文件名以 `.shortcut` 结尾。
3. 在系统设置中接入可信的 HAIT-Student 学生网。从「快捷指令」运行，或在快捷指令详情中选择「添加到主屏幕」。
4. 首次运行时系统可能要求允许读取当前网络或连接指定地址。请核对地址后再授权。无法读取 Wi-Fi 名称时，使用下方的网页入口。

## 怎么选

**HaitNet-Login** 适合在快捷指令内手动认证。选择本地账号、中国移动、中国联通或中国电信，输入不带后缀的学号和校园网密码。每次运行都要重新输入。它会核对 Wi-Fi 名称、本机 IPv4、返回的会话 IP 和控制器，并在发送密码前重新读取网络。选错运营商或登录失败时不会自动重试。密码规则检查未通过、需要验证码或改密时请使用学校网页。

此指令不自动判断是否需要登录。已有网络时可选「只检测外网」，单独访问微软检测页，不会要求输入账号。蜂窝数据和 VPN 可能影响结果。收到「校园网认证成功」仅代表学校已接受本次认证，实际放行可能稍有延迟。

**HaitNet-Portal** 只获取本机 IPv4，经确认后用浏览器打开学校认证页，不读取 Wi-Fi 名称，不收集账号或密码。适合不希望把密码输入快捷指令、需要网页验证或无法读取网络名称的用户。

## 隐私与异常

- 学校使用 HTTP。快捷指令的密码输入框可能明文显示，学校的认证协议会把编码后的密码放入请求地址，编码不能提供加密保护。只在可信校园网使用，避免录屏、分享运行中的变量、完整请求地址和错误截图。
- 快捷指令没有内置个人信息，不写入文件、剪贴板或钥匙串。完整版使用学校的 `211.69.15.10:6060` 获取会话并认证，使用 `211.69.15.36:8080` 检查密码规则。仅「只检测外网」请求 `www.msftconnecttest.com`。系统网络动作可能跟随服务器重定向。遇到陌生地址的访问请求请取消。
- 获取 IP 失败时，等 Wi-Fi 分配地址后再尝试。系统提示无法连接、请求超时或无法转换为词典时，可能是门户尚未就绪或返回了网页。先试网页入口，不要连续提交密码。
- 不会自动切换 Wi-Fi、续租 DHCP 或在后台保活。本版没有 Windows 应用的网络修复功能。

## 构建与校验

源码采用 [Cherri 3.0.1](https://github.com/electrikmilk/cherri/releases/tag/v3.0.1)。发布时使用编译器支持的 Shortcuty 服务处理不含个人数据的公开模板，运行快捷指令时无需访问签名服务。Apple 的共享文件验证和原生应用签名是两种不同的流程。[Apple 快捷指令共享说明](https://support.apple.com/zh-cn/guide/shortcuts-mac/apd455c82f02/mac)

在本目录运行 `python3 build.py` 可以用已安装的 Cherri 在本地编译到 `build/`。这一步不上传文件，生成的中间文件不能直接导入 iOS。可导入的版本保存在 `dist/`。若自己修改了模板，在已登录 iCloud 的 Mac 上使用官方 `shortcuts sign --mode anyone` 生成共享文件，不要将填写了真实账号密码的文件上传给他人。

`test_flows.py` 在隔离环境中按导出的动作、条件和变量模拟测试，网络响应为本地构造的样例，不会向学校提交账号。模拟检查不能代替 iPhone 或 iPad 的实际导入和认证测试。
