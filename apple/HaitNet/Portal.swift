import Foundation

enum Carrier: String, CaseIterable, Codable, Identifiable {
    case campus = "本地", mobile = "移动", unicom = "联通", telecom = "电信"
    var id: String { rawValue }
    var suffix: String {
        switch self {
        case .campus: return "@gxylocal"
        case .mobile: return "@gxyyd"
        case .unicom: return "@gxylt"
        case .telecom: return "@gxydx"
        }
    }
}

struct Account: Codable, Equatable {
    var number = ""
    var password = ""
    var carrier: Carrier = .campus
    var valid: Bool {
        number.range(of: #"^[A-Za-z0-9._]{1,80}\z"#, options: .regularExpression) != nil &&
        !password.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
    }
}

struct Response {
    let status: Int
    let data: Data
    let location: String
    var json: [String: Any]? {
        guard status == 200 else { return nil }
        return (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
    }
}

enum PortalFailure: Error {
    case network, invalidSession, extraStep, changed, invalidAccount
}

enum Outcome: Equatable {
    case online, campus, unavailable, connected, pending, uncertain, rejected, passwordRule
}

typealias Send = (URLRequest) async throws -> Response

final class Transport: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
    // The request may contain credentials. Never follow a redirect, keep a disk cache or log a URL.
    func urlSession(_ session: URLSession, task: URLSessionTask,
                    willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest,
                    completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }

    static func session() -> URLSession {
        let config = URLSessionConfiguration.ephemeral
        config.requestCachePolicy = .reloadIgnoringLocalCacheData
        config.urlCache = nil
        config.urlCredentialStorage = nil
        config.allowsCellularAccess = false
        config.waitsForConnectivity = false
        config.timeoutIntervalForResource = 5
        config.connectionProxyDictionary = [:]
        return URLSession(configuration: config, delegate: Transport(), delegateQueue: nil)
    }

    static func send(using session: URLSession) -> Send {
        return { request in
            let (data, response) = try await session.data(for: request)
            guard let http = response as? HTTPURLResponse, data.count <= 512 * 1024 else {
                throw PortalFailure.network
            }
            return Response(status: http.statusCode, data: data,
                            location: http.value(forHTTPHeaderField: "Location") ?? "")
        }
    }
}

struct Portal {
    static let base = "http://211.69.15.10:6060"
    static let controller = "HAIT-SR8808"
    static let rules = "http://211.69.15.36:8080/ext/check-password/complexity"
    static let probes = [
        "http://connect.rom.miui.com/generate_204",
        "http://www.msftconnecttest.com/connecttest.txt",
        "https://www.apple.com/library/test/success.html"
    ]
    let ip: String
    let send: Send
    let stillOnWiFi: () -> Bool

    private var query: String { "wlanuserip=\(ip)&wlanacname=\(Self.controller)" }
    var page: URL { URL(string: "\(Self.base)/portalReceiveAction.do?\(query)")! }

    private func request(_ address: String) throws -> URLRequest {
        try Task.checkCancellation()
        guard stillOnWiFi() else { throw PortalFailure.changed }
        guard let url = URL(string: address) else { throw PortalFailure.network }
        var req = URLRequest(url: url, timeoutInterval: 4)
        req.setValue(page.absoluteString, forHTTPHeaderField: "Referer")
        req.setValue("application/json", forHTTPHeaderField: "Accept")
        return req
    }

    private enum Probe { case passed, campus, failed }
    private func probe(_ index: Int) async -> Probe {
        guard stillOnWiFi(), !Task.isCancelled else { return .failed }
        let req = URLRequest(url: URL(string: Self.probes[index])!, timeoutInterval: 2.6)
        guard let reply = try? await send(req) else { return .failed }
        let body = String(decoding: reply.data.prefix(8192), as: UTF8.self)
        if index == 0 && reply.status == 204 { return .passed }
        if index == 1 && reply.status == 200 && body == "Microsoft Connect Test" { return .passed }
        if index == 2 && reply.status == 200 &&
            body.lowercased().filter({ !$0.isWhitespace }) == "<html><head><title>success</title></head><body>success</body></html>" {
            return .passed
        }
        let landing = Self.base + "/portalReceiveAction.do"
        if (300..<400).contains(reply.status) && reply.location.hasPrefix(landing + "?") { return .campus }
        if reply.status == 200 && (body.contains(landing) ||
            (body.contains(Self.controller) && body.contains("wlanuserip"))) { return .campus }
        return .failed
    }

    func check() async -> Outcome {
        await withTaskGroup(of: Probe.self) { group in
            for index in 0..<3 { group.addTask { await probe(index) } }
            var matches = 0
            for await evidence in group {
                if evidence == .passed {
                    group.cancelAll()
                    return .online
                }
                if evidence == .campus { matches += 1 }
            }
            return matches >= 2 ? .campus : .unavailable
        }
    }

    private func value(_ object: [String: Any], _ key: String) -> String {
        if let s = object[key] as? String { return s }
        if let n = object[key] as? NSNumber { return n.stringValue }
        return ""
    }

    private func encoded(_ string: String) -> String {
        let allowed = CharacterSet(charactersIn: "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~")
        return string.addingPercentEncoding(withAllowedCharacters: allowed) ?? ""
    }

    // Never accept a portal URL from the Wi-Fi network. The login target is fixed.
    func login(_ account: Account) async throws -> Outcome {
        guard account.valid else { throw PortalFailure.invalidAccount }
        let initURL = "\(Self.base)/PortalJsonAction.do?\(query)&viewStatus=1"
        let payload = try await send(request(initURL))
        guard let data = payload.json,
              let form = data["portalForm"] as? [String: Any],
              let server = data["serverForm"] as? [String: Any],
              let settings = data["portalconfig"] as? [String: Any],
              value(form, "wlanuserip") == ip,
              value(form, "wlanacname").uppercased() == Self.controller else {
            throw PortalFailure.invalidSession
        }
        let extra = ["authByRas", "dropMacAuth"].contains { ["true", "1"].contains(value(data, $0).lowercased()) }
        guard !extra, value(settings, "checkOnlineFlag") != "1",
              ["", "0"].contains(value(settings, "listpasscode")) else { throw PortalFailure.extraStep }

        let user = account.number + account.carrier.suffix
        let policy: [String: Any] = [
            "userId": user, "password": account.password, "requireSpecialChar": false,
            "minLength": 8, "maxLength": 200, "minCharTypeCount": 3,
            "requireLowerCase": false, "requireUpperCase": false, "requireDigit": false
        ]
        var rules = try request(Self.rules)
        rules.httpMethod = "POST"
        rules.setValue("application/json;charset=UTF-8", forHTTPHeaderField: "Content-Type")
        rules.httpBody = try JSONSerialization.data(withJSONObject: policy)
        let validation = try await send(rules)
        if let response = validation.json, value(response, "result") == "1",
           let detail = response["data"] as? [String: Any],
           ["false", "0"].contains(value(detail, "passed").lowercased()) { return .passwordRule }

        let fields: [(String, String)] = [
            ("userid", user), ("passwd", account.password.filter { !$0.isWhitespace }),
            ("wlanuserip", ip), ("wlanacname", value(form, "wlanacname")),
            ("wlanacIp", value(server, "serverip")), ("ssid", value(form, "ssid")),
            ("vlan", value(form, "vlan")), ("mac", value(form, "mac")),
            ("version", value(server, "portalVer")), ("portalpageid", value(settings, "id")),
            ("timestamp", value(settings, "timestamp")), ("uuid", value(settings, "uuid")),
            ("portaltype", value(data, "portaltypeDefaultVal")), ("hostname", ""), ("bindCtrlId", "")
        ]
        let args = fields.map { encoded($0.0) + "=" + encoded($0.1) }.joined(separator: "&")
        let auth = try request("\(Self.base)/quickauth.do?" + args)
        let reply = try? await send(auth)
        if reply?.status == 401 { return .rejected }
        let code = value(reply?.json ?? [:], "code")
        if code != "0" && code.range(of: #"^-?[0-9]{1,8}\z"#, options: .regularExpression) != nil {
            return .rejected
        }
        if code == "0" { try await Task.sleep(nanoseconds: 1_800_000_000) }
        try Task.checkCancellation()
        guard stillOnWiFi() else { throw PortalFailure.changed }
        if await check() == .online { return .connected }
        return code == "0" ? .pending : .uncertain
    }
}
