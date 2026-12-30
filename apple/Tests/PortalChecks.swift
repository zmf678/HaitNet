import Foundation

@main
struct PortalChecks {
    static func main() async throws {
        let address = "192.0.2.5"
        let user = Account(number: "demo_1", password: "a+b&c?#%测", carrier: .campus)
        let sample = #"{"portalForm":{"wlanuserip":"192.0.2.5","wlanacname":"HAIT-SR8808"},"serverForm":{},"portalconfig":{}}"#
        func http(_ status: Int, _ body: String = "") -> Response {
            Response(status: status, data: Data(body.utf8), location: "")
        }
        func fixture(_ body: String, blocked: Bool = false, _ handler: @escaping (URLRequest) throws -> Response) -> Portal {
            Portal(ip: address, send: { request in
                let path = request.url!.path
                if path == "/PortalJsonAction.do" { return http(200, body) }
                return try handler(request)
            }, stillOnWiFi: { !blocked })
        }
        func expect(_ condition: Bool, _ message: String) {
            if !condition { fatalError(message) }
            print("PASS \(message)")
        }
        let noSecrets: (URLRequest) -> Response = { _ in fatalError("Unexpected submission") }
        for invalid in ["<html>", "{}", sample.replacingOccurrences(of: address, with: "192.0.2.9"),
                        sample.replacingOccurrences(of: "HAIT-SR8808", with: "foreign")] {
            do { _ = try await fixture(invalid, noSecrets).login(user); fatalError("Accepted invalid portal") }
            catch PortalFailure.invalidSession { print("PASS invalid session blocked") }
        }
        do { _ = try await fixture(sample, blocked: true, noSecrets).login(user); fatalError("Wrong Wi-Fi") }
        catch PortalFailure.changed { print("PASS wrong Wi-Fi") }
        for flag in [#""authByRas":true"#, #""dropMacAuth":1"#] {
            let body = "{" + flag + "," + sample.dropFirst()
            do { _ = try await fixture(body, noSecrets).login(user); fatalError("Extra verification") }
            catch PortalFailure.extraStep { print("PASS web verification") }
        }
        let passwordCheck = fixture(sample) { request in
            expect(request.url!.absoluteString == Portal.rules && request.httpMethod == "POST", "fixed rules endpoint")
            return http(200, #"{"result":1,"data":{"passed":false}}"#)
        }
        expect(try await passwordCheck.login(user) == .passwordRule, "mandatory password change")
        let school = fixture(sample) { request in
            expectNoSecrets(request)
            return http(200, "HAIT-SR8808 wlanuserip")
        }
        expect(await school.check() == .campus, "matching portal evidence")
        let partial = fixture(sample) { request in
            http(200, request.url!.absoluteString == Portal.probes[1] ? "HAIT-SR8808 wlanuserip" : "other")
        }
        expect(await partial.check() == .unavailable, "one intercepted response insufficient")
        for carrier in Carrier.allCases {
            var input = user
            input.carrier = carrier
            var count = 0
            let client = fixture(sample) { request in
                if request.url!.absoluteString == Portal.rules { return http(200, "{}") }
                let components = URLComponents(url: request.url!, resolvingAgainstBaseURL: false)!
                expect(components.host == "211.69.15.10" && components.port == 6060 && components.path == "/quickauth.do", "fixed submission endpoint")
                let args = Dictionary(uniqueKeysWithValues: components.queryItems!.map { ($0.name, $0.value ?? "") })
                expect(args["userid"] == user.number + carrier.suffix && args["passwd"] == user.password, "encoded \(carrier.rawValue) account")
                count += 1
                return http(200, #"{"code":4}"#)
            }
            expect(try await client.login(input) == .rejected && count == 1, "reject without second submission")
        }
        for code in ["0", "unknown"] {
            let ok = fixture(sample) { request in
                if request.url!.absoluteString == Portal.rules { return http(200, "{}") }
                if request.url!.path == "/quickauth.do" { return http(200, "{\"code\":\"\(code)\"}") }
                expectNoSecrets(request)
                return http(204)
            }
            expect(try await ok.login(user) == .connected, "verify internet after \(code)")
        }
        print("Offline Apple checks passed")
    }

    static func expectNoSecrets(_ request: URLRequest) {
        precondition(Portal.probes.contains(request.url!.absoluteString) && request.httpBody == nil)
    }
}
