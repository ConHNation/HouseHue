import AppKit
import SwiftUI
import ServiceManagement

func tests(){
    var patch=Patch()
    var p=[UInt8](repeating:0,count:638)
    p[1]=16;p.replaceSubrange(4..<13,with:"ASC-E1.17".utf8);p[21]=4;p[43]=2;p[114]=1;p[117]=2;p[118]=161;p[122]=1;p[123]=2;p[124]=1
    let f:[UInt8]=[128,0,0,0,255,50,0]
    p.replaceSubrange(126..<133,with:f)
    precondition(patch.parse(p)==f)
    p[112]=128;precondition(patch.parse(p)==nil)
    p[112]=64;precondition(patch.parse(p)==[])
    patch.sacn=false;patch.universe=0
    let a=Array("Art-Net".utf8)+[0,0,80,0,14,0,0,0,0,0,8]+f+[0]
    precondition(patch.parse(a)==f)
    precondition((look(f)["dynamics"] as? [String:Int])?["duration"]==5000)
    precondition((look([255,0,0,0,0,0,128])["on"] as? [String:Bool])?["on"]==false)
    var hit=false
    let input=try! Input(patch){hit=$0==f}
    let fd=socket(AF_INET,SOCK_DGRAM,0)
    var target=sockaddr_in()
    target.sin_len=UInt8(MemoryLayout<sockaddr_in>.size);target.sin_family=sa_family_t(AF_INET);target.sin_port=patch.port.bigEndian
    inet_pton(AF_INET,patch.local,&target.sin_addr)
    _=withUnsafePointer(to:&target){ptr in ptr.withMemoryRebound(to:sockaddr.self,capacity:1){sendto(fd,a,a.count,0,$0,socklen_t(MemoryLayout<sockaddr_in>.size))}}
    withExtendedLifetime(input){RunLoop.main.run(until:Date().addingTimeInterval(0.5))}
    close(fd);precondition(hit)
    print("PASS Mac UDP, sACN/Art-Net decoding, shutter and fade")
}
@main struct Check { static func main(){ tests() } }
