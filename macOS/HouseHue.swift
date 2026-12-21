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
    let a:[UInt8]=Array("Art-Net".utf8)+[0,0,80,0,14,0,0,0,0,0,8]+f+[0]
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

@MainActor final class Desk:ObservableObject {
    @Published var patch=Patch()
    @Published var bridge=""
    @Published var groups=[String:String]()
    @Published var selected="" { didSet {if !selected.isEmpty {defaults.set(selected,forKey:"group")}; healthAt=0} }
    @Published var health="Bridge not connected"
    @Published var message="Choose Find bridge, press the bridge button, then Connect."
    @Published var inputStatus="Starting preview…"
    @Published var levels="Waiting for console levels"
    @Published var busy=false
    @Published var live=false
    @Published var valid=false
    @Published var manual=false
    @Published var sending=false
    @Published var whitePending=false
    @Published var starting=true
    @Published var login=SMAppService.mainApp.status == .enabled
    let defaults=UserDefaults.standard
    let logURL=FileManager.default.urls(for:.applicationSupportDirectory,in:.userDomainMask)[0].appendingPathComponent("HouseHue/HouseHue.log")
    var cred:Pairing?
    var input:Input?
    var timer:Timer?
    var frame=[UInt8](),last=[UInt8]()
    var seen = -100.0, next=0.0,healthAt=0.0,networkAt=0.0,reconnectAt=0.0
    var activity:NSObjectProtocol?
    var checking=false,signalLost=false,bridgeError=false
    var received=0,generation=0
    var badge:((String)->Void)?
    var now:Double {ProcessInfo.processInfo.systemUptime}
    var locked:Bool {starting || busy || live || sending || whitePending}
    var ready:Bool {cred != nil && groups[selected] != nil}
    var status:String {live ? "LIVE" : manual ? "MANUAL WHITE":"PREVIEW"}
    var stateColor:String {input==nil || bridgeError || signalLost ? "red" : live ? "green":"yellow"}
    func log(_ line:String){
        let fm=FileManager.default
        do{
            try fm.createDirectory(at:logURL.deletingLastPathComponent(),withIntermediateDirectories:true)
            if ((try? logURL.resourceValues(forKeys:[.fileSizeKey]).fileSize) ?? 0)>524288 {
                let old=logURL.appendingPathExtension("old")
                try? fm.removeItem(at:old);try fm.moveItem(at:logURL,to:old)
            }
            if !fm.fileExists(atPath:logURL.path){fm.createFile(atPath:logURL.path,contents:nil)}
            let file=try FileHandle(forWritingTo:logURL)
            defer {try? file.close()}
            try file.seekToEnd()
            try file.write(contentsOf:Data((ISO8601DateFormatter().string(from:Date())+" "+line+"\n").utf8))
        }catch{}
    }
    func export(){
        let panel=NSSavePanel();panel.nameFieldStringValue="HouseHue-diagnostics.txt"
        guard panel.runModal() == .OK,let url=panel.url else{return}
        var text="HouseHue Mac 2.1.1 • "+ProcessInfo.processInfo.operatingSystemVersionString+"\n"
        text+="\(patch.label) universe=\(patch.universe) address=\(patch.address) samePC=\(patch.source==patch.local) frames=\(received) \(status)\n\(health)\n"
        for file in [logURL.appendingPathExtension("old"),logURL] {text+=(try? String(contentsOf:file,encoding:.utf8)) ?? ""}
        do{try text.write(to:url,atomically:true,encoding:.utf8);message="Diagnostics saved."}catch{message="Could not save. Choose another folder."}
    }
    func start(_ atLogin:Bool){
        log("Launch 2.1.1")
        if let saved=defaults.data(forKey:"patch"),let p=try? JSONDecoder().decode(Patch.self,from:saved),p.valid {patch=p}
        else if let nic=interfaces().first(where:{$0.0.hasPrefix("en")}) {
            patch.local=nic.1;patch.source=nic.1;patch.adapter=nic.0
        }
        Task {
            if atLogin {try? await Task.sleep(nanoseconds:10_000_000_000)}
            cred=Pairing.read();bridge=cred?.ip ?? ""
            starting=false;listen()
            timer=Timer(timeInterval:0.05,repeats:true){[weak self] _ in Task { @MainActor in self?.tick() }}
            RunLoop.main.add(timer!,forMode:.common)
            if cred != nil {connect()}
        }
    }
    func setLogin(_ value:Bool){
        do {
            if value {try SMAppService.mainApp.register()}else{try SMAppService.mainApp.unregister()}
            login=SMAppService.mainApp.status == .enabled
            if value && !login {message="Approve HouseHue in System Settings • Login Items."}
        }catch{message="Check Login Items in System Settings and run HouseHue from Applications."}
    }
    func reset(){
        guard !locked else{return}
        let code=SecItemDelete(Pairing.query as CFDictionary)
        guard code==errSecSuccess || code==errSecItemNotFound else {message="Could not remove pairing from Keychain.";return}
        cred=nil;groups=[:];selected="";bridge="";defaults.removeObject(forKey:"group")
        health="Bridge not connected";manual=false;bridgeError=false;message="Pair the bridge again to continue."
    }
    func find(){
        guard !locked else{return}
        busy=true
        Task{
            defer{busy=false}
            do{
                let ips=try await Hue.discover()
                if ips.count==1 {bridge=ips[0];message="Press the bridge link button and click Connect."}
                else {message=ips.isEmpty ? "Enter the bridge IP from the Hue app.":"Choose a bridge by entering its IP: "+ips.joined(separator:", ")}
            }catch{message="Discovery unavailable. Enter the bridge IP from the Hue app."}
        }
    }
    func connect(_ recovery:Bool=false){
        guard !locked,isIP(bridge) else{message="Enter a valid bridge IPv4 address.";return}
        busy=true;message="Connecting…";selected="";groups=[:];manual=false
        Task{
            defer{busy=false}
            do{
                var pair:Pairing
                if let known=cred,known.ip==bridge {pair=known}
                else {pair=try await Hue.link(bridge)}
                var rows:[Object]
                do {rows=try await Hue.request(pair.ip,pair,"").0}
                catch {
                    guard recovery else{throw error}
                    var found=false;rows=[]
                    for candidate in try await Hue.discover().prefix(3) where candidate != pair.ip {
                        if let result=try? await Hue.request(candidate,pair,"") {
                            rows=result.0;found=true;pair.ip=candidate;break
                        }
                    }
                    if !found {throw error}
                }
                if cred?.ip != pair.ip || cred?.key != pair.key {try pair.save()}
                bridge=pair.ip;cred=pair;groups=Hue.groups(rows)
                let old=defaults.string(forKey:"group") ?? ""
                if groups[old] != nil {selected=old}
                bridgeError=false;health=Hue.health(rows,selected);healthAt=now+30
                reconnectAt=0;log("Connected groups=\(groups.count)")
                message=groups.isEmpty ? "Create a Hue room or zone, then reconnect.":"Check the group and incoming levels before going live."
            }catch{
                bridgeError=true;health="Bridge unavailable";log("Connection failed code=\((error as NSError).code)")
                message=(error as? Problem)?.message ?? "Check the bridge, local network access and IP."
                reconnectAt=now+30
            }
        }
    }
    func listen(){
        stop();generation+=1;let token=generation
        input=nil;valid=false;frame=[];last=[];seen = -100;levels="Waiting for console levels"
        networkAt=now+10
        DispatchQueue.main.asyncAfter(deadline:.now()+0.15){
            guard token==self.generation else{return}
            do{
                self.input=try Input(self.patch){[weak self] f in
                    guard let self,token==self.generation else{return}
                    if f.isEmpty {self.lost();return}
                    self.received+=1; self.seen=self.now
                    if !self.valid {self.log("DMX signal present")}
                    self.valid=true;self.signalLost=false
                    if f != self.frame {
                        self.frame=f
                        self.levels="DIM \(f[0])    R \(f[1])    G \(f[2])    B \(f[3])    CT \(f[4])    Fade \(Double(f[5])/10)s    "+(f[6]>=128 ? "BLACKOUT":"Open")
                    }
                }
                self.inputStatus="Waiting for \(self.patch.label) on \(self.patch.local)"
                self.defaults.set(try JSONEncoder().encode(self.patch),forKey:"patch")
                self.log("Listening \(self.patch.label) U\(self.patch.universe) A\(self.patch.address)")
            }catch{self.inputStatus=error.localizedDescription;self.log("UDP bind failed port=\(self.patch.port)")}
        }
    }
    func lost(){
        valid=false;frame=[];signalLost=true;stop();log("Signal lost")
        inputStatus="Signal lost • Last look held";levels="Check console output, then restart live control."
    }
    func stop(){
        if let activity {ProcessInfo.processInfo.endActivity(activity);self.activity=nil}
        if live {log("Live stopped");live=false;message="Live control stopped. A pending command can finish."}
    }
    func go(){
        guard !locked,ready,valid,frame.count==7,now-seen<5 else{return}
        live=true;manual=false;last=[];log("Live started")
        activity=ProcessInfo.processInfo.beginActivity(options:[.idleSystemSleepDisabled,.userInitiated],reason:"Receiving live lighting cues")
    }
    func white(){
        guard ready,!busy,!whitePending else{return}
        stop();whitePending=true;manual=true;message="Requesting full white…";log("Manual white requested")
        if !sending {sendWhite()}
    }
    func sendWhite(){
        send(["on":["on":true],"dimming":["brightness":100],"color_temperature":["mirek":333],"dynamics":["duration":0]],nil)
    }
    func send(_ body:Object,_ f:[UInt8]?){
        guard let pair=cred,ready else{whitePending=false;return}
        let group=selected
        sending=true;next=now+1
        if let f {log("DMX \(f)")}
        Task{
            do{
                _=try await Hue.request(pair.ip,pair,"/grouped_light/"+group,body)
                log("Bridge acknowledged")
                if let f {last=f;if live {message="Bridge acknowledged • "+Date().formatted(date:.omitted,time:.standard)}}
                else {message="Full white acknowledged. Check the room. Start live control to hand back to MA3."}
            }catch{
                stop();bridgeError=true;log("Command failed code=\((error as NSError).code)")
                if f==nil {manual=false}
                message="Command unconfirmed. Check the lights and use independent controls.";reconnectAt=now+10
            }
            if f==nil {whitePending=false}
            sending=false
            if whitePending {sendWhite()}
        }
    }
    func tick(){
        if valid && now-seen>5 {lost()}
        if valid {
            let label="\(patch.label) connected   •   U\(patch.universe) / \(patch.address)"
            if inputStatus != label {inputStatus=label}
        }
        badge?(stateColor)
        if busy || sending || whitePending {return}
        if live && valid && ready && frame != last && (now>=next || frame[6]>=128 || (frame[0]==0 && frame[5]==0)) {
            send(look(frame),frame);return
        }
        if now>=networkAt {
            networkAt=now+10
            let list=interfaces(),matches=list.filter{$0.0==patch.adapter}
            if !list.contains(where:{$0.1==patch.local}),matches.count==1 {
                if patch.source==patch.local {patch.source=matches[0].1}
                patch.local=matches[0].1;listen();message="Mac address changed. Update the MA3 destination to "+patch.local
            } else if input==nil || (!valid && signalLost) {listen()}
        }
        guard let pair=cred,bridge==pair.ip,!checking else{return}
        if !live && reconnectAt>0 && now>=reconnectAt {connect(true);return}
        if now>=healthAt {
            checking=true;healthAt=now+30
            Task{
                defer {checking=false}
                do{
                    let rows=try await Hue.request(pair.ip,pair,"").0
                    guard !busy,pair.ip==cred?.ip else{return}
                    health=Hue.health(rows,selected);bridgeError=health.contains("unavailable") || (health.contains("offline") && !health.contains("• 0 offline"))
                    log("Health "+health)
                } catch {
                    guard !busy,pair.ip==cred?.ip else{return}
                    health="Bridge health unavailable";bridgeError=true;log("Health failed")
                    if !live {reconnectAt=now+10}
                }
            }
        }
    }
}

struct ConsoleSheet:View {
    @ObservedObject var desk:Desk
    @State var p:Patch
    @Environment(\.dismiss) private var dismiss
    var body:some View {
        VStack(alignment:.leading,spacing:16){
            Text("Console settings").font(.title2.bold())
            Picker("Protocol",selection:$p.sacn){
                Text("sACN").tag(true);Text("Art-Net").tag(false)
            }.pickerStyle(.segmented).onChange(of:p.sacn){v in p.universe=v ? 1:0}
            Menu("Use this Mac for grandMA3"){
                ForEach(interfaces().map{$0.0+" / "+$0.1},id:\.self){item in
                    Button(item){let parts=item.components(separatedBy:" / ");p.local=parts[1];p.source=p.local;p.adapter=parts[0]}
                }
            }
            Grid(alignment:.leading,horizontalSpacing:12,verticalSpacing:10){
                GridRow{Text("This Mac");TextField("LAN IPv4",text:$p.local)}
                GridRow{Text("MA3 sender");TextField("Console IPv4",text:$p.source)}
                GridRow{Text("Universe");TextField("Universe",value:$p.universe,format:.number.grouping(.never))}
                GridRow{Text("First address");TextField("1–506",value:$p.address,format:.number.grouping(.never))}
            }
            Text("Use Output Unicast in MA3. Match the destination to This Mac and use the same universe.").foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
            HStack{Button("Cancel"){dismiss()};Spacer()
                Button("Apply and preview"){
                    p.adapter=interfaces().first{$0.1==p.local}?.0 ?? ""
                    desk.patch=p;desk.listen();dismiss()
                }.disabled(!p.valid || desk.locked).keyboardShortcut(.defaultAction)
            }
        }.padding(24).frame(width:420)
    }
}
struct Panel:View {
    @ObservedObject var desk:Desk
    @State var settings=false
    @State var confirm=false
    @State var forget=false
    var body:some View {
        VStack(alignment:.leading,spacing:15){
            HStack {
                Image(nsImage:NSApp.applicationIconImage).resizable().frame(width:60,height:60)
                VStack(alignment:.leading,spacing:3){
                    HStack {Text("HouseHue").font(.system(size:26,weight:.bold));Text("2.1.1").foregroundStyle(.secondary)}
                    Text("HAYDEN PRODUCTIONS").font(.system(size:10,weight:.semibold)).tracking(2).foregroundStyle(.secondary)
                }
                Spacer()
                Button("Console settings"){settings=true}.disabled(desk.locked)
            }
            Divider()
            Text("1   Connect the Hue Bridge").font(.headline)
            HStack{
                TextField("Bridge IPv4",text:$desk.bridge).textFieldStyle(.roundedBorder)
                Button("Find bridge"){desk.find()}
                Button("Connect"){desk.connect()}.buttonStyle(.borderedProminent)
                if desk.cred != nil {Button("Forget"){forget=true}}
            }.disabled(desk.locked)
            Text("2   Choose the lights").font(.headline)
            Picker("Room or zone",selection:$desk.selected){
                Text("Select a room or zone").tag("")
                ForEach(desk.groups.keys.sorted(),id:\.self){id in Text(desk.groups[id] ?? "").tag(id)}
            }.labelsHidden().disabled(desk.locked || desk.groups.isEmpty)
            Text(desk.health).foregroundStyle(.secondary)
            Divider()
            HStack{
                Circle().fill(desk.stateColor=="red" ? Color.red : desk.live ? .green:.orange).frame(width:10,height:10)
                Text(desk.status).bold()
                Spacer()
                Text(desk.inputStatus).lineLimit(2).multilineTextAlignment(.trailing)
            }
            Text(desk.levels).font(.system(.caption,design:.monospaced))
            HStack{
                Button("Start live control"){confirm=true}.disabled(desk.locked || !desk.ready || !desk.valid).buttonStyle(.borderedProminent).tint(.green)
                Button("Stop live control"){desk.stop()}.disabled(!desk.live)
                Spacer()
                Button("Full white"){desk.white()}.buttonStyle(.borderedProminent).tint(.orange).disabled(!desk.ready || desk.busy || desk.whitePending)
            }.controlSize(.large)
            Text(desk.message).frame(maxWidth:.infinity,minHeight:40,alignment:.leading).foregroundStyle(.secondary)
            Divider()
            HStack{
                Toggle("Launch at login",isOn:Binding(get:{desk.login},set:{desk.setLogin($0)}))
                Spacer()
                Button("Hide window"){NSApp.keyWindow?.orderOut(nil)}
                Button("Save diagnostics"){desk.export()}
            }
        }.padding(24).frame(width:610)
        .sheet(isPresented:$settings){ConsoleSheet(desk:desk,p:desk.patch)}
        .alert("Start live control?",isPresented:$confirm){
            Button("Cancel",role:.cancel){}
            Button("Start live"){desk.go()}
        } message:{Text("Apply the current cue to "+(desk.groups[desk.selected] ?? "")+"? Zero intensity or a closed shutter turns the group off.")}
        .alert("Remove saved pairing?",isPresented:$forget){
            Button("Cancel",role:.cancel){};Button("Forget",role:.destructive){desk.reset()}
        }
    }
}
@MainActor final class AppDelegate:NSObject,NSApplicationDelegate,NSWindowDelegate {
    let desk=Desk()
    var window:NSWindow!
    var item:NSStatusItem!
    var color=""
    @objc func showWindow(){
        NSApp.activate(ignoringOtherApps:true)
        window.makeKeyAndOrderFront(nil)
    }
    @objc func saveLog(){showWindow();desk.export()}
    @objc func quit(){NSApp.terminate(nil)}
    func applicationShouldHandleReopen(_ sender:NSApplication,hasVisibleWindows flag:Bool)->Bool{showWindow();return true}
    func applicationShouldTerminateAfterLastWindowClosed(_ sender:NSApplication)->Bool{false}
    func applicationShouldTerminate(_ sender:NSApplication)->NSApplication.TerminateReply{
        if desk.live || desk.sending || desk.whitePending {
            let a=NSAlert();a.messageText="Stop control and quit HouseHue?";a.informativeText="The room will keep its last commanded look."
            a.addButton(withTitle:"Cancel");a.addButton(withTitle:"Quit")
            if a.runModal() == .alertFirstButtonReturn {return .terminateCancel}
        }
        desk.stop();return .terminateNow
    }
    func applicationDidFinishLaunching(_ notification:Notification){
        let smoke=CommandLine.arguments.contains("--ui-test")
        let view=NSHostingController(rootView:Panel(desk:desk))
        window=NSWindow(contentViewController:view);window.title="HouseHue • Hayden Productions"
        window.styleMask=[.titled,.closable,.miniaturizable];window.isReleasedWhenClosed=false;window.delegate=self
        window.center()
        item=NSStatusBar.system.statusItem(withLength:NSStatusItem.variableLength)
        let menu=NSMenu()
        for (name,action) in [("Open HouseHue",#selector(showWindow)),("Save diagnostics",#selector(saveLog)),("Quit HouseHue",#selector(quit))]{
            let entry=menu.addItem(withTitle:name,action:action,keyEquivalent:"");entry.target=self
        }
        item.menu=menu
        desk.badge={ [weak self] state in
            guard let self,self.color != state else{return}
            self.color=state
            self.item.button?.attributedTitle=NSAttributedString(string:"● HH",attributes:[.foregroundColor:state=="red" ? NSColor.systemRed:state=="green" ? NSColor.systemGreen:NSColor.systemOrange])
        }
        desk.badge?("yellow")
        let atLogin=NSAppleEventManager.shared().currentAppleEvent?.paramDescriptor(forKeyword:AEKeyword(keyAEPropData))?.enumCodeValue==OSType(keyAELaunchedAsLogInItem)
        if !atLogin || smoke {showWindow()}
        if smoke {
            DispatchQueue.main.asyncAfter(deadline:.now()+1){
                precondition(self.window.isVisible && self.window.frame.width>500 && self.item.menu?.items.count==3)
                print("PASS HouseHue window and status menu");exit(0)
            }
        }else{desk.start(atLogin)}
    }
}
@main struct HouseHue {
    @MainActor static func main(){
        if CommandLine.arguments.contains("--test"){tests();return}
        let app=NSApplication.shared
        let other=NSRunningApplication.runningApplications(withBundleIdentifier:"com.haydenproductions.HouseHue").first{$0.processIdentifier != getpid()}
        if let other {other.activate(options:[.activateIgnoringOtherApps]);return}
        let delegate=AppDelegate();app.delegate=delegate;app.setActivationPolicy(.regular)
        let bar=NSMenu()
        let main=NSMenu()
        main.addItem(withTitle:"Quit HouseHue",action:#selector(NSApplication.terminate(_:)),keyEquivalent:"q")
        let root=NSMenuItem();bar.addItem(root);root.submenu=main
        let edit=NSMenu(title:"Edit")
        for (label,key) in [("Cut","x"),("Copy","c"),("Paste","v"),("Select All","a")] {
            edit.addItem(withTitle:label,action:Selector(label=="Select All" ? "selectAll:":label.lowercased()+":"),keyEquivalent:key)
        }
        let editRoot=NSMenuItem();bar.addItem(editRoot);editRoot.submenu=edit;app.mainMenu=bar
        withExtendedLifetime(delegate){app.run()}
    }
}
