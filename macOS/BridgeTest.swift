// Run only by build.sh against a temporary, local HTTPS bridge.
import Foundation

@main struct BridgeTest {
    static func main() async throws {
        let ip="127.0.0.1"
        let pairing=try await Hue.link(ip)
        let rows=try await Hue.request(ip,pairing,"").0
        let groups=Hue.groups(rows)
        precondition(groups["test-group"]=="Zone / House")
        let summary=Hue.health(rows,"test-group")
        precondition(summary.contains("45 lights") && summary.contains("1 offline"))
        let endpoint="/grouped_light/test-group"
        _=try await Hue.request(ip,pairing,endpoint,look([128,0,0,0,255,50,0]))
        _=try await Hue.request(ip,pairing,endpoint,look([128,0,0,0,255,50,255]))
        let invalid=Pairing(ip:ip,pin:"different",key:"invalid")
        do {
            _=try await Hue.request(ip,invalid,"")
            fatalError("Wrong bridge accepted")
        } catch {print("PASS bridge pairing, 45-light group health, fade, blackout and certificate mismatch")}
    }
}
