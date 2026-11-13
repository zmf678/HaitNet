# 河南工学院校园网自动登录 —— 开源项目调研

> 调研时间：2026-11（GitHub star 数为查询时快照）
> 目标：做一个「连上 HAIT-Student* 自动完成 Portal 认证」的 Android App

---

## 1. 结论先行

河南工学院校园网用的是 **Dr.COM（城市热点）Portal 认证**，不是深澜 Srun，也不是锐捷 ePortal。

判断依据（三条独立证据互相印证）：

| 来源 | 证据 |
|---|---|
| 学校官方《无线校园》页 | 「我校校园无线网采用 **portal 认证**……使用 Web 登录认证」，SSID 为 HAIT-Teacher / HAIT-Student / HAIT-Student-(1-18) / HAIT-Student-5G-(1-18) |
| 学校官方《学生版入网手册》 | 浏览器输入 `1.1.1.1` 跳转登录页，输入学号密码 + **选择运营商**（移动/联通/电信）后登录 |
| 油猴脚本（2022/2024/2025 多个版本） | `@match http://211.69.15.10:6060/portalReceiveAction.do*`，页面元素 `#userName`、`#password`、`input[type=radio][value=yd/lt/dx]` |
| 开源代码 `a1oyss/HAITWIFI`（2020） | GET `portalReceiveAction.do?wlanuserip=...&wlanacname=HAIT-SR8808` → POST `portalAuthAction.do` |

`portalReceiveAction.do` / `portalAuthAction.do` 是 Dr.COM 门户的专有 Action 名，基本可以锁定厂商。

### 认证端点（历史版本，供参考）

| 时期 | 服务器 | 说明 |
|---|---|---|
| 2020–2022 | `http://211.69.15.33:9999` | 老版门户，POST 参数为明文 PAP，`wlanacname=HAIT-SR8808` |
| 2024–2025 | `http://211.69.15.10:6060` | 新版门户，页面改用 radio 选运营商（yd/lt/dx），登录逻辑由页面 JS 发起 |

运营商账号后缀（老版实测）：`@gxyyd`（移动）、`@gxylt`（联通）、`@gxydx`（电信）。
新版页面里对应 radio value：`yd` / `lt` / `dx`（2025 年 v1.3 脚本）。
另有 `lsp` 参数：`0 校园网 / 1 电信 / 2 移动 / 3 联通`（2025 年 v1.7.1 脚本）。

> ⚠️ 新版 6060 端口的具体 POST 参数尚未抓到（需要连上校园网实测一次）。老版参数表见第 4 节，可作基线。

---

## 2. 开源项目盘点

### A. 河南工学院专属（最有参考价值）

| 项目 | 语言/形态 | 时间 | 可复用点 | 局限 |
|---|---|---|---|---|
| [a1oyss/HAITWIFI](https://github.com/a1oyss/HAITWIFI) | Python，requests + BeautifulSoup | 2020 | **完整登录流程与全部 POST 字段**：GET 取 `wlanuserip`/`wlanacIp`，POST `portalAuthAction.do`，成功判据为返回页含 `id=loginOut` | 地址写死 `211.69.15.33:9999`、IP 写死、无守护/重连；Windows 弹窗依赖 win10toast |
| [油猴脚本 441692](https://greasyfork.org/zh-CN/scripts/441692)（v2.1.1） | JS（Tampermonkey） | 2022 | 页面结构、`#userName`/`#password`/运营商选择器、登录后「返回」按钮处理 | 仅浏览器内，需手动装脚本 |
| [油猴脚本 452911](https://greasyfork.org/en/scripts/452911)（移动版 v0.1） | JS | 2022 | 同上，`operator` radio 选择逻辑 | 同上 |
| [油猴脚本 527102](https://greasyfork.org/zh-CN/scripts/527102)（v1.3） | JS | 2025 | **已适配 6060 新版**：`input[type=radio][value=yd/lt/dx]`，异步等待元素 | 仅浏览器内 |
| [油猴脚本 505845](https://greasyfork.org/zh-CN/scripts/505845)（v1.7.1） | JS | 2025 | **已适配 6060 新版**：`lsp` 0–3、Shift+L 改密、localStorage 存凭据 | 仅浏览器内 |

### B. 同协议（Dr.COM 城市热点）其它高校实现

| 项目 | 语言 | 亮点 | 局限 |
|---|---|---|---|
| [maolilup/Auto-login-henu](https://github.com/maolilup/Auto-login-henu) | Python，MIT | 河南大学 Dr.COM **新版**流程：`aaa-auth/api/v1/auth` → `user/check-only` → `quickauth.do`；增强版带守护、开机自启、加密配置、Web 管理界面 | 接口地址/campusCode 为河大专用，需替换 |
| [nodece/lnutnc](https://github.com/nodece/lnutnc) | Go | Dr.COM portal 完整实现，可交叉编译到路由器/Android | 面向辽宁大学，参数需改 |
| [Dunmysad/Htu_login](https://github.com/Dunmysad/Htu_login) | Python | 河南理工（同省、同厂商）实现，参数结构接近 | 单文件脚本 |
| [eric-gitta-moore/LoginCampusNetworkByPython](https://github.com/eric-gitta-moore/LoginCampusNetworkByPython) | Python | 另一套 Dr.COM portal 抓包实现 | 需按校改参数 |
| [SteveWooo/sb_net](https://github.com/SteveWooo/sb_net) | HTML/JS | 网页版 Dr.COM 登录器，可看前端请求构造 | 非 App |

### C. 通用多协议（桌面/路由器）

| 项目 | 语言 | 说明 |
|---|---|---|
| [demo133/campusnet](https://github.com/demo133/campusnet) | Python，零依赖，26★ | 自动识别 Dr.COM / 深澜 / 锐捷 / 华为 eportal；Windows GUI + 开机自启 + 断网重连 + 运营商选择。**注意：其 Dr.COM 部分只实现了 `/drcom/login` JSONP 与 `/eportal/?c=ACSetting`，不覆盖河南工学院的 `portalReceiveAction.do`，不能直接套用** |
| [fotlim/campus-net](https://github.com/fotlim/campus-net) | PowerShell | Windows 托盘常驻、掉线重连、24h 自检，内置 Dr.COM/天翼/深澜/锐捷 |
| [Sacilave/net-trigger](https://github.com/Sacilave/net-trigger) | Rust | 通用 captive portal 自动登录，断网秒重连、静默运行 |
| [zu1k/srun](https://github.com/zu1k/srun) | Rust，360★ | 深澜 SRun 参考实现（含 challenge/加密、运营商后缀 @cmcc 等），**若学校以后换深澜可直接用** |

### D. Android 端可参考架构

| 项目 | 语言 | 可复用点 |
|---|---|---|
| [bezalelsamuel/seraph-autologin](https://github.com/bezalelsamuel/seraph-autologin) | Kotlin + Compose，MIT | **最佳蓝本**：NetworkCallback 监听入网 → `generate_204` 探测 → WebView 学习登录表单 → 之后纯 HTTP 重放（<1s）→ 失败自动回退重学；**网络绑定**（避免未验证 WiFi 走蜂窝流量）、Keystore AES-GCM 存凭据、前台服务 + 开机自启 |
| [LilyStudio/AutoConnect-Android](https://github.com/LilyStudio/AutoConnect-Android) | Java，24★ | 南大校园网 App：WLAN 广播监听、后台服务、通知栏快捷登录/下线、流量与在线时长显示 |
| [bzrm123/CampusFlow-Android](https://github.com/bzrm123/CampusFlow-Android) | Kotlin | 校园 WiFi / captive portal 自动登录助手骨架 |
| [IShiraiKurokoI/DLUTToolBoxMobileV2](https://github.com/IShiraiKurokoI/DLUTToolBoxMobileV2) | Java | 大工工具箱，含网络模块自动认证、后台保活实践 |

### 结论

- **没有**现成的、直接支持河南工学院 `portalReceiveAction.do`（6060 新版）的 Android App；
- 但**协议已被摸清**（老版完整参数 + 新版页面结构），且 Android 端架构有成熟开源蓝本；
- 自研工作量约「2–3 天 MVP」：核心是 WebView 自动填表兜底 + HTTP 重放加速。

---

## 3. 推荐技术方案（双通道）

```
WiFi 连上 HAIT-Student*
        │
        ▼
ConnectivityManager.NetworkCallback（onAvailable / onCapabilitiesChanged）
        │  绑定该 WiFi Network（socket + DNS 都绑定，避免走流量）
        ▼
探测 http://connect.rom.miui.com/generate_204  →  204 即在线，结束
        │ 302 / 门户页
        ▼
┌──────────────────────────────────────────────┐
│ 通道 1：HTTP 重放（已学到参数时）             │
│   GET  portalReceiveAction.do?wlanuserip=..  │
│   POST portalAuthAction.do（或 quickauth.do）│
│   成功判据：返回含 loginOut / 204 通          │
└──────────────────────────────────────────────┘
        │ 失败
        ▼
┌──────────────────────────────────────────────┐
│ 通道 2：隐藏 WebView 自动填表（兜底）         │
│   载入 1.1.1.1 → 注入 JS：填学号/密码、       │
│   选运营商 radio、点登录；拦截请求学习参数    │
└──────────────────────────────────────────────┘
        │
        ▼
前台服务守护：每 N 分钟探测，掉线自动重连；开机自启
```

关键工程点（Android 14+/16 尤其注意）：

1. **网络绑定**：Portal 未验证时系统默认把流量走蜂窝，必须 `bindProcessToNetwork` / 自定义 `SocketFactory` + `DnsResolver`；
2. **权限**：`ACCESS_NETWORK_STATE`、`CHANGE_NETWORK_STATE`、`ACCESS_WIFI_STATE`、`NEARBY_WIFI_DEVICES`（Android 13+）、`POST_NOTIFICATIONS`（13+）、`FOREGROUND_SERVICE` + `foregroundServiceType="dataSync"`；
3. **后台保活**：前台服务 + 通知，Redmi/小米需引导用户关闭电池优化；
4. **凭据安全**：Android Keystore AES-GCM，不明文落盘；
5. **WebView 注入**：`addJavascriptInterface` + `evaluateJavascript`，页面加载完成后轮询元素（新版页面异步渲染，油猴 v1.3 就是 `waitForElement`）；
6. **首次配置**：账号（学号）、密码（身份证后六位，可改）、运营商（校园网/移动/联通/电信）、SSID 前缀（HAIT-Student）。

---

## 4. 老版 Dr.COM 登录参数（HAITWIFI 实测，供基线参考）

```
GET  http://211.69.15.33:9999/portalReceiveAction.do?wlanuserip=<本机IP>&wlanacname=HAIT-SR8808
     → 解析隐藏域 wlanuserip、wlanacIp

POST http://211.69.15.33:9999/portalAuthAction.do
     wlanuserip=<上一步>&wlanacname=HAIT-SR8808&wlanacIp=<上一步>
     auth_type=PAP&version=0&authkey=88----89&randstr=7150
     userid=<学号><@gxyyd|@gxylt|@gxydx>&useridtemp=同上
     passwd=<密码>&operator=<后缀>
     domain=&ssid=&vlan=&mac=&templatetype=1&tname=gxy_pc_portal&portalpageid=23
     （其余字段见 a1oyss/HAITWIFI/main.py）

成功：响应 HTML 含 id="loginOut"
```

新版 6060 需要实测抓包补齐（预计为 `quickauth.do` 或 `portalAuthAction.do`，参数可能增加时间戳/uuid）。

---

## 5. 待确认

- [ ] 目标平台：Android 优先？是否也要 Windows 桌面版（可直接用 campusnet/fotlim 改）？
- [ ] 是否接受「WebView 学习 + HTTP 重放」的双通道方案？
- [ ] 需要在真机上实测一次认证请求（手机连 HAIT-Student-5G-13，抓 6060 端口请求）
