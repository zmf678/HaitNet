// Read the public share certificate and verify its chain with the macOS trust store.
// The separate Apple Archive check uses this public key to validate the signed workflow.
import Foundation
import Security
import CryptoKit

enum Invalid: Error { case file, certificate, trust, key }

let input = try Data(contentsOf: URL(fileURLWithPath: CommandLine.arguments[1]))
guard input.count >= 12, input.prefix(4) == Data("AEA1".utf8) else { throw Invalid.file }
let count = input[8..<12].reversed().reduce(0) { ($0 << 8) + Int($1) }
guard count > 0, count <= input.count - 12 else { throw Invalid.file }
let auth = try PropertyListSerialization.propertyList(from: input.subdata(in: 12..<(12 + count)), format: nil)
guard let info = auth as? [String: Any], let data = info["SigningCertificateChain"] as? [Data],
      data.count >= 2 else { throw Invalid.certificate }
let chain = try data.map { der -> SecCertificate in
    guard let cert = SecCertificateCreateWithData(nil, der as CFData) else { throw Invalid.certificate }
    return cert
}
var reference: SecTrust?
guard SecTrustCreateWithCertificates(chain as CFArray, SecPolicyCreateBasicX509(), &reference) == errSecSuccess,
      let trust = reference, SecTrustEvaluateWithError(trust, nil) else { throw Invalid.trust }
guard let key = SecCertificateCopyKey(chain[0]), let external = SecKeyCopyExternalRepresentation(key, nil)
    else { throw Invalid.key }
let signingKey = try P256.Signing.PublicKey(x963Representation: external as Data)
try (signingKey.pemRepresentation + "\n").write(toFile: CommandLine.arguments[2], atomically: true, encoding: .utf8)
print("Validated share certificate chain")
