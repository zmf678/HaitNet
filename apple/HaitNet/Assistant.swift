import Foundation
import Network
import SwiftUI

@MainActor
final class Assistant: ObservableObject {
    @Published var account = Account()
    @Published private(set) var saved: Account?
    @Published private(set) var automatic = false
    @Published private(set) var wireless: Wireless?
    @Published private(set) var busy = false
    @Published private(set) var online = false
    @Published private(set) var title = "正在读取 Wi-Fi"
    @Published private(set) var hint = "请先在系统设置中加入 HAIT-Student 学生网。"
    @Published private(set) var history: [String] = []
    private let monitor = NWPathMonitor(requiredInterfaceType: .wifi)
    private var running = false
    private var holdUntil = Date.distantPast
    private var blocked = false
    private var generation = 0
    private var lastMessage = ""
    private var foreground = false
    private var currentSession: URLSession?

    private func interrupt() {
        generation += 1
        currentSession?.invalidateAndCancel()
    }

    init() {
        do {
            if let item = try Vault.load() {
                saved = item
                account = item
                automatic = UserDefaults.standard.bool(forKey: "checkOnOpen")
            }
        } catch { log("钥匙串暂时不可用，请解锁设备后重试。") }
    }

    func start() {
        if running { return }
        running = true
        monitor.pathUpdateHandler = { [weak self] _ in
            Task { @MainActor in self?.refresh() }
        }
        monitor.start(queue: DispatchQueue(label: "HaitNet.wireless"))
    }

    private func log(_ message: String) {
        guard message != lastMessage else { return }
        lastMessage = message
        history.insert(Date().formatted(date: .omitted, time: .standard) + "  " + message, at: 0)
        history = Array(history.prefix(10))
    }

    func setAutomatic(_ enabled: Bool) {
        automatic = enabled && saved != nil && saved == account
        UserDefaults.standard.set(automatic, forKey: "checkOnOpen")
        if !automatic { interrupt() }
        log(automatic ? "已开启自动登录" : "已暂停自动登录")
    }

    func store() {
        guard account.valid else { log("请填写学号和密码后再保存。"); return }
        do {
            try Vault.save(account)
            if saved != account {
                if automatic { setAutomatic(false) }
                blocked = false
            }
            saved = account
            log("账号已保存到本机钥匙串")
        } catch { log("无法写入钥匙串，账号未保存。") }
    }

    func erase() {
        setAutomatic(false)
        do {
            try Vault.remove()
            saved = nil
            account = Account()
            blocked = false
            log("已从本机钥匙串移除账号")
        } catch { log("未能移除钥匙串记录，请解锁后重试。") }
    }

    private func status(_ text: String, _ detail: String, connected: Bool = false) {
        title = text
        hint = detail
        online = connected
        log(text)
    }

    private func refresh() {
        let name = monitor.currentPath.availableInterfaces.first(where: { $0.type == .wifi })?.name
        let latest = name.flatMap { Wireless.current($0) }
        if latest != wireless {
            wireless = latest
            online = false
            interrupt()
            blocked = false
            holdUntil = .distantPast
            if latest != nil {
                title = "Wi-Fi 已连接"
                hint = "请确认已加入河南工学院学生网。"
            }
        }
        if latest == nil { status("等待校园 Wi-Fi", "请连接 HAIT-Student 并等待分配 IPv4 地址。") }
    }

    func active(_ active: Bool) {
        #if os(iOS)
        foreground = active
        if !active { interrupt() }
        #else
        foreground = true
        #endif
    }

    var page: URL? {
        guard let wifi = wireless else { return nil }
        return URL(string: "\(Portal.base)/portalReceiveAction.do?wlanuserip=\(wifi.ip)&wlanacname=\(Portal.controller)")
    }

    enum Mode { case manual, diagnose, scheduled }

    func run(_ mode: Mode) async {
        guard foreground, !busy else { return }
        refresh()
        guard let wifi = wireless else { return }
        if mode == .scheduled && blocked { return }
        let canAuto = automatic && saved == account && !blocked && Date() >= holdUntil
        if mode == .scheduled && (!automatic || saved != account) { return }
        let selected = account
        let serial = generation
        let session = Transport.session()
        currentSession = session
        let path = monitor
        let service = Portal(ip: wifi.ip, send: Transport.send(using: session)) {
            path.currentPath.availableInterfaces.contains { $0.type == .wifi && $0.name == wifi.name } &&
                Wireless.current(wifi.name) == wifi
        }
        busy = true
        defer {
            session.invalidateAndCancel()
            currentSession = nil
            busy = false
            refresh()
            if serial != generation && wireless != nil {
                status("请重新检查", "网络或应用状态已变化。")
            }
        }
        title = "正在检查外网"
        hint = "核对校园网登录页和外网响应"
        let result = await service.check()
        guard serial == generation, foreground, !Task.isCancelled else { return }
        if result == .online {
            blocked = false
            holdUntil = .distantPast
            status("已联网", "外网检测通过，无需重复登录。", connected: true)
            return
        }
        if mode == .diagnose || (mode == .scheduled && (!canAuto || result != .campus)) {
            if blocked {
                status("已暂停重试", "请核对账号和运营商，再点一键连接。")
            } else if Date() < holdUntil {
                status("等待放行", "暂不重复提交，请稍后检查。")
            } else if result == .campus {
                status("检测到校园登录页", "已连接校园 Wi-Fi，可以进行认证。")
            } else {
                status("未确认外网连接", "未识别到校园登录页。请确认 Wi-Fi 后手动连接。")
            }
            return
        }
        if mode == .manual { blocked = false }
        guard selected.valid else { status("请完善账号", "填写学号、密码并选择运营商。"); return }
        title = "正在认证"
        hint = "核对本机 IP 和门户会话，完成后复查外网。"
        online = false
        holdUntil = Date().addingTimeInterval(60)
        do {
            let outcome = try await service.login(selected)
            guard serial == generation else { return }
            switch outcome {
            case .connected:
                blocked = false
                status("已联网", "认证后外网检测通过。", connected: true)
            case .pending:
                status("认证通过，等待放行", "请稍后检查外网，60 秒内不会自动重复提交。")
            case .rejected:
                blocked = true
                status("认证未通过", "自动重试已暂停，请核对学号、密码和运营商。")
            case .passwordRule:
                blocked = true
                status("需要修改密码", "请在学校认证页处理。")
            default:
                blocked = true
                status("未确认认证结果", "请先检查外网，自动提交已暂停。")
            }
        } catch PortalFailure.extraStep {
            blocked = true
            status("需要网页验证", "请打开学校认证页完成额外验证。")
        } catch PortalFailure.changed {
            status("网络已变化", "已停止本轮操作，请重新检查。")
        } catch PortalFailure.invalidSession {
            status("无法确认校园网会话", "未提交账号。请检查当前 Wi-Fi 或打开学校认证页。")
        } catch {
            status("暂时无法完成连接", "请检查网络或到学校认证页查看状态。")
        }
    }
}
