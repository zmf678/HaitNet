import SwiftUI

@main
struct HaitNetApp: App {
    @StateObject private var assistant = Assistant()

    var body: some Scene {
        #if os(macOS)
        Window("HaitNet · 校园网助手", id: "main") {
            Dashboard(model: assistant)
                .frame(minWidth: 440, minHeight: 620)
        }
        .defaultSize(width: 500, height: 770)
        #else
        WindowGroup { Dashboard(model: assistant) }
        #endif
    }
}

private struct Dashboard: View {
    @ObservedObject var model: Assistant
    @Environment(\.scenePhase) private var phase
    @Environment(\.openURL) private var openURL
    @Environment(\.colorScheme) private var colorScheme
    @State private var prompt: Prompt?
    @State private var showLog = false
    private let green = Color(red: 0.02, green: 0.44, blue: 0.37)
    private let mint = Color(red: 0.65, green: 0.95, blue: 0.83)
    private var accent: Color { colorScheme == .dark ? mint : green }
    private var surface: Color {
        colorScheme == .dark ? Color(white: 0.13) : .white
    }
    private var background: Color {
        colorScheme == .dark ? Color(white: 0.075) : Color(red: 0.94, green: 0.97, blue: 0.96)
    }
    enum Prompt: Int, Identifiable {
        case connect, enable, erase
        var id: Int { rawValue }
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                HStack(spacing: 12) {
                    Image(systemName: "wifi").font(.title3.bold()).foregroundStyle(.white)
                        .frame(width: 44, height: 44).background(green, in: RoundedRectangle(cornerRadius: 14))
                    VStack(alignment: .leading, spacing: 2) {
                        Text("HaitNet").font(.title2.bold())
                        Text("河南工学院 · 校园网助手").font(.caption).foregroundStyle(.secondary)
                    }
                    Spacer()
                    Button { Task { await model.run(.diagnose) } } label: {
                        Label("检测", systemImage: "arrow.clockwise").font(.callout.weight(.medium))
                    }.buttonStyle(.plain).foregroundStyle(accent).disabled(model.busy)
                }
                hero
                credentials
                controls
                if !model.history.isEmpty {
                    DisclosureGroup(isExpanded: $showLog) {
                        VStack(alignment: .leading, spacing: 10) {
                            ForEach(Array(model.history.enumerated()), id: \.offset) { entry in
                                Text(entry.element).font(.footnote.monospacedDigit()).foregroundStyle(.secondary)
                            }
                        }.frame(maxWidth: .infinity, alignment: .leading).padding(.top, 10)
                    } label: {
                        VStack(alignment: .leading, spacing: 4) {
                            Text("连接记录").font(.callout.weight(.medium))
                            if !showLog, let last = model.history.first {
                                Text(last).font(.footnote.monospacedDigit()).foregroundStyle(.secondary)
                            }
                        }
                    }.padding(16).background(surface, in: RoundedRectangle(cornerRadius: 16))
                }
                Text("请仅在可信校园 Wi-Fi 使用。学校认证采用 HTTP，账号和密码会通过未加密的连接发给校方。")
                    .foregroundStyle(.secondary).font(.footnote)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }.padding(20).frame(maxWidth: 540)
                .frame(maxWidth: .infinity)
        }
        .background(background.ignoresSafeArea())
        .tint(accent)
        .alert(item: $prompt) { item in
            switch item {
            case .erase:
                return Alert(title: Text("移除保存的账号？"), message: Text("将关闭自动登录并删除本机钥匙串记录。"),
                             primaryButton: .destructive(Text("移除")) { model.erase() }, secondaryButton: .cancel(Text("取消")))
            case .enable, .connect:
                let auto = item == .enable
                return Alert(title: Text(auto ? "开启自动登录？" : "确认已连接可信校园 Wi-Fi"),
                    message: Text((auto ? "检测到校园登录页后将使用保存的账号。" : "确认当前网络为河南工学院 HAIT-Student。") +
                                  "学校认证使用未加密的 HTTP。此操作不会切换 Wi-Fi。"),
                    primaryButton: .default(Text(auto ? "开启" : "继续连接")) {
                        if auto { model.setAutomatic(true) }
                        Task { await model.run(auto ? .scheduled : .manual) }
                    }, secondaryButton: .cancel(Text("取消")))
            }
        }
        .task {
            model.start()
            model.active(phase == .active)
            while !Task.isCancelled {
                await model.run(.scheduled)
                do { try await Task.sleep(nanoseconds: 30_000_000_000) } catch { return }
            }
        }
        .onChange(of: phase) { value in
            model.active(value == .active)
            if value == .active { Task { await model.run(.scheduled) } }
        }
        .onChange(of: model.wireless) { link in
            if link != nil { Task { await model.run(.scheduled) } }
        }
    }

    private var hero: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                HStack(spacing: 7) {
                    if model.busy {
                        ProgressView().controlSize(.small).tint(.white)
                    } else {
                        Image(systemName: model.online ? "checkmark.circle.fill" : "wifi")
                    }
                    Text(model.wireless == nil ? "未连接 Wi-Fi" : "Wi-Fi").font(.caption.bold())
                }.foregroundStyle(mint)
                Spacer()
                Text(model.wireless?.ip ?? "IPv4  —").font(.caption.monospacedDigit()).foregroundStyle(.white.opacity(0.8))
            }
            Text(model.title).font(.title2.bold())
            Text(model.hint).font(.callout).foregroundStyle(.white.opacity(0.85)).fixedSize(horizontal: false, vertical: true)
            Button { prompt = .connect } label: {
                HStack {
                    Text(model.busy ? "处理中…" : "一键连接").font(.headline)
                    Image(systemName: "arrow.right")
                }.frame(maxWidth: .infinity, minHeight: 46)
                    .foregroundStyle(Color(red: 0.03, green: 0.22, blue: 0.19))
                    .background(mint, in: RoundedRectangle(cornerRadius: 14))
            }.buttonStyle(.plain).disabled(model.busy || model.wireless == nil || !model.account.valid)
                .opacity(model.busy || model.wireless == nil || !model.account.valid ? 0.62 : 1)
        }
        .padding(22).foregroundStyle(.white)
        .background(LinearGradient(colors: [Color(red: 0.035, green: 0.20, blue: 0.18), green],
                                  startPoint: .topLeading, endPoint: .bottomTrailing), in: RoundedRectangle(cornerRadius: 22))
    }

    private var credentials: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text("校园网账号").font(.headline)
                Spacer()
                Button(model.saved == model.account ? "已保存" : "保存到钥匙串") { model.store() }
                    .buttonStyle(.plain).foregroundStyle(accent).font(.callout)
                    .disabled(!model.account.valid || model.saved == model.account)
            }
            HStack {
                Image(systemName: "person").frame(width: 24).foregroundStyle(.secondary)
                TextField("学号或账号", text: $model.account.number)
                    #if os(iOS)
                    .textInputAutocapitalization(.never).autocorrectionDisabled()
                    .textContentType(.username)
                    #endif
            }.padding(12).background(background, in: RoundedRectangle(cornerRadius: 12))
            HStack {
                Image(systemName: "lock").frame(width: 24).foregroundStyle(.secondary)
                SecureField("校园网密码", text: $model.account.password)
                    #if os(iOS)
                    .textContentType(.password)
                    #endif
            }.padding(12).background(background, in: RoundedRectangle(cornerRadius: 12))
            Picker("运营商", selection: $model.account.carrier) {
                ForEach(Carrier.allCases) { carrier in Text(carrier.rawValue).tag(carrier) }
            }.pickerStyle(.segmented).labelsHidden()
        }.textFieldStyle(.plain).padding(18).disabled(model.busy)
            .background(surface, in: RoundedRectangle(cornerRadius: 18))
    }

    private var controls: some View {
        VStack(alignment: .leading, spacing: 12) {
            Toggle(isOn: Binding(get: { model.automatic && model.saved == model.account },
                                 set: { if $0 { prompt = .enable } else { model.setAutomatic(false) } })) {
                Text("自动登录").font(.headline)
            }.toggleStyle(.switch).disabled(model.saved == nil || model.saved != model.account || model.busy)
            #if os(iOS)
            Text("保存账号后可开启。回到前台或应用在前台运行时检测。")
                .font(.footnote).foregroundStyle(.secondary)
            #else
            Text("保存账号后可开启。助手运行时每 30 秒检查一次。")
                .font(.footnote).foregroundStyle(.secondary)
            #endif
            Divider()
            HStack {
                Button { if let url = model.page { openURL(url) } } label: {
                    Label("学校认证页", systemImage: "safari")
                }.foregroundStyle(accent).disabled(model.page == nil)
                Spacer()
                if model.saved != nil {
                    Button("移除账号") { prompt = .erase }.foregroundStyle(.secondary)
                }
            }.font(.callout).buttonStyle(.plain).disabled(model.busy)
        }.padding(18).background(surface, in: RoundedRectangle(cornerRadius: 18))
    }
}
