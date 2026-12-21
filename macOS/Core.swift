import Foundation
import Darwin
import CryptoKit
import Security

typealias Object = [String:Any]
struct Problem: LocalizedError {
    let message:String
    init(_ message:String) { self.message = message }
    var errorDescription:String? { message }
}

struct Patch: Codable, Equatable {
    var local = "127.0.0.1"
    var source = "127.0.0.1"
    var adapter = ""
    var sacn = true
    var universe = 1
    var address = 1
    var port:UInt16 { sacn ? 5568 : 6454 }
    var label:String { sacn ? "sACN" : "Art-Net" }
    var valid:Bool {
        isIP(local) && isIP(source) && (1...506).contains(address) &&
        (sacn ? (1...63999) : (0...32767)).contains(universe)
    }
    func parse(_ p:[UInt8]) -> [UInt8]? {
        guard valid else {return nil}
        func word(_ n:Int) -> Int { Int(p[n])*256+Int(p[n+1]) }
        let start:Int
        if sacn {
            guard p.count >= 126,word(0)==16,word(2)==0,
                  p[4..<16].elementsEqual(Array("ASC-E1.17".utf8)+[0,0,0]),
                  p[18...21].elementsEqual([0,0,0,4]),p[40...43].elementsEqual([0,0,0,2]),
                  p[112]&128==0,word(113)==universe,p[117]==2,p[118]==161,
                  word(119)==0,word(121)==1,word(123)<=513,word(123)+125==p.count,p[125]==0 else{return nil}
            if p[112]&64 != 0 {return []}
            start=125+address
        } else {
            guard p.count >= 18,p.prefix(8).elementsEqual(Array("Art-Net".utf8)+[0]),
                  word(8)==80,word(10)>=14,Int(p[14])+256*Int(p[15])==universe,
                  word(16)<=512,word(16)>=address+6,word(16)+18<=p.count else{return nil}
            start=17+address
        }
        guard start+7<=p.count else{return nil}
        return Array(p[start..<start+7])
    }
}
func isIP(_ s:String)->Bool { var ip=in_addr();return inet_pton(AF_INET,s,&ip)==1 && ip.s_addr != 0 }
func interfaces()->[(String,String)] {
    var first:UnsafeMutablePointer<ifaddrs>?
    guard getifaddrs(&first)==0,let head=first else{return []}
    defer {freeifaddrs(head)}
    var result:[(String,String)]=[]
    for item in sequence(first:head,next:{$0.pointee.ifa_next}) {
        let i=item.pointee
        guard i.ifa_flags & UInt32(IFF_UP) != 0,let a=i.ifa_addr,Int32(a.pointee.sa_family)==AF_INET else {continue}
        var buf=[CChar](repeating:0,count:Int(NI_MAXHOST))
        if getnameinfo(a,socklen_t(a.pointee.sa_len),&buf,socklen_t(buf.count),nil,0,NI_NUMERICHOST)==0 {
            result.append((String(cString:i.ifa_name),String(cString:buf)))
        }
    }
    return result.sorted { $0.0 < $1.0 }
}
final class Input {
    let reader:DispatchSourceRead
    init(_ patch:Patch,_ output:@escaping ([UInt8])->Void) throws {
        guard patch.valid else {throw Problem("Check the address, universe and IPv4 fields.")}
        let fd=socket(AF_INET,SOCK_DGRAM,0)
        guard fd>=0 else{throw Problem("Unable to create UDP input.")}
        var bindTo=sockaddr_in()
        bindTo.sin_len=UInt8(MemoryLayout<sockaddr_in>.size)
        bindTo.sin_family=sa_family_t(AF_INET)
        bindTo.sin_port=patch.port.bigEndian
        inet_pton(AF_INET,patch.local,&bindTo.sin_addr)
        let ok=withUnsafePointer(to:&bindTo){ ptr in
            ptr.withMemoryRebound(to:sockaddr.self,capacity:1){ Darwin.bind(fd,$0,socklen_t(MemoryLayout<sockaddr_in>.size)) }
        }
        guard ok==0 else {
            let used=errno==EADDRINUSE
            close(fd)
            throw Problem(used ? "UDP \(patch.port) is busy. Check other receivers or switch protocol on both ends." : "Check the Mac IP in Console settings.")
        }
        var expected=in_addr()
        inet_pton(AF_INET,patch.source,&expected)
        reader=DispatchSource.makeReadSource(fileDescriptor:fd,queue:.main)
        reader.setCancelHandler{close(fd)}
        reader.setEventHandler{
            var bytes=[UInt8](repeating:0,count:1500)
            for _ in 0..<64 {
                var src=sockaddr_in()
                var size=socklen_t(MemoryLayout<sockaddr_in>.size)
                let n=withUnsafeMutablePointer(to:&src){ ptr in
                    ptr.withMemoryRebound(to:sockaddr.self,capacity:1){recvfrom(fd,&bytes,1500,MSG_DONTWAIT,$0,&size)}
                }
                if n<0 {break}
                if src.sin_addr.s_addr==expected.s_addr,let f=patch.parse(Array(bytes.prefix(n))) {output(f)}
            }
        }
        reader.resume()
    }
    deinit {reader.cancel()}
}
func look(_ f:[UInt8])->Object {
    let on=f[0]>0 && f[6]<128
    var body:Object=["on":["on":on],"dynamics":["duration":f[6]>=128 ? 0 : Int(f[5])*100]]
    guard on else{return body}
    body["dimming"]=["brightness":max(1,(Double(f[0])*1000/255).rounded()/10)]
    if f[1...3].allSatisfy({$0==0}) {
        body["color_temperature"]=["mirek":Int((153+347*Double(f[4])/255).rounded())]
    } else {
        func linear(_ v:UInt8)->Double {let x=Double(v)/255;return x<=0.04045 ? x/12.92 : pow((x+0.055)/1.055,2.4)}
        let r=linear(f[1]),g=linear(f[2]),b=linear(f[3])
        let x=0.664511*r+0.154324*g+0.162028*b
        let y=0.283881*r+0.668433*g+0.047685*b
        let z=0.000088*r+0.07231*g+0.986039*b
        body["color"]=["xy":["x":x/(x+y+z),"y":y/(x+y+z)]]
    }
    return body
}
struct Pairing:Codable {
    var ip:String
    let pin:String
    let key:String
    static var query:Object { [kSecClass as String:kSecClassGenericPassword,kSecAttrService as String:"com.haydenproductions.HouseHue",kSecAttrAccount as String:"bridge"] }
    static func read()->Pairing? {
        var q=query; q[kSecReturnData as String]=true
        var data:CFTypeRef?
        guard SecItemCopyMatching(q as CFDictionary,&data)==errSecSuccess,let bytes=data as? Data else{return nil}
        return try? JSONDecoder().decode(Pairing.self,from:bytes)
    }
    func save() throws {
        var q=Self.query
        let value=[kSecValueData as String:try JSONEncoder().encode(self)]
        var code=SecItemUpdate(q as CFDictionary,value as CFDictionary)
        if code==errSecItemNotFound {
            q[kSecValueData as String]=value[kSecValueData as String]
            code=SecItemAdd(q as CFDictionary,nil)
        }
        if code != errSecSuccess {throw Problem("Keychain could not save pairing. Allow Keychain access and reconnect.")}
    }
}
final class Pin:NSObject,URLSessionTaskDelegate,@unchecked Sendable {
    var fingerprint:String?
    init(_ known:String?) {fingerprint=known}
    func urlSession(_ session:URLSession, didReceive challenge:URLAuthenticationChallenge,completionHandler:@escaping (URLSession.AuthChallengeDisposition,URLCredential?)->Void){
        guard challenge.protectionSpace.authenticationMethod==NSURLAuthenticationMethodServerTrust,
              let trust=challenge.protectionSpace.serverTrust,let cert=(SecTrustCopyCertificateChain(trust) as? [SecCertificate])?.first else {completionHandler(.cancelAuthenticationChallenge,nil);return}
        let actual=Data(SHA256.hash(data:SecCertificateCopyData(cert) as Data)).base64EncodedString()
        guard fingerprint==nil || fingerprint==actual else{completionHandler(.cancelAuthenticationChallenge,nil);return}
        fingerprint=actual;completionHandler(.useCredential,URLCredential(trust:trust))
    }
    func urlSession(_ session:URLSession,task:URLSessionTask,willPerformHTTPRedirection response:HTTPURLResponse,newRequest request:URLRequest,completionHandler:@escaping (URLRequest?)->Void){completionHandler(nil)}
}
enum Hue {
    static func discover() async throws -> [String] {
        let (data,_)=try await URLSession.shared.data(for:URLRequest(url:URL(string:"https://discovery.meethue.com/")!,timeoutInterval:5))
        let rows=try JSONSerialization.jsonObject(with:data) as? [Object] ?? []
        return rows.compactMap{$0["internalipaddress"] as? String}.filter{isIP($0)}
    }
    static func request(_ ip:String,_ pair:Pairing?,_ path:String,_ body:Object?=nil) async throws -> ([Object],String){
        guard isIP(ip),let url=URL(string:"https://"+ip+(pair==nil ? "/api":"/clip/v2/resource"+path)) else {throw Problem("Enter a bridge IPv4 address.")}
        let pin=Pin(pair?.pin)
        let session=URLSession(configuration:.ephemeral,delegate:pin,delegateQueue:nil)
        defer{session.invalidateAndCancel()}
        var req=URLRequest(url:url,timeoutInterval:pair == nil ? 20 : 5)
        if let pair { req.setValue(pair.key,forHTTPHeaderField:"hue-application-key") }
        if let body {
            req.httpMethod=pair==nil ? "POST":"PUT"
            req.setValue("application/json",forHTTPHeaderField:"Content-Type")
            req.httpBody=try JSONSerialization.data(withJSONObject:body)
        }
        let (data,res)=try await session.data(for:req)
        guard let http=res as? HTTPURLResponse,(200...299).contains(http.statusCode),let fingerprint=pin.fingerprint else {throw Problem("Bridge rejected request. Check pairing.")}
        let obj=try JSONSerialization.jsonObject(with:data)
        if let list=obj as? [Object],pair==nil {return (list,fingerprint)}
        guard let root=obj as? Object,let rows=root["data"] as? [Object],(root["errors"] as? [Object])?.isEmpty==true else{throw Problem("Hue rejected the command. Check the selected zone.")}
        return (rows,fingerprint)
    }
    static func link(_ ip:String) async throws -> Pairing {
        let (rows,pin)=try await request(ip,nil,"",["devicetype":"househue#mac"])
        guard let key=(rows.first?["success"] as? Object)?["username"] as? String else{throw Problem("Press the bridge link button and click Connect again.")}
        return Pairing(ip:ip,pin:pin,key:key)
    }
    static func groups(_ rows:[Object])->[String:String] {
        var result=[String:String]()
        for row in rows {
            guard let type=row["type"] as? String,["zone","room"].contains(type),
                  let name=(row["metadata"] as? Object)?["name"] as? String,
                  let id=(row["services"] as? [Object])?.first(where:{$0["rtype"] as? String=="grouped_light"})?["rid"] as? String else{continue}
            result[id]=type.capitalized+" / "+name
        }
        return result
    }
    static func health(_ rows:[Object],_ id:String)->String {
        func owner(_ row:Object?)->String? {(row?["owner"] as? Object)?["rid"] as? String}
        guard !id.isEmpty else{return "Bridge online • Choose a room or zone"}
        guard let parent=owner(rows.first{$0["id"] as? String==id}),
              let children=rows.first(where:{$0["id"] as? String==parent})?["children"] as? [Object] else{return "Group unavailable • Reconnect"}
        let ids=Set(children.compactMap{$0["rid"] as? String})
        var states=[String:String]()
        for row in rows where row["type"] as? String=="zigbee_connectivity" {if let key=owner(row){states[key]=row["status"] as? String}}
        var total=0,bad=0,unknown=0
        for row in rows where row["type"] as? String=="light" {
            let key=owner(row) ?? ""
            guard ids.contains(key)||ids.contains(row["id"] as? String ?? "") else{continue}
            total+=1
            switch states[key] {case "connected":break;case "disconnected","connectivity_issue":bad+=1;default:unknown+=1}
        }
        return "Bridge online • \(total) lights • \(bad) offline or impaired • \(unknown) unknown"
    }
}
