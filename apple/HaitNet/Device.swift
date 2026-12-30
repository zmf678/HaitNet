import Foundation
import Network
import Security
import Darwin

struct Wireless: Equatable {
    let name: String
    let ip: String

    static func current(_ name: String) -> Wireless? {
        var head: UnsafeMutablePointer<ifaddrs>?
        guard !name.isEmpty, getifaddrs(&head) == 0, let first = head else { return nil }
        defer { freeifaddrs(head) }
        for item in sequence(first: first, next: { $0.pointee.ifa_next }) {
            let info = item.pointee
            guard String(cString: info.ifa_name) == name,
                  info.ifa_flags & UInt32(IFF_UP) != 0,
                  let address = info.ifa_addr, address.pointee.sa_family == AF_INET else { continue }
            var text = [CChar](repeating: 0, count: Int(NI_MAXHOST))
            guard getnameinfo(address, socklen_t(address.pointee.sa_len), &text, socklen_t(text.count),
                              nil, 0, NI_NUMERICHOST) == 0 else { continue }
            let ip = String(cString: text)
            if !ip.hasPrefix("169.254.") && !ip.hasPrefix("127.") && ip != "0.0.0.0" {
                return Wireless(name: name, ip: ip)
            }
        }
        return nil
    }
}

enum Vault {
    private static var query: [String: Any] {
        [kSecClass as String: kSecClassGenericPassword,
         kSecAttrService as String: Bundle.main.bundleIdentifier ?? "HaitNet",
         kSecAttrAccount as String: "campus-profile"]
    }
    enum Failure: Error { case unavailable }

    static func load() throws -> Account? {
        var q = query
        q[kSecReturnData as String] = true
        q[kSecMatchLimit as String] = kSecMatchLimitOne
        var result: CFTypeRef?
        let code = SecItemCopyMatching(q as CFDictionary, &result)
        if code == errSecItemNotFound { return nil }
        guard code == errSecSuccess, let data = result as? Data else { throw Failure.unavailable }
        return try JSONDecoder().decode(Account.self, from: data)
    }

    static func save(_ account: Account) throws {
        let data = try JSONEncoder().encode(account)
        let update = [kSecValueData as String: data]
        var code = SecItemUpdate(query as CFDictionary, update as CFDictionary)
        if code == errSecItemNotFound {
            var attributes = query
            attributes[kSecValueData as String] = data
            #if os(iOS)
            attributes[kSecAttrAccessible as String] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
            #endif
            code = SecItemAdd(attributes as CFDictionary, nil)
        }
        guard code == errSecSuccess else { throw Failure.unavailable }
    }

    static func remove() throws {
        let code = SecItemDelete(query as CFDictionary)
        guard code == errSecSuccess || code == errSecItemNotFound else { throw Failure.unavailable }
    }
}
